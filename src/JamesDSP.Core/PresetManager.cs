namespace JamesDSP.Core;

public sealed record PresetItem(string Name, string FilePath);

public sealed class PresetManager
{
    public string PresetsDirectory { get; }

    public PresetManager(string? presetsDir = null)
    {
        PresetsDirectory = presetsDir ?? JamesDspPaths.PresetsDirectory;
    }

    public List<PresetItem> ListPresets()
    {
        if (!Directory.Exists(PresetsDirectory)) return [];
        return Directory.EnumerateFiles(PresetsDirectory, "*.conf")
            .Select(p => new PresetItem(Path.GetFileNameWithoutExtension(p), p))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string SavePreset(string name, DspConfigModel config)
    {
        Directory.CreateDirectory(PresetsDirectory);
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(safe))
            throw new ArgumentException("预设名称不能为空", nameof(name));
        var path = Path.Combine(PresetsDirectory, safe + ".conf");
        config.SaveToFileAtomic(path);
        return path;
    }

    public DspConfigModel LoadPreset(string path) => DspConfigModel.LoadFromFile(path);

    public void DeletePreset(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }
}
