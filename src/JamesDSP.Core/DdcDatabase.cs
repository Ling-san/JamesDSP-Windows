using System.Text;
using System.Text.Json;

namespace JamesDSP.Core;

public sealed record DdcEntry(string Brand, string Model, string Sr44100, string Sr48000)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Brand) ? Model : $"{Brand} - {Model}";

    public string ToVdcContent() => $"SR_44100:{Sr44100}\nSR_48000:{Sr48000}\n";
}

public sealed class DdcDatabase
{
    public List<DdcEntry> Entries { get; } = [];

    public static DdcDatabase LoadFromFile(string jsonPath)
    {
        var db = new DdcDatabase();
        if (!File.Exists(jsonPath)) return db;

        var raw = File.ReadAllText(jsonPath, Encoding.UTF8);
        using var doc = JsonDocument.Parse(raw);
        if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var brandProp in doc.RootElement.EnumerateObject())
            {
                if (brandProp.Value.ValueKind == JsonValueKind.Object)
                {
                    // Format: { "Brand": { "Model": { "SR_44100": "...", "SR_48000": "..." } } }
                    foreach (var modelProp in brandProp.Value.EnumerateObject())
                    {
                        TryAddEntry(db, brandProp.Name, modelProp.Name, modelProp.Value);
                    }
                }
                else if (brandProp.Value.ValueKind == JsonValueKind.String)
                {
                    // Alternate flat key/value format: { "Name": "SR_44100:...\nSR_48000:..." }
                    var text = brandProp.Value.GetString() ?? "";
                    ParseCombinedString(db, "", brandProp.Name, text);
                }
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string company = el.TryGetProperty("Company", out var c) ? (c.GetString() ?? "") : "";
                string model = el.TryGetProperty("Model", out var m) ? (m.GetString() ?? "") : "";
                string s44 = el.TryGetProperty("SR_44100_Coeffs", out var a) ? (a.GetString() ?? "")
                    : el.TryGetProperty("SR_44100", out var a2) ? (a2.GetString() ?? "") : "";
                string s48 = el.TryGetProperty("SR_48000_Coeffs", out var b) ? (b.GetString() ?? "")
                    : el.TryGetProperty("SR_48000", out var b2) ? (b2.GetString() ?? "") : "";
                if (!string.IsNullOrEmpty(model) && !string.IsNullOrEmpty(s44) && !string.IsNullOrEmpty(s48))
                {
                    db.Entries.Add(new DdcEntry(company, model, s44, s48));
                }
            }
        }

        db.Entries.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return db;
    }

    private static void TryAddEntry(DdcDatabase db, string brand, string model, JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            string s44 = el.TryGetProperty("SR_44100", out var a) ? (a.GetString() ?? "") : "";
            string s48 = el.TryGetProperty("SR_48000", out var b) ? (b.GetString() ?? "") : "";
            if (!string.IsNullOrEmpty(s44) && !string.IsNullOrEmpty(s48))
                db.Entries.Add(new DdcEntry(brand, model, s44, s48));
        }
        else if (el.ValueKind == JsonValueKind.String)
        {
            ParseCombinedString(db, brand, model, el.GetString() ?? "");
        }
    }

    private static void ParseCombinedString(DdcDatabase db, string brand, string model, string text)
    {
        int i44 = text.IndexOf("SR_44100:", StringComparison.OrdinalIgnoreCase);
        int i48 = text.IndexOf("SR_48000:", StringComparison.OrdinalIgnoreCase);
        if (i44 < 0 || i48 < 0) return;
        string s44 = i44 < i48 ? text[(i44 + 9)..i48].Trim() : text[(i44 + 9)..].Trim();
        string s48 = i48 < i44 ? text[(i48 + 9)..i44].Trim() : text[(i48 + 9)..].Trim();
        if (!string.IsNullOrEmpty(s44) && !string.IsNullOrEmpty(s48))
            db.Entries.Add(new DdcEntry(brand, model, s44, s48));
    }

    public string ExportEntryToVdc(DdcEntry entry, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var invalid = Path.GetInvalidFileNameChars();
        var safeName = new string(entry.DisplayName.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        var path = Path.Combine(outputDirectory, safeName + ".vdc");
        File.WriteAllText(path, entry.ToVdcContent(), new UTF8Encoding(false));
        return path;
    }
}
