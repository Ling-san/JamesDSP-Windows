using System.Globalization;
using System.Text.RegularExpressions;

namespace JamesDSP.Core;

public abstract class EelProperty
{
    public string Key { get; }
    public string Description { get; }

    protected EelProperty(string key, string description)
    {
        Key = key;
        Description = description;
    }

    public abstract bool HasDefault { get; }
    public abstract bool IsDefault();
    public abstract void RestoreDefault();
    public abstract string ValueAsString();
}

public sealed class EelNumberRangeProperty : EelProperty
{
    public double? DefaultValue { get; }
    public double Value { get; set; }
    public double Min { get; }
    public double Max { get; }
    public double Step { get; }
    public bool IsInt { get; }

    public EelNumberRangeProperty(
        string key,
        string description,
        double? defaultValue,
        double value,
        double min,
        double max,
        double step)
        : base(key, description)
    {
        DefaultValue = defaultValue;
        Min = min;
        Max = max;
        Step = step > 0 ? step : 0.1;
        IsInt = Math.Abs(Step - Math.Floor(Step)) < 1e-6;
        Value = Math.Clamp(value, Min, Max);
    }

    public override bool HasDefault => DefaultValue.HasValue;
    public override bool IsDefault() => DefaultValue.HasValue && Math.Abs(Value - DefaultValue.Value) < 1e-4;
    public override void RestoreDefault()
    {
        if (DefaultValue.HasValue) Value = Math.Clamp(DefaultValue.Value, Min, Max);
    }

    public override string ValueAsString() => IsInt
        ? ((int)Math.Round(Value)).ToString(CultureInfo.InvariantCulture)
        : Value.ToString("0.##", CultureInfo.InvariantCulture);
}

public sealed class EelListProperty : EelProperty
{
    public int? DefaultValue { get; }
    public int Value { get; set; }
    public IReadOnlyList<string> Options { get; }

    public EelListProperty(
        string key,
        string description,
        int? defaultValue,
        int value,
        IReadOnlyList<string> options)
        : base(key, description)
    {
        DefaultValue = defaultValue;
        Options = options;
        Value = options.Count > 0 ? Math.Clamp(value, 0, options.Count - 1) : 0;
    }

    public override bool HasDefault => DefaultValue.HasValue;
    public override bool IsDefault() => DefaultValue.HasValue && Value == DefaultValue.Value;
    public override void RestoreDefault()
    {
        if (DefaultValue.HasValue && Options.Count > 0)
            Value = Math.Clamp(DefaultValue.Value, 0, Options.Count - 1);
    }

    public override string ValueAsString() => Value.ToString(CultureInfo.InvariantCulture);
}

public sealed class EelScriptDocument
{
    public string FilePath { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public List<EelProperty> Properties { get; set; } = [];
    public string Contents { get; set; } = "";

    public bool HasDefaults => Properties.Any(p => p.HasDefault);
    public bool CanRestoreDefaults => Properties.Any(p => p.HasDefault && !p.IsDefault());
}

public static partial class EelScriptParser
{
    [GeneratedRegex(@"(?:^|(?<=\n))\s*desc:\s*([^\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex DescRegex();

    [GeneratedRegex(@"(?:^|(?<=\n))\s*author:\s*([^\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AuthorRegex();

    [GeneratedRegex(@"(?:^|(?<=\n))[\W/]*tags:\s*([^\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex TagsRegex();

    [GeneratedRegex(@"^(?<var>\w+):(?<def>-?\d+\.?\d*)?<(?<min>-?\d+\.?\d*),(?<max>-?\d+\.?\d*),?(?<step>-?\d+\.?\d*)?\{(?<opt>[^\}]*)\}>(?<desc>[^\r\n]+)")]
    private static partial Regex ListDefRegex();

    [GeneratedRegex(@"^(?<var>\w+):(?<def>-?\d+\.?\d*)?<(?<min>-?\d+\.?\d*),(?<max>-?\d+\.?\d*),?(?<step>-?\d+\.?\d*)?>(?<desc>[^\r\n]+)")]
    private static partial Regex RangeDefRegex();

    public static EelScriptDocument Parse(string contents, string filePath = "")
    {
        var doc = new EelScriptDocument
        {
            FilePath = filePath,
            Contents = contents ?? ""
        };
        if (string.IsNullOrEmpty(doc.Contents))
            return doc;

        var dm = DescRegex().Match(doc.Contents);
        doc.Description = dm.Success ? dm.Groups[1].Value.Trim() : Path.GetFileNameWithoutExtension(filePath);

        var am = AuthorRegex().Match(doc.Contents);
        if (am.Success) doc.Author = am.Groups[1].Value.Trim();

        var tm = TagsRegex().Match(doc.Contents);
        if (tm.Success)
        {
            doc.Tags = tm.Groups[1].Value
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }

        var inv = CultureInfo.InvariantCulture;
        foreach (var rawLine in doc.Contents.Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '@') continue;

            var lm = ListDefRegex().Match(line);
            if (lm.Success)
            {
                string key = lm.Groups["var"].Value;
                string optRaw = lm.Groups["opt"].Value;
                string desc = lm.Groups["desc"].Value.Trim();
                int? def = int.TryParse(lm.Groups["def"].Value, NumberStyles.Integer, inv, out int dVal) ? dVal : null;
                double? cur = FindVariableValue(key, doc.Contents);
                if (cur.HasValue)
                {
                    var options = optRaw.Split(',').Select(o => o.Trim()).ToList();
                    if (options.Count > 0)
                        doc.Properties.Add(new EelListProperty(key, desc, def, (int)Math.Round(cur.Value), options));
                }
                continue;
            }

            var rm = RangeDefRegex().Match(line);
            if (rm.Success)
            {
                string key = rm.Groups["var"].Value;
                string desc = rm.Groups["desc"].Value.Trim();
                if (double.TryParse(rm.Groups["min"].Value, NumberStyles.Float, inv, out double min) &&
                    double.TryParse(rm.Groups["max"].Value, NumberStyles.Float, inv, out double max) &&
                    max > min)
                {
                    double? def = double.TryParse(rm.Groups["def"].Value, NumberStyles.Float, inv, out double dVal) ? dVal : null;
                    double step = double.TryParse(rm.Groups["step"].Value, NumberStyles.Float, inv, out double sVal) ? sVal : 0.1;
                    double? cur = FindVariableValue(key, doc.Contents);
                    if (cur.HasValue)
                        doc.Properties.Add(new EelNumberRangeProperty(key, desc, def, cur.Value, min, max, step));
                }
            }
        }
        return doc;
    }

    private static Regex BuildAssignmentRegex(string key) =>
        new($@"\b{Regex.Escape(key)}\s*=\s*(-?\d+\.?\d*)\s*;", RegexOptions.CultureInvariant);

    public static double? FindVariableValue(string key, string contents)
    {
        var m = BuildAssignmentRegex(key).Match(contents);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return v;
        return null;
    }

    public static string UpdatePropertyInSource(string contents, EelProperty prop)
    {
        var rx = BuildAssignmentRegex(prop.Key);
        var m = rx.Match(contents);
        if (!m.Success) return contents;
        var grp = m.Groups[1];
        return contents[..grp.Index] + prop.ValueAsString() + contents[(grp.Index + grp.Length)..];
    }

    public static string RestoreDefaultsInSource(EelScriptDocument doc)
    {
        string text = doc.Contents;
        foreach (var p in doc.Properties)
        {
            if (p.HasDefault)
            {
                p.RestoreDefault();
                text = UpdatePropertyInSource(text, p);
            }
        }
        doc.Contents = text;
        return text;
    }
}
