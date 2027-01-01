namespace JamesDSP.Core;

public sealed record PresetItem(string Name, string FilePath);

public sealed class PresetManager
{
    private readonly Dictionary<string, (DateTime LastWriteTimeUtc, long Length, string CanonicalConf)> _canonicalCache =
        new(StringComparer.OrdinalIgnoreCase);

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

    public PresetItem? FindMatchingPreset(DspConfigModel currentConfig, string? preferredName = null)
    {
        ArgumentNullException.ThrowIfNull(currentConfig);
        string target = currentConfig.ToConfString(includeExtended: true);
        var presets = ListPresets();
        if (presets.Count == 0)
        {
            _canonicalCache.Clear();
            return null;
        }

        // Prune cache entries for files that no longer exist in PresetsDirectory
        if (_canonicalCache.Count > 0)
        {
            var livePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in presets)
                livePaths.Add(Path.GetFullPath(p.FilePath));
            var staleKeys = _canonicalCache.Keys.Where(k => !livePaths.Contains(k)).ToList();
            foreach (var k in staleKeys)
                _canonicalCache.Remove(k);
        }

        bool Matches(PresetItem item)
        {
            try
            {
                string fullPath = Path.GetFullPath(item.FilePath);
                var fi = new FileInfo(fullPath);
                if (!fi.Exists)
                {
                    _canonicalCache.Remove(fullPath);
                    return false;
                }

                if (_canonicalCache.TryGetValue(fullPath, out var cached) &&
                    cached.LastWriteTimeUtc == fi.LastWriteTimeUtc &&
                    cached.Length == fi.Length)
                {
                    return string.Equals(cached.CanonicalConf, target, StringComparison.Ordinal);
                }

                var loaded = LoadPreset(fullPath);
                string canonical = loaded.ToConfString(includeExtended: true);
                _canonicalCache[fullPath] = (fi.LastWriteTimeUtc, fi.Length, canonical);
                return string.Equals(canonical, target, StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        PresetItem? preferred = null;
        if (!string.IsNullOrWhiteSpace(preferredName))
        {
            preferred = presets.FirstOrDefault(p =>
                string.Equals(p.Name, preferredName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (preferred != null && Matches(preferred))
                return preferred;
        }

        foreach (var p in presets)
        {
            if (preferred != null && string.Equals(p.FilePath, preferred.FilePath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Matches(p))
                return p;
        }

        return null;
    }

    public string SavePreset(string name, DspConfigModel config)
    {
        Directory.CreateDirectory(PresetsDirectory);
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        if (string.IsNullOrWhiteSpace(safe))
            throw new ArgumentException("Preset name cannot be empty.", nameof(name));
        var path = Path.Combine(PresetsDirectory, safe + ".conf");
        config.SaveToFileAtomic(path);
        _canonicalCache.Remove(Path.GetFullPath(path));
        return path;
    }

    public DspConfigModel LoadPreset(string path) => DspConfigModel.LoadFromFile(path);

    public void DeletePreset(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        if (!string.IsNullOrWhiteSpace(path))
            _canonicalCache.Remove(Path.GetFullPath(path));
    }
}
