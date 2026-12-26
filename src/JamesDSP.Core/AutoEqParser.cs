using System.Globalization;
using System.Text.RegularExpressions;

namespace JamesDSP.Core;

public static partial class AutoEqParser
{
    public sealed record EqPoint(double FreqHz, double GainDb);
    public sealed record AutoEqConversionResult(bool Ok, string GraphicEqParam, string Code, string Arg0 = "", string Arg1 = "", string Summary = "");

    [GeneratedRegex(@"Filter\s+\d+\s*:\s*ON\s+(PK|LS|HS|LP|HP|LSC|HSC)\s+Fc\s+([0-9.]+)\s*Hz\s+Gain\s+([+\-0-9.]+)\s*dB(?:\s+Q\s+([0-9.]+))?", RegexOptions.IgnoreCase)]
    private static partial Regex ParametricFilterRegex();

    [GeneratedRegex(@"Preamp\s*:\s*([+\-0-9.]+)\s*dB", RegexOptions.IgnoreCase)]
    private static partial Regex PreampRegex();

    public static bool TryConvertToGraphicEq(string inputText, out string graphicEqParam, out string summary)
    {
        var res = ConvertToGraphicEq(inputText);
        graphicEqParam = res.GraphicEqParam;
        summary = res.Summary;
        return res.Ok;
    }

    public static AutoEqConversionResult ConvertToGraphicEq(string inputText)
    {
        if (string.IsNullOrWhiteSpace(inputText))
        {
            return new AutoEqConversionResult(false, string.Empty, "empty", Summary: "Input is empty");
        }

        // Case 1: Already in EqualizerAPO GraphicEQ format
        int gIdx = inputText.IndexOf("GraphicEQ:", StringComparison.OrdinalIgnoreCase);
        if (gIdx >= 0)
        {
            var body = inputText[(gIdx + "GraphicEQ:".Length)..].Split('\n')[0].Trim();
            var pts = ParseGraphicEqPoints("GraphicEQ: " + body);
            if (pts.Count >= 2)
            {
                string param = FormatGraphicEq(pts);
                string countStr = pts.Count.ToString(CultureInfo.InvariantCulture);
                return new AutoEqConversionResult(true, param, "graphic_eq", countStr, Summary: $"Imported GraphicEQ ({countStr} points)");
            }
        }

        // Case 2: EqualizerAPO Parametric EQ format (AutoEQ ParametricEQ.txt)
        double preampDb = 0.0;
        var pm = PreampRegex().Match(inputText);
        if (pm.Success && double.TryParse(pm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double p))
            preampDb = p;

        var filters = new List<(string Type, double Fc, double Gain, double Q)>();
        foreach (Match m in ParametricFilterRegex().Matches(inputText))
        {
            string type = m.Groups[1].Value.ToUpperInvariant();
            double fc = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double gain = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            double q = m.Groups[4].Success ? double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 0.7071;
            if (q < 0.05) q = 0.05;
            filters.Add((type, fc, gain, q));
        }

        if (filters.Count == 0)
        {
            return new AutoEqConversionResult(false, string.Empty, "unrecognized", Summary: "No GraphicEQ or Parametric EQ filter lines recognized");
        }

        // Evaluate combined magnitude response across log-spaced frequencies (20 Hz .. 20 kHz)
        const double fs = 48000.0;
        const int numPts = 64;
        var ptsOut = new List<EqPoint>(numPts);
        for (int i = 0; i < numPts; i++)
        {
            double t = (double)i / (numPts - 1);
            double f = 20.0 * Math.Pow(1000.0, t);
            double totalDb = preampDb;
            double w = 2.0 * Math.PI * f / fs;
            foreach (var flt in filters)
            {
                totalDb += EvalBiquadMagnitudeDb(flt.Type, fs, flt.Fc, flt.Gain, flt.Q, w);
            }
            ptsOut.Add(new EqPoint(f, totalDb));
        }

        string graphicEqParam = FormatGraphicEq(ptsOut);
        string cnt = filters.Count.ToString(CultureInfo.InvariantCulture);
        string preampStr = preampDb.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        return new AutoEqConversionResult(
            true,
            graphicEqParam,
            "parametric_eq",
            cnt,
            preampStr,
            $"Converted {cnt} parametric EQ filters (preamp {preampStr} dB)");
    }

    public static List<EqPoint> ParseGraphicEqPoints(string graphicEqParam)
    {
        var pts = new List<EqPoint>();
        if (string.IsNullOrWhiteSpace(graphicEqParam)) return pts;
        string body = graphicEqParam;
        int idx = body.IndexOf("GraphicEQ:", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) body = body[(idx + "GraphicEQ:".Length)..];

        foreach (var seg in body.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tok = seg.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length >= 2 &&
                double.TryParse(tok[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double freq) &&
                double.TryParse(tok[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double gain))
            {
                pts.Add(new EqPoint(Math.Clamp(freq, 10.0, 24000.0), Math.Clamp(gain, -30.0, 30.0)));
            }
        }
        return pts.OrderBy(p => p.FreqHz).ToList();
    }

    public static string FormatGraphicEq(IEnumerable<EqPoint> points)
    {
        var inv = CultureInfo.InvariantCulture;
        return "GraphicEQ: " + string.Join("; ", points.OrderBy(p => p.FreqHz)
            .Select(p => $"{p.FreqHz.ToString("0.#", inv)} {p.GainDb.ToString("0.##", inv)}"));
    }

    private static double EvalBiquadMagnitudeDb(string type, double fs, double fc, double gainDb, double q, double omega)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w0 = 2.0 * Math.PI * Math.Clamp(fc, 10.0, fs * 0.49) / fs;
        double cosW0 = Math.Cos(w0);
        double sinW0 = Math.Sin(w0);
        double alpha = sinW0 / (2.0 * q);
        double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;

        double b0 = 1, b1 = 0, b2 = 0, a0 = 1, a1 = 0, a2 = 0;
        switch (type)
        {
            case "PK":
                b0 = 1 + alpha * a;
                b1 = -2 * cosW0;
                b2 = 1 - alpha * a;
                a0 = 1 + alpha / a;
                a1 = -2 * cosW0;
                a2 = 1 - alpha / a;
                break;
            case "LS":
            case "LSC":
                b0 = a * ((a + 1) - (a - 1) * cosW0 + twoSqrtAAlpha);
                b1 = 2 * a * ((a - 1) - (a + 1) * cosW0);
                b2 = a * ((a + 1) - (a - 1) * cosW0 - twoSqrtAAlpha);
                a0 = (a + 1) + (a - 1) * cosW0 + twoSqrtAAlpha;
                a1 = -2 * ((a - 1) + (a + 1) * cosW0);
                a2 = (a + 1) + (a - 1) * cosW0 - twoSqrtAAlpha;
                break;
            case "HS":
            case "HSC":
                b0 = a * ((a + 1) + (a - 1) * cosW0 + twoSqrtAAlpha);
                b1 = -2 * a * ((a - 1) + (a + 1) * cosW0);
                b2 = a * ((a + 1) + (a - 1) * cosW0 - twoSqrtAAlpha);
                a0 = (a + 1) - (a - 1) * cosW0 + twoSqrtAAlpha;
                a1 = 2 * ((a - 1) - (a + 1) * cosW0);
                a2 = (a + 1) - (a - 1) * cosW0 - twoSqrtAAlpha;
                break;
            default:
                return 0.0;
        }

        double cw = Math.Cos(omega), sw = Math.Sin(omega);
        double c2w = Math.Cos(2 * omega), s2w = Math.Sin(2 * omega);
        double numRe = b0 + b1 * cw + b2 * c2w;
        double numIm = -b1 * sw - b2 * s2w;
        double denRe = a0 + a1 * cw + a2 * c2w;
        double denIm = -a1 * sw - a2 * s2w;
        double num = numRe * numRe + numIm * numIm;
        double den = Math.Max(1e-24, denRe * denRe + denIm * denIm);
        return 10.0 * Math.Log10(Math.Max(1e-24, num / den));
    }
}
