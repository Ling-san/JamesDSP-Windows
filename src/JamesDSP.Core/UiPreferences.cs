using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JamesDSP.Core;

public sealed class UiPreferences
{
    public string Language { get; set; } = "auto";
    public string ActivePresetName { get; set; } = "";
}

public static class UiPreferencesManager
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string NormalizeLanguageSetting(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "auto";

        string s = raw.Trim().Replace('_', '-');
        if (s.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return "auto";
        if (s.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
            return "zh-CN";
        if (s.Equals("en", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            return "en-US";

        return "auto";
    }

    public static string ResolveEffectiveLanguage(string? setting, CultureInfo? systemCulture = null)
    {
        string normalized = NormalizeLanguageSetting(setting);
        if (normalized == "zh-CN" || normalized == "en-US")
            return normalized;

        var culture = systemCulture ?? CultureInfo.CurrentUICulture;
        return culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? "zh-CN"
            : "en-US";
    }

    public static UiPreferences Load()
    {
        string path = JamesDspPaths.UiSettingsPath;
        if (!File.Exists(path))
            return new UiPreferences();

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF');
            var prefs = JsonSerializer.Deserialize<UiPreferences>(json, JsonOptions) ?? new UiPreferences();
            prefs.Language = NormalizeLanguageSetting(prefs.Language);
            prefs.ActivePresetName = (prefs.ActivePresetName ?? "").Trim();
            return prefs;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new UiPreferences();
        }
    }

    public static void Save(UiPreferences prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        prefs.Language = NormalizeLanguageSetting(prefs.Language);
        prefs.ActivePresetName = (prefs.ActivePresetName ?? "").Trim();

        string dir = JamesDspPaths.UserLocalDirectory;
        Directory.CreateDirectory(dir);
        string path = JamesDspPaths.UiSettingsPath;
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        string json = JsonSerializer.Serialize(prefs, JsonOptions);
        try
        {
            File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmp))
                    File.Delete(tmp);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
