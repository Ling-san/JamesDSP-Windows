using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace JamesDSP.Core;

public enum ParametricEqFilterType
{
    Peaking = 0,
    LowShelf = 1,
    HighShelf = 2
}

public static class ParametricEqFilterTypeExtensions
{
    public static string ToApoLabel(this ParametricEqFilterType type) => type switch
    {
        ParametricEqFilterType.LowShelf => "LSC",
        ParametricEqFilterType.HighShelf => "HSC",
        _ => "PK"
    };

    public static string ToDisplayLabel(this ParametricEqFilterType type) => type switch
    {
        ParametricEqFilterType.LowShelf => "LS",
        ParametricEqFilterType.HighShelf => "HS",
        _ => "PK"
    };

    public static ParametricEqFilterType FromCode(int code) => code switch
    {
        1 => ParametricEqFilterType.LowShelf,
        2 => ParametricEqFilterType.HighShelf,
        _ => ParametricEqFilterType.Peaking
    };

    public static ParametricEqFilterType? FromApoLabel(string label) => label.ToUpperInvariant() switch
    {
        "PK" => ParametricEqFilterType.Peaking,
        "LS" or "LSC" => ParametricEqFilterType.LowShelf,
        "HS" or "HSC" => ParametricEqFilterType.HighShelf,
        _ => null
    };
}

public sealed class ParametricEqBand
{
    public double Frequency { get; set; }
    public double Gain { get; set; }
    public double Q { get; set; }
    public ParametricEqFilterType FilterType { get; set; }
    public Guid Id { get; }

    public ParametricEqBand(
        double frequency,
        double gain,
        double q,
        ParametricEqFilterType filterType = ParametricEqFilterType.Peaking,
        Guid? id = null)
    {
        Frequency = Math.Clamp(frequency, 20.0, 20000.0);
        Gain = Math.Clamp(gain, -30.0, 30.0);
        Q = Math.Clamp(q, 0.1, 30.0);
        FilterType = filterType;
        Id = id ?? Guid.NewGuid();
    }

    public ParametricEqBand Clone() => new(Frequency, Gain, Q, FilterType, Id);
}

public sealed record ApoImportResult(int SkippedFilters, double PreampDb);

public sealed partial class ParametricEqBandList : List<ParametricEqBand>
{
    [GeneratedRegex(@"Filter\s+\d+\s*:\s*ON\s+(\S+)\s+Fc\s+([\d.]+)\s*Hz\s+Gain\s+([+\-\d.]+)\s*dB(?:\s+Q\s+([\d.]+))?", RegexOptions.IgnoreCase)]
    private static partial Regex FilterLineRegex();

    [GeneratedRegex(@"Preamp\s*:\s*([+\-\d.]+)\s*dB", RegexOptions.IgnoreCase)]
    private static partial Regex PreampLineRegex();

    public string Serialize()
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("PEQ: ");
        foreach (var b in this)
        {
            sb.Append(b.Frequency.ToString("0.##", inv)).Append(' ')
              .Append(b.Gain.ToString("0.######", inv)).Append(' ')
              .Append(b.Q.ToString("0.####", inv)).Append(' ')
              .Append(((int)b.FilterType).ToString(inv)).Append("; ");
        }
        return sb.ToString().TrimEnd();
    }

    public void Deserialize(string? str)
    {
        Clear();
        if (string.IsNullOrWhiteSpace(str)) return;
        var inv = CultureInfo.InvariantCulture;
        string body = str.Replace("PEQ:", "", StringComparison.OrdinalIgnoreCase).Replace('\n', ' ').Replace('\r', ' ');
        foreach (var seg in body.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = seg.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4 &&
                double.TryParse(parts[0], NumberStyles.Float, inv, out double freq) &&
                double.TryParse(parts[1], NumberStyles.Float, inv, out double gain) &&
                double.TryParse(parts[2], NumberStyles.Float, inv, out double q) &&
                int.TryParse(parts[3], NumberStyles.Integer, inv, out int typeCode))
            {
                Add(new ParametricEqBand(freq, gain, q, ParametricEqFilterTypeExtensions.FromCode(typeCode)));
            }
        }
    }

    public string ToApoString(double preampDb = 0.0)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"Preamp: {preampDb.ToString("0.##", inv)} dB");
        for (int i = 0; i < Count; i++)
        {
            var b = this[i];
            sb.AppendLine($"Filter {i + 1}: ON {b.FilterType.ToApoLabel()} Fc {b.Frequency.ToString("0.##", inv)} Hz Gain {b.Gain.ToString("0.##", inv)} dB Q {b.Q.ToString("0.####", inv)}");
        }
        return sb.ToString();
    }

    public ApoImportResult FromApoString(string text)
    {
        Clear();
        int skipped = 0;
        double preampDb = 0.0;
        var inv = CultureInfo.InvariantCulture;

        foreach (var rawLine in (text ?? "").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;

            if (line.StartsWith("Preamp", StringComparison.OrdinalIgnoreCase))
            {
                var pm = PreampLineRegex().Match(line);
                if (pm.Success && double.TryParse(pm.Groups[1].Value, NumberStyles.Float, inv, out double p))
                    preampDb = Math.Clamp(p, -30.0, 0.0);
                continue;
            }

            var fm = FilterLineRegex().Match(line);
            if (!fm.Success) continue;

            string typeStr = fm.Groups[1].Value;
            var filterType = ParametricEqFilterTypeExtensions.FromApoLabel(typeStr);
            if (filterType == null)
            {
                skipped++;
                continue;
            }

            if (double.TryParse(fm.Groups[2].Value, NumberStyles.Float, inv, out double freq) &&
                double.TryParse(fm.Groups[3].Value, NumberStyles.Float, inv, out double gain))
            {
                double q = fm.Groups[4].Success && double.TryParse(fm.Groups[4].Value, NumberStyles.Float, inv, out double qParsed)
                    ? qParsed
                    : 0.7071;
                Add(new ParametricEqBand(freq, gain, q, filterType.Value));
            }
        }
        return new ApoImportResult(skipped, preampDb);
    }
}

public static class ParametricEqMath
{
    public readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A0, double A1, double A2);

    public static BiquadCoefficients ComputeCoefficients(
        double frequency,
        double gainDb,
        double q,
        ParametricEqFilterType filterType,
        double sampleRate = 48000.0)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double fc = Math.Clamp(frequency, 10.0, sampleRate * 0.49);
        double qq = Math.Max(0.05, q);
        double omega = 2.0 * Math.PI * fc / sampleRate;
        double sinW = Math.Sin(omega);
        double cosW = Math.Cos(omega);
        double alpha = sinW / (2.0 * qq);

        switch (filterType)
        {
            case ParametricEqFilterType.LowShelf:
            {
                double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;
                return new BiquadCoefficients(
                    a * ((a + 1.0) - (a - 1.0) * cosW + twoSqrtAAlpha),
                    2.0 * a * ((a - 1.0) - (a + 1.0) * cosW),
                    a * ((a + 1.0) - (a - 1.0) * cosW - twoSqrtAAlpha),
                    (a + 1.0) + (a - 1.0) * cosW + twoSqrtAAlpha,
                    -2.0 * ((a - 1.0) + (a + 1.0) * cosW),
                    (a + 1.0) + (a - 1.0) * cosW - twoSqrtAAlpha);
            }
            case ParametricEqFilterType.HighShelf:
            {
                double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;
                return new BiquadCoefficients(
                    a * ((a + 1.0) + (a - 1.0) * cosW + twoSqrtAAlpha),
                    -2.0 * a * ((a - 1.0) + (a + 1.0) * cosW),
                    a * ((a + 1.0) + (a - 1.0) * cosW - twoSqrtAAlpha),
                    (a + 1.0) - (a - 1.0) * cosW + twoSqrtAAlpha,
                    2.0 * ((a - 1.0) - (a + 1.0) * cosW),
                    (a + 1.0) - (a - 1.0) * cosW - twoSqrtAAlpha);
            }
            default: // Peaking
                return new BiquadCoefficients(
                    1.0 + alpha * a,
                    -2.0 * cosW,
                    1.0 - alpha * a,
                    1.0 + alpha / a,
                    -2.0 * cosW,
                    1.0 - alpha / a);
        }
    }

    public static double MagnitudeResponseDb(in BiquadCoefficients c, double frequency, double sampleRate = 48000.0)
    {
        double omega = 2.0 * Math.PI * frequency / sampleRate;
        double cosW = Math.Cos(omega);
        double cos2W = Math.Cos(2.0 * omega);
        double sinW = Math.Sin(omega);
        double sin2W = Math.Sin(2.0 * omega);

        double numRe = c.B0 + c.B1 * cosW + c.B2 * cos2W;
        double numIm = -(c.B1 * sinW + c.B2 * sin2W);
        double denRe = c.A0 + c.A1 * cosW + c.A2 * cos2W;
        double denIm = -(c.A1 * sinW + c.A2 * sin2W);

        double numSq = numRe * numRe + numIm * numIm;
        double denSq = denRe * denRe + denIm * denIm;
        if (denSq <= 1e-24) return 0.0;
        return 10.0 * Math.Log10(Math.Max(1e-24, numSq / denSq));
    }

    public static List<(double Freq, double GainDb)> ComputeCombinedResponse(
        IReadOnlyList<ParametricEqBand> bands,
        int numPoints = 512,
        double minFreq = 20.0,
        double maxFreq = 20000.0,
        double sampleRate = 48000.0)
    {
        var result = new List<(double Freq, double GainDb)>(numPoints);
        if (bands.Count == 0 || numPoints < 2) return result;

        var coeffs = new BiquadCoefficients[bands.Count];
        for (int i = 0; i < bands.Count; i++)
            coeffs[i] = ComputeCoefficients(bands[i].Frequency, bands[i].Gain, bands[i].Q, bands[i].FilterType, sampleRate);

        double logMin = Math.Log(minFreq);
        double logMax = Math.Log(maxFreq);
        for (int i = 0; i < numPoints; i++)
        {
            double t = (double)i / (numPoints - 1);
            double freq = Math.Exp(logMin + t * (logMax - logMin));
            double sum = 0.0;
            for (int j = 0; j < coeffs.Length; j++)
                sum += MagnitudeResponseDb(in coeffs[j], freq, sampleRate);
            result.Add((freq, sum));
        }
        return result;
    }

    public static string ToGraphicEqString(IReadOnlyList<(double Freq, double GainDb)> response, double preampOffsetDb = 0.0)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("GraphicEQ: ");
        for (int i = 0; i < response.Count; i++)
        {
            var (f, g) = response[i];
            if (i > 0) sb.Append("; ");
            sb.Append(f.ToString("0.00", inv)).Append(' ').Append((g + preampOffsetDb).ToString("0.0000", inv));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Combines Arbitrary GraphicEQ and Parametric EQ exactly like Android RootlessJamesDSP's setGraphicEqCombined.
    /// </summary>
    public static (bool EffectiveEnable, string EffectiveGraphicEqParam) MergeGraphicAndParametricEq(
        bool geqEnabled,
        string geqParam,
        bool peqEnabled,
        string peqBandsStr,
        float peqPreampDb)
    {
        var peqBands = new ParametricEqBandList();
        peqBands.Deserialize(peqBandsStr);
        bool hasPeq = peqEnabled && peqBands.Count > 0;
        bool hasGeq = geqEnabled && !string.IsNullOrWhiteSpace(geqParam) &&
                      geqParam.Contains("GraphicEQ:", StringComparison.OrdinalIgnoreCase);

        if (!hasPeq && !hasGeq)
            return (false, string.IsNullOrWhiteSpace(geqParam) ? "GraphicEQ: 0.0 0.0;" : geqParam);

        if (hasPeq && !hasGeq)
        {
            var resp = ComputeCombinedResponse(peqBands, numPoints: 512);
            return (true, ToGraphicEqString(resp, peqPreampDb));
        }

        if (!hasPeq && hasGeq)
        {
            var pts = AutoEqParser.ParseGraphicEqPoints(geqParam);
            if (pts.Count < 2)
                return (false, geqParam);
            return (true, geqParam);
        }

        // Both PEQ and GEQ enabled: sum magnitudes in dB at 512 log-spaced points
        var peqResp = ComputeCombinedResponse(peqBands, numPoints: 512);
        var geqNodes = AutoEqParser.ParseGraphicEqPoints(geqParam);
        if (geqNodes.Count == 0)
            return (true, ToGraphicEqString(peqResp, peqPreampDb));

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder("GraphicEQ: ");
        for (int i = 0; i < peqResp.Count; i++)
        {
            var (freq, peqGain) = peqResp[i];
            double geqGain = InterpolateGeqLogLinear(geqNodes, freq);
            if (i > 0) sb.Append("; ");
            sb.Append(freq.ToString("0.00", inv))
              .Append(' ')
              .Append((peqGain + geqGain + peqPreampDb).ToString("0.0000", inv));
        }
        return (true, sb.ToString());
    }

    private static double InterpolateGeqLogLinear(IReadOnlyList<AutoEqParser.EqPoint> nodes, double freq)
    {
        if (nodes.Count == 0) return 0.0;
        if (freq <= nodes[0].FreqHz) return nodes[0].GainDb;
        if (freq >= nodes[^1].FreqHz) return nodes[^1].GainDb;
        for (int i = 0; i < nodes.Count - 1; i++)
        {
            var p0 = nodes[i];
            var p1 = nodes[i + 1];
            if (freq >= p0.FreqHz && freq <= p1.FreqHz)
            {
                if (p1.FreqHz <= p0.FreqHz) return p0.GainDb;
                double t = (Math.Log(freq) - Math.Log(p0.FreqHz)) / (Math.Log(p1.FreqHz) - Math.Log(p0.FreqHz));
                return p0.GainDb + t * (p1.GainDb - p0.GainDb);
            }
        }
        return 0.0;
    }
}
