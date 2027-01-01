using System.Globalization;
using System.Text;

namespace JamesDSP.Core;

public sealed record EqPresetDefinition(string Name, double[] Gains15);

public sealed record ReverbPresetDefinition(
    int Index,
    string Name,
    int Osf,
    float ReflectionAmount,
    float FinalWet,
    float FinalDry,
    float ReflectionFactor,
    float ReflectionWidth,
    float Width,
    float Wet,
    float LfoWander,
    float BassBoost,
    float LfoSpin,
    int LpfInput,
    int LpfBass,
    int LpfDamp,
    int LpfOutput,
    float Decay,
    float DelayMs);

public sealed class DspConfigModel
{
    public static readonly double[] DefaultEqFreqs =
        [25, 40, 63, 100, 160, 250, 400, 630, 1000, 1600, 2500, 4000, 6300, 10000, 16000];

    public static readonly double[] DefaultCompFreqs =
        [95, 200, 400, 800, 1600, 3400, 7500];

    // All 18 Official Android RootlessJamesDSP EQ Presets (exact values from arrays.xml)
    public static readonly EqPresetDefinition[] OfficialEqPresets =
    [
        new("Acoustic",      [5.00, 4.50, 4.00, 3.50, 1.50, 1.00, 1.50, 1.50, 2.00, 3.00, 3.50, 4.00, 3.70, 3.00, 3.00]),
        new("Bass",          [10.00, 8.80, 8.50, 6.50, 2.50, 1.50, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        new("Beats",         [-5.5, -5.0, -4.5, -4.2, -3.5, -3.0, -1.9, 0, 0, 0, 0, 0, 0, 0, 0]),
        new("Classic",       [-0.3, 0.3, -3.5, -9.0, -1.0, 0.0, 1.8, 2.1, 0.0, 0.0, 0.0, 4.4, 9.0, 9.0, 9.0]),
        new("Clear",         [3.5, 5.5, 6.5, 9.5, 8.0, 6.5, 3.5, 2.5, 1.3, 5.0, 7.0, 9.0, 10.0, 11.0, 9.0]),
        new("Deep",          [12.0, 8.0, 0.0, -6.7, -12.0, -9.0, -3.5, -3.5, -6.1, 0.0, -3.0, -5.0, 0.0, 1.2, 3.0]),
        new("Dubstep",       [12.0, 10.0, 0.5, -1.0, -3.0, -5.0, -5.0, -4.8, -4.5, -2.5, -1.0, 0.0, -2.5, -2.5, 0.0]),
        new("Electronic",    [4.0, 4.0, 3.5, 1.0, 0.0, -0.5, -2.0, 0.0, 2.0, 0.0, 0.0, 1.0, 3.0, 4.0, 4.5]),
        new("Flat",          [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        new("Hardstyle",     [6.1, 7.0, 12.0, 6.1, -5.0, -12.0, -2.5, 3.0, 6.5, 0.0, -2.2, -4.5, -6.1, -9.2, -10.0]),
        new("Hip-Hop",       [4.5, 4.3, 4.0, 2.5, 1.5, 3.0, -1.0, -1.5, -1.5, 1.5, 0.0, -1.0, 0.0, 1.5, 3.0]),
        new("Jazz",          [0.0, 0.0, 0.0, 2.0, 4.0, 5.9, -5.9, -4.5, -2.5, 2.5, 1.0, -0.8, -0.8, -0.8, -0.8]),
        new("Metal",         [10.5, 10.5, 7.5, 0.0, 2.0, 5.5, 0.0, 0.0, 0.0, 6.1, 0.0, 0.0, 6.1, 10.0, 12.0]),
        new("Movie",         [3.0, 3.0, 6.1, 8.5, 9.0, 7.0, 6.1, 6.1, 5.0, 8.0, 3.5, 3.5, 8.0, 10.0, 8.0]),
        new("Pop",           [0.0, 0.0, 0.0, 0.0, 0.0, 1.3, 2.0, 2.5, 5.0, -1.5, -2.0, -3.0, -3.0, -3.0, -3.0]),
        new("R&B",           [3.0, 3.0, 7.0, 6.1, 4.5, 1.5, -1.5, -2.0, -1.5, 2.0, 2.5, 3.0, 3.5, 3.8, 4.0]),
        new("Rock",          [0.0, 0.0, 0.0, 3.0, 3.0, -10.0, -4.0, -1.0, 0.8, 3.0, 3.0, 3.0, 3.0, 3.0, 3.0]),
        new("Vocal Booster", [-1.5, -2.0, -3.0, -3.0, -0.5, 1.5, 3.5, 3.5, 3.5, 3.0, 2.0, 1.5, 0.0, 0.0, -1.5])
    ];

    // All 19 Official sf_reverb_preset definitions (exact values from reverb.c)
    public static readonly ReverbPresetDefinition[] OfficialReverbPresets =
    [
        new(0,  "默认 (Default)",            1, 0.40f,  -9.0f,  -7.0f, 1.6f,  0.7f, 1.0f,   0.0f, 0.25f, 0.15f, 0.7f, 17000,  500,  7000, 10000,  3.2f, 20.0f),
        new(1,  "小音乐厅 1 (Small Hall 1)",  1, 0.30f,  -9.0f,  -7.0f, 1.0f,  0.7f, 1.0f,  -8.0f, 0.30f, 0.25f, 0.7f, 18000,  600,  9000, 17000,  2.1f, 10.0f),
        new(2,  "小音乐厅 2 (Small Hall 2)",  1, 0.30f,  -9.0f,  -7.0f, 1.0f,  0.7f, 1.0f,  -8.0f, 0.25f, 0.20f, 0.5f, 18000,  600,  7000,  9000,  2.3f, 10.0f),
        new(3,  "中音乐厅 1 (Medium Hall 1)", 1, 0.30f,  -9.0f,  -7.0f, 1.2f,  0.7f, 1.0f,  -8.0f, 0.25f, 0.20f, 0.7f, 18000,  500,  8000, 16000,  2.8f, 10.0f),
        new(4,  "中音乐厅 2 (Medium Hall 2)", 1, 0.30f,  -9.0f,  -7.0f, 1.2f,  0.7f, 1.0f,  -8.0f, 0.20f, 0.15f, 0.5f, 18000,  500,  6000,  8000,  2.9f, 10.0f),
        new(5,  "大音乐厅 1 (Large Hall 1)",  1, 0.20f,  -9.0f,  -7.0f, 1.4f,  0.7f, 1.0f,  -8.0f, 0.15f, 0.20f, 1.0f, 18000,  400,  9000, 14000,  3.8f, 18.0f),
        new(6,  "大音乐厅 2 (Large Hall 2)",  1, 0.20f,  -9.0f,  -7.0f, 1.5f,  0.7f, 1.0f,  -8.0f, 0.20f, 0.20f, 0.5f, 18000,  400,  5000,  7000,  4.2f, 18.0f),
        new(7,  "小房间 1 (Small Room 1)",    1, 0.70f,  -8.0f,  -7.0f, 0.7f, -0.4f, 0.8f,  -8.0f, 0.20f, 0.30f, 1.6f, 18000, 1000, 18000, 18000,  0.5f,  5.0f),
        new(8,  "小房间 2 (Small Room 2)",    1, 0.70f,  -8.0f,  -7.0f, 0.8f,  0.6f, 0.9f,  -8.0f, 0.30f, 0.30f, 0.4f, 18000,  300, 10000, 18000,  0.5f,  5.0f),
        new(9,  "中房间 1 (Medium Room 1)",   1, 0.50f,  -8.0f,  -7.0f, 1.2f, -0.4f, 0.8f,  -8.0f, 0.20f, 0.10f, 1.6f, 18000, 1000, 18000, 18000,  0.8f,  8.0f),
        new(10, "中房间 2 (Medium Room 2)",   1, 0.50f,  -8.0f,  -7.0f, 1.2f,  0.6f, 0.9f,  -8.0f, 0.30f, 0.10f, 0.4f, 18000,  300, 10000, 18000,  1.2f, 16.0f),
        new(11, "大房间 1 (Large Room 1)",    1, 0.20f,  -8.0f,  -7.0f, 2.2f, -0.4f, 0.9f,  -8.0f, 0.20f, 0.10f, 1.6f, 18000, 1000, 16000, 18000,  1.8f, 10.0f),
        new(12, "大房间 2 (Large Room 2)",    1, 0.20f,  -8.0f,  -7.0f, 2.2f,  0.6f, 0.9f,  -8.0f, 0.30f, 0.10f, 0.4f, 18000,  500,  9000, 18000,  1.9f, 20.0f),
        new(13, "早期反射 1 (Medium ER 1)",   1, 0.50f,  -7.0f,  -6.0f, 1.2f, -0.4f, 0.8f, -70.0f, 0.20f, 0.10f, 1.6f, 18000, 1000, 18000, 18000,  0.8f,  8.0f),
        new(14, "早期反射 2 (Medium ER 2)",   1, 0.50f,  -7.0f,  -6.0f, 1.2f,  0.6f, 0.9f, -70.0f, 0.30f, 0.10f, 0.4f, 18000,  300, 10000, 18000,  1.2f, 16.0f),
        new(15, "高频板式 (Plate High)",      2, 0.00f, -30.0f, -12.0f, 1.0f,  1.0f, 1.0f,  -8.0f, 0.20f, 0.10f, 1.6f, 18000, 1000, 16000, 18000,  1.8f,  0.0f),
        new(16, "低频板式 (Plate Low)",       2, 0.00f, -30.0f, -12.0f, 1.0f,  1.0f, 1.0f,  -8.0f, 0.30f, 0.20f, 0.4f, 18000,  500,  9000, 18000,  1.9f,  0.0f),
        new(17, "长混响 1 (Long Reverb 1)",   2, 0.10f, -16.0f, -14.0f, 1.0f,  0.1f, 1.0f,  -5.0f, 0.35f, 0.05f, 1.0f, 18000,  100, 10000, 18000, 12.0f,  0.0f),
        new(18, "长混响 2 (Long Reverb 2)",   2, 0.10f, -16.0f, -14.0f, 1.0f,  0.1f, 1.0f,  -5.0f, 0.40f, 0.05f, 1.0f, 18000,  100,  9000, 18000, 30.0f,  0.0f)
    ];

    // Master
    public bool MasterEnable { get; set; } = true;
    public float MasterPostGain { get; set; } = 0.0f;
    public float MasterLimThreshold { get; set; } = -0.1f;
    public float MasterLimRelease { get; set; } = 60.0f;

    // Dynamic Bass Boost
    public bool BassEnable { get; set; } = false;
    public float BassMaxGain { get; set; } = 5.0f;

    // Vacuum Tube (stored as dB * 100, range -300..1200 => -3..+12 dB)
    public bool TubeEnable { get; set; } = false;
    public float TubePregain { get; set; } = 200.0f;

    // Multimodal FIR/IIR EQ
    public bool ToneEnable { get; set; } = false;
    public int ToneFilterType { get; set; } = 0;
    public int ToneInterpolation { get; set; } = 0;
    public string ToneEq { get; set; } =
        "25.0;40.0;63.0;100.0;160.0;250.0;400.0;630.0;1000.0;1600.0;2500.0;4000.0;6300.0;10000.0;16000.0;0;0;0;0;0;0;0;0;0;0;0;0;0;0;0";

    // Arbitrary GraphicEQ
    public bool GraphicEqEnable { get; set; } = false;
    public string GraphicEqParam { get; set; } =
        "GraphicEQ: 25 0; 40 0; 63 0; 100 0; 160 0; 250 0; 400 0; 630 0; 1000 0; 1600 0; 2500 0; 4000 0; 6300 0; 10000 0; 16000 0";

    // Parametric EQ (Android RootlessJamesDSP feature, merged into GraphicEQ for native core)
    public bool PeqEnable { get; set; } = false;
    public float PeqPreamp { get; set; } = 0.0f;
    public string PeqBands { get; set; } = "PEQ: ";

    // Multiband Compander (granularity 0..4, tc 0.06..0.30, tf 0..3, response -1.2..1.2)
    public bool CompanderEnable { get; set; } = false;
    public int CompanderGranularity { get; set; } = 2;
    public float CompanderTimeConstant { get; set; } = 0.22f;
    public int CompanderTimeFreqTransforms { get; set; } = 0;
    public string CompanderResponse { get; set; } =
        "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;0;0;0;0;0;0;0";

    // Convolver
    public bool ConvolverEnable { get; set; } = false;
    public string ConvolverFile { get; set; } = "";
    public Dictionary<int, string> ConvolverSampleRateFiles { get; set; } = new();
    public int ConvolverOptimizationMode { get; set; } = 0;
    public string ConvolverWaveformEdit { get; set; } = "-80;-100;0;0;0;0";

    // ViPER-DDC
    public bool DdcEnable { get; set; } = false;
    public string DdcFile { get; set; } = "";

    // Stereo Enhancement
    public bool StereoWideEnable { get; set; } = false;
    public float StereoWideLevel { get; set; } = 60.0f;

    // Crossfeed
    public bool CrossfeedEnable { get; set; } = false;
    public int CrossfeedMode { get; set; } = 0;
    public int CrossfeedBs2bFcut { get; set; } = 700;
    public int CrossfeedBs2bFeed { get; set; } = 60;

    // Reverb (Progenitor 2)
    public bool ReverbEnable { get; set; } = false;
    public float ReverbBassBoost { get; set; } = 0.25f;
    public float ReverbDecay { get; set; } = 2.1f;
    public float ReverbDelay { get; set; } = 10.0f;
    public float ReverbFinalDry { get; set; } = -7.0f;
    public float ReverbFinalWet { get; set; } = -9.0f;
    public float ReverbLfoSpin { get; set; } = 0.7f;
    public float ReverbLfoWander { get; set; } = 0.3f;
    public int ReverbLpfBass { get; set; } = 600;
    public int ReverbLpfDamp { get; set; } = 9000;
    public int ReverbLpfInput { get; set; } = 18000;
    public int ReverbLpfOutput { get; set; } = 17000;
    public int ReverbOsf { get; set; } = 1;
    public float ReverbReflectionAmount { get; set; } = 0.3f;
    public float ReverbReflectionFactor { get; set; } = 1.0f;
    public float ReverbReflectionWidth { get; set; } = 0.7f;
    public float ReverbWet { get; set; } = -8.0f;
    public float ReverbWidth { get; set; } = 1.0f;

    // Liveprog EEL2
    public bool LiveprogEnable { get; set; } = false;
    public string LiveprogFile { get; set; } = "";

    public static DspConfigModel CreateDefaults() => new();

    public double[] GetToneEqGains()
    {
        var result = new double[15];
        var parts = ToneEq.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 30)
        {
            for (int i = 0; i < 15; i++)
            {
                if (double.TryParse(parts[15 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    result[i] = v;
            }
        }
        return result;
    }

    public double[] GetToneEqFreqs()
    {
        var result = (double[])DefaultEqFreqs.Clone();
        var parts = ToneEq.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 30)
        {
            for (int i = 0; i < 15; i++)
            {
                if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    result[i] = Math.Clamp(v, 20.0, 20000.0);
            }
        }
        return result;
    }

    public void SetToneEq(double[] freqs15, double[] gains15)
    {
        var inv = CultureInfo.InvariantCulture;
        var f = string.Join(";", freqs15.Select(x => Math.Clamp(x, 20.0, 20000.0).ToString("0.##", inv)));
        var g = string.Join(";", gains15.Select(x => Math.Clamp(x, -15.0, 15.0).ToString("0.##", inv)));
        ToneEq = $"{f};{g}";
    }

    public double[] GetCompanderFreqs()
    {
        var result = (double[])DefaultCompFreqs.Clone();
        var parts = CompanderResponse.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 14)
        {
            for (int i = 0; i < 7; i++)
            {
                if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    result[i] = v;
            }
        }
        return result;
    }

    public double[] GetCompanderGains()
    {
        var result = new double[7];
        var parts = CompanderResponse.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 14)
        {
            for (int i = 0; i < 7; i++)
            {
                if (double.TryParse(parts[7 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                    result[i] = Math.Clamp(v, -1.2, 1.2);
            }
        }
        return result;
    }

    public void SetCompanderResponse(double[] freqs7, double[] gains7)
    {
        var inv = CultureInfo.InvariantCulture;
        var f = string.Join(";", freqs7.Select(x => x.ToString("0.##", inv)));
        var g = string.Join(";", gains7.Select(x => Math.Clamp(x, -1.2, 1.2).ToString("0.###", inv)));
        CompanderResponse = $"{f};{g}";
    }

    public int[] GetConvolverWaveEdit()
    {
        var res = new[] { -80, -100, 0, 0, 0, 0 };
        var parts = ConvolverWaveformEdit.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < Math.Min(6, parts.Length); i++)
        {
            if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                res[i] = v;
        }
        return res;
    }

    public void SetConvolverWaveEdit(int[] vals6)
    {
        ConvolverWaveformEdit = string.Join(";", vals6.Take(6));
    }

    public string FormatSampleRateFiles()
    {
        if (ConvolverSampleRateFiles.Count == 0) return "";
        return string.Join("|", ConvolverSampleRateFiles
            .Where(kv => kv.Key > 0 && !string.IsNullOrWhiteSpace(kv.Value))
            .OrderBy(kv => kv.Key)
            .Select(kv => $"{kv.Key}={kv.Value}"));
    }

    public static Dictionary<int, string> ParseSampleRateFiles(string raw)
    {
        var dict = new Dictionary<int, string>();
        if (string.IsNullOrWhiteSpace(raw)) return dict;
        foreach (var entry in raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = entry.IndexOf('=');
            if (eq <= 0) continue;
            if (int.TryParse(entry[..eq], NumberStyles.Integer, CultureInfo.InvariantCulture, out int rate) && rate > 0)
            {
                string path = entry[(eq + 1)..].Trim();
                if (!string.IsNullOrEmpty(path)) dict[rate] = path;
            }
        }
        return dict;
    }

    public void ApplyReverbPreset(int presetIndex)
    {
        var p = OfficialReverbPresets.FirstOrDefault(x => x.Index == presetIndex) ?? OfficialReverbPresets[1];
        ReverbOsf = p.Osf;
        ReverbReflectionAmount = p.ReflectionAmount;
        ReverbFinalWet = p.FinalWet;
        ReverbFinalDry = p.FinalDry;
        ReverbReflectionFactor = p.ReflectionFactor;
        ReverbReflectionWidth = p.ReflectionWidth;
        ReverbWidth = p.Width;
        ReverbWet = p.Wet;
        ReverbLfoWander = p.LfoWander;
        ReverbBassBoost = p.BassBoost;
        ReverbLfoSpin = p.LfoSpin;
        ReverbLpfInput = p.LpfInput;
        ReverbLpfBass = p.LpfBass;
        ReverbLpfDamp = p.LpfDamp;
        ReverbLpfOutput = p.LpfOutput;
        ReverbDecay = p.Decay;
        ReverbDelay = p.DelayMs;
    }

    public int FindMatchingReverbPresetIndex(float tolerance = 1e-3f)
    {
        static bool Near(float a, float b, float tol) => MathF.Abs(a - b) <= tol;

        foreach (var p in OfficialReverbPresets)
        {
            if (ReverbOsf == p.Osf &&
                ReverbLpfInput == p.LpfInput &&
                ReverbLpfBass == p.LpfBass &&
                ReverbLpfDamp == p.LpfDamp &&
                ReverbLpfOutput == p.LpfOutput &&
                Near(ReverbReflectionAmount, p.ReflectionAmount, tolerance) &&
                Near(ReverbFinalWet, p.FinalWet, tolerance) &&
                Near(ReverbFinalDry, p.FinalDry, tolerance) &&
                Near(ReverbReflectionFactor, p.ReflectionFactor, tolerance) &&
                Near(ReverbReflectionWidth, p.ReflectionWidth, tolerance) &&
                Near(ReverbWidth, p.Width, tolerance) &&
                Near(ReverbWet, p.Wet, tolerance) &&
                Near(ReverbLfoWander, p.LfoWander, tolerance) &&
                Near(ReverbBassBoost, p.BassBoost, tolerance) &&
                Near(ReverbLfoSpin, p.LfoSpin, tolerance) &&
                Near(ReverbDecay, p.Decay, tolerance) &&
                Near(ReverbDelay, p.DelayMs, tolerance))
            {
                return p.Index;
            }
        }
        return -1;
    }

    public string? FindMatchingEqPresetName(double tolerance = 0.05)
    {
        double[] gains = GetToneEqGains();
        foreach (var p in OfficialEqPresets)
        {
            if (p.Gains15.Length != 15) continue;
            bool match = true;
            for (int i = 0; i < 15; i++)
            {
                if (Math.Abs(gains[i] - p.Gains15[i]) > tolerance)
                {
                    match = false;
                    break;
                }
            }
            if (match) return p.Name;
        }
        return null;
    }

    public string ToConfString(bool includeExtended = false)
    {
        var inv = CultureInfo.InvariantCulture;
        static string B(bool b) => b ? "true" : "false";

        var (effGeqEnable, effGeqParam) = ParametricEqMath.MergeGraphicAndParametricEq(
            GraphicEqEnable, GraphicEqParam, PeqEnable, PeqBands, PeqPreamp);

        var sb = new StringBuilder(2048);
        sb.AppendLine($"bass_enable={B(BassEnable)}");
        sb.AppendLine($"bass_maxgain={BassMaxGain.ToString("0.####", inv)}");
        sb.AppendLine($"compander_enable={B(CompanderEnable)}");
        sb.AppendLine($"compander_granularity={CompanderGranularity.ToString(inv)}");
        sb.AppendLine($"compander_timeconstant={CompanderTimeConstant.ToString("0.####", inv)}");
        sb.AppendLine($"compander_time_freq_transforms={CompanderTimeFreqTransforms.ToString(inv)}");
        sb.AppendLine($"compander_response=\"{CompanderResponse}\"");
        sb.AppendLine($"convolver_enable={B(ConvolverEnable)}");
        sb.AppendLine($"convolver_file=\"{ConvolverFile}\"");
        sb.AppendLine($"convolver_optimization_mode={ConvolverOptimizationMode.ToString(inv)}");
        sb.AppendLine($"convolver_waveform_edit=\"{ConvolverWaveformEdit}\"");
        sb.AppendLine($"crossfeed_bs2b_fcut={CrossfeedBs2bFcut.ToString(inv)}");
        sb.AppendLine($"crossfeed_bs2b_feed={CrossfeedBs2bFeed.ToString(inv)}");
        sb.AppendLine($"crossfeed_enable={B(CrossfeedEnable)}");
        sb.AppendLine($"crossfeed_mode={CrossfeedMode.ToString(inv)}");
        sb.AppendLine($"ddc_enable={B(DdcEnable)}");
        sb.AppendLine($"ddc_file=\"{DdcFile}\"");
        sb.AppendLine($"reverb_bassboost={ReverbBassBoost.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_decay={ReverbDecay.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_delay={ReverbDelay.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_enable={B(ReverbEnable)}");
        sb.AppendLine($"reverb_finaldry={ReverbFinalDry.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_finalwet={ReverbFinalWet.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_lfo_spin={ReverbLfoSpin.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_lfo_wander={ReverbLfoWander.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_lpf_bass={ReverbLpfBass.ToString(inv)}");
        sb.AppendLine($"reverb_lpf_damp={ReverbLpfDamp.ToString(inv)}");
        sb.AppendLine($"reverb_lpf_input={ReverbLpfInput.ToString(inv)}");
        sb.AppendLine($"reverb_lpf_output={ReverbLpfOutput.ToString(inv)}");
        sb.AppendLine($"reverb_osf={ReverbOsf.ToString(inv)}");
        sb.AppendLine($"reverb_reflection_amount={ReverbReflectionAmount.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_reflection_factor={ReverbReflectionFactor.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_reflection_width={ReverbReflectionWidth.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_wet={ReverbWet.ToString("0.#####", inv)}");
        sb.AppendLine($"reverb_width={ReverbWidth.ToString("0.#####", inv)}");
        sb.AppendLine($"liveprog_enable={B(LiveprogEnable)}");
        sb.AppendLine($"liveprog_file=\"{LiveprogFile}\"");
        sb.AppendLine($"master_enable={B(MasterEnable)}");
        sb.AppendLine($"master_limrelease={MasterLimRelease.ToString("0.####", inv)}");
        sb.AppendLine($"master_limthreshold={MasterLimThreshold.ToString("0.####", inv)}");
        sb.AppendLine($"master_postgain={MasterPostGain.ToString("0.####", inv)}");
        sb.AppendLine($"stereowide_enable={B(StereoWideEnable)}");
        sb.AppendLine($"stereowide_level={StereoWideLevel.ToString("0.####", inv)}");
        sb.AppendLine($"graphiceq_enable={B(effGeqEnable)}");
        sb.AppendLine($"graphiceq_param=\"{effGeqParam}\"");
        sb.AppendLine($"tone_enable={B(ToneEnable)}");
        sb.AppendLine($"tone_eq=\"{ToneEq}\"");
        sb.AppendLine($"tone_filtertype={ToneFilterType.ToString(inv)}");
        sb.AppendLine($"tone_interpolation={ToneInterpolation.ToString(inv)}");
        sb.AppendLine($"tube_enable={B(TubeEnable)}");
        sb.AppendLine($"tube_pregain={TubePregain.ToString("0.####", inv)}");

        if (includeExtended)
        {
            sb.AppendLine($"peq_enable={B(PeqEnable)}");
            sb.AppendLine($"peq_preamp={PeqPreamp.ToString("0.####", inv)}");
            sb.AppendLine($"peq_bands=\"{PeqBands}\"");
            sb.AppendLine($"geq_raw_enable={B(GraphicEqEnable)}");
            sb.AppendLine($"geq_raw_param=\"{GraphicEqParam}\"");
            sb.AppendLine($"convolver_samplerate_files=\"{FormatSampleRateFiles()}\"");
        }
        return sb.ToString();
    }

    public static DspConfigModel FromConfString(string content)
    {
        var cfg = new DspConfigModel();
        var inv = CultureInfo.InvariantCulture;
        bool hasRawGeqEnable = false, rawGeqEnable = false;
        bool hasRawGeqParam = false;
        string rawGeqParam = "";

        static string Unquote(string s)
        {
            s = s.Trim();
            return (s.Length >= 2 && s[0] == '"' && s[^1] == '"') ? s[1..^1] : s;
        }
        static bool ParseBool(string s, bool def)
        {
            s = Unquote(s).ToLowerInvariant();
            return s is "true" or "1" or "yes" or "on" ? true :
                   s is "false" or "0" or "no" or "off" ? false : def;
        }
        float ParseFloat(string s, float def) =>
            float.TryParse(Unquote(s), NumberStyles.Float, inv, out float v) ? v : def;
        int ParseInt(string s, int def) =>
            int.TryParse(Unquote(s), NumberStyles.Integer, inv, out int v) ? v : def;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();

            switch (key)
            {
                case "master_enable": cfg.MasterEnable = ParseBool(val, cfg.MasterEnable); break;
                case "master_postgain": cfg.MasterPostGain = ParseFloat(val, cfg.MasterPostGain); break;
                case "master_limthreshold": cfg.MasterLimThreshold = ParseFloat(val, cfg.MasterLimThreshold); break;
                case "master_limrelease": cfg.MasterLimRelease = ParseFloat(val, cfg.MasterLimRelease); break;
                case "bass_enable": cfg.BassEnable = ParseBool(val, cfg.BassEnable); break;
                case "bass_maxgain": cfg.BassMaxGain = ParseFloat(val, cfg.BassMaxGain); break;
                case "tube_enable": cfg.TubeEnable = ParseBool(val, cfg.TubeEnable); break;
                case "tube_pregain": cfg.TubePregain = ParseFloat(val, cfg.TubePregain); break;
                case "tone_enable": cfg.ToneEnable = ParseBool(val, cfg.ToneEnable); break;
                case "tone_filtertype": cfg.ToneFilterType = ParseInt(val, cfg.ToneFilterType); break;
                case "tone_interpolation": cfg.ToneInterpolation = ParseInt(val, cfg.ToneInterpolation); break;
                case "tone_eq": cfg.ToneEq = Unquote(val); break;
                case "graphiceq_enable": cfg.GraphicEqEnable = ParseBool(val, cfg.GraphicEqEnable); break;
                case "graphiceq_param": cfg.GraphicEqParam = Unquote(val); break;
                case "peq_enable": cfg.PeqEnable = ParseBool(val, cfg.PeqEnable); break;
                case "peq_preamp": cfg.PeqPreamp = Math.Clamp(ParseFloat(val, cfg.PeqPreamp), -30f, 0f); break;
                case "peq_bands": cfg.PeqBands = Unquote(val); break;
                case "geq_raw_enable": hasRawGeqEnable = true; rawGeqEnable = ParseBool(val, false); break;
                case "geq_raw_param": hasRawGeqParam = true; rawGeqParam = Unquote(val); break;
                case "compander_enable": cfg.CompanderEnable = ParseBool(val, cfg.CompanderEnable); break;
                case "compander_granularity": cfg.CompanderGranularity = Math.Clamp(ParseInt(val, cfg.CompanderGranularity), 0, 4); break;
                case "compander_timeconstant": cfg.CompanderTimeConstant = Math.Clamp(ParseFloat(val, cfg.CompanderTimeConstant), 0.06f, 0.30f); break;
                case "compander_time_freq_transforms": cfg.CompanderTimeFreqTransforms = Math.Clamp(ParseInt(val, cfg.CompanderTimeFreqTransforms), 0, 3); break;
                case "compander_response": cfg.CompanderResponse = Unquote(val); break;
                case "convolver_enable": cfg.ConvolverEnable = ParseBool(val, cfg.ConvolverEnable); break;
                case "convolver_file": cfg.ConvolverFile = Unquote(val); break;
                case "convolver_samplerate_files": cfg.ConvolverSampleRateFiles = ParseSampleRateFiles(Unquote(val)); break;
                case "convolver_optimization_mode": cfg.ConvolverOptimizationMode = ParseInt(val, cfg.ConvolverOptimizationMode); break;
                case "convolver_waveform_edit": cfg.ConvolverWaveformEdit = Unquote(val); break;
                case "ddc_enable": cfg.DdcEnable = ParseBool(val, cfg.DdcEnable); break;
                case "ddc_file": cfg.DdcFile = Unquote(val); break;
                case "stereowide_enable": cfg.StereoWideEnable = ParseBool(val, cfg.StereoWideEnable); break;
                case "stereowide_level": cfg.StereoWideLevel = ParseFloat(val, cfg.StereoWideLevel); break;
                case "crossfeed_enable": cfg.CrossfeedEnable = ParseBool(val, cfg.CrossfeedEnable); break;
                case "crossfeed_mode": cfg.CrossfeedMode = ParseInt(val, cfg.CrossfeedMode); break;
                case "crossfeed_bs2b_fcut": cfg.CrossfeedBs2bFcut = ParseInt(val, cfg.CrossfeedBs2bFcut); break;
                case "crossfeed_bs2b_feed": cfg.CrossfeedBs2bFeed = ParseInt(val, cfg.CrossfeedBs2bFeed); break;
                case "reverb_enable": cfg.ReverbEnable = ParseBool(val, cfg.ReverbEnable); break;
                case "reverb_bassboost": cfg.ReverbBassBoost = ParseFloat(val, cfg.ReverbBassBoost); break;
                case "reverb_decay": cfg.ReverbDecay = ParseFloat(val, cfg.ReverbDecay); break;
                case "reverb_delay": cfg.ReverbDelay = ParseFloat(val, cfg.ReverbDelay); break;
                case "reverb_finaldry": cfg.ReverbFinalDry = ParseFloat(val, cfg.ReverbFinalDry); break;
                case "reverb_finalwet": cfg.ReverbFinalWet = ParseFloat(val, cfg.ReverbFinalWet); break;
                case "reverb_lfo_spin": cfg.ReverbLfoSpin = ParseFloat(val, cfg.ReverbLfoSpin); break;
                case "reverb_lfo_wander": cfg.ReverbLfoWander = ParseFloat(val, cfg.ReverbLfoWander); break;
                case "reverb_lpf_bass": cfg.ReverbLpfBass = ParseInt(val, cfg.ReverbLpfBass); break;
                case "reverb_lpf_damp": cfg.ReverbLpfDamp = ParseInt(val, cfg.ReverbLpfDamp); break;
                case "reverb_lpf_input": cfg.ReverbLpfInput = ParseInt(val, cfg.ReverbLpfInput); break;
                case "reverb_lpf_output": cfg.ReverbLpfOutput = ParseInt(val, cfg.ReverbLpfOutput); break;
                case "reverb_osf": cfg.ReverbOsf = Math.Clamp(ParseInt(val, cfg.ReverbOsf), 1, 2); break;
                case "reverb_reflection_amount": cfg.ReverbReflectionAmount = ParseFloat(val, cfg.ReverbReflectionAmount); break;
                case "reverb_reflection_factor": cfg.ReverbReflectionFactor = ParseFloat(val, cfg.ReverbReflectionFactor); break;
                case "reverb_reflection_width": cfg.ReverbReflectionWidth = ParseFloat(val, cfg.ReverbReflectionWidth); break;
                case "reverb_wet": cfg.ReverbWet = ParseFloat(val, cfg.ReverbWet); break;
                case "reverb_width": cfg.ReverbWidth = ParseFloat(val, cfg.ReverbWidth); break;
                case "liveprog_enable": cfg.LiveprogEnable = ParseBool(val, cfg.LiveprogEnable); break;
                case "liveprog_file": cfg.LiveprogFile = Unquote(val); break;
            }
        }

        if (hasRawGeqEnable) cfg.GraphicEqEnable = rawGeqEnable;
        if (hasRawGeqParam) cfg.GraphicEqParam = rawGeqParam;
        return cfg;
    }

    public static DspConfigModel LoadFromFile(string path)
    {
        if (!File.Exists(path)) return new DspConfigModel();
        return FromConfString(File.ReadAllText(path, Encoding.UTF8));
    }

    public void SaveToFileAtomic(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToConfString(includeExtended: true), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    public DspConfigModel Clone() => FromConfString(ToConfString(includeExtended: true));
}
