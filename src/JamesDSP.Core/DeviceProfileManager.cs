using System.Text.Json;

namespace JamesDSP.Core;

public sealed class DeviceProfileSettings
{
    public bool AutoSwitchEnabled { get; set; }
    public string LastDeviceGuid { get; set; } = "";
}

public sealed class DeviceProfileManager
{
    private readonly string _profilesDir;
    private readonly string _settingsPath;

    public DeviceProfileSettings Settings { get; private set; }

    public DeviceProfileManager()
    {
        _profilesDir = Path.Combine(JamesDspPaths.DataDirectory, "device_profiles");
        _settingsPath = Path.Combine(JamesDspPaths.DataDirectory, "device_profiles.json");
        Settings = LoadSettings();
    }

    private string GetProfilePath(string deviceGuid)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new string(deviceGuid.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return Path.Combine(_profilesDir, $"{safe}.conf");
    }

    private DeviceProfileSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var parsed = JsonSerializer.Deserialize<DeviceProfileSettings>(File.ReadAllText(_settingsPath));
                if (parsed != null) return parsed;
            }
        }
        catch { }
        return new DeviceProfileSettings();
    }

    public void SaveSettings()
    {
        Directory.CreateDirectory(JamesDspPaths.DataDirectory);
        string json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_settingsPath, json);
    }

    public bool HasProfile(string deviceGuid) =>
        !string.IsNullOrWhiteSpace(deviceGuid) && File.Exists(GetProfilePath(deviceGuid));

    public void SaveProfile(string deviceGuid, DspConfigModel config)
    {
        if (string.IsNullOrWhiteSpace(deviceGuid)) return;
        Directory.CreateDirectory(_profilesDir);
        config.SaveToFileAtomic(GetProfilePath(deviceGuid));
    }

    public bool TryLoadProfile(string deviceGuid, out DspConfigModel config)
    {
        config = new DspConfigModel();
        if (string.IsNullOrWhiteSpace(deviceGuid)) return false;
        string path = GetProfilePath(deviceGuid);
        if (!File.Exists(path)) return false;
        config = DspConfigModel.LoadFromFile(path);
        return true;
    }

    public void DeleteProfile(string deviceGuid)
    {
        if (string.IsNullOrWhiteSpace(deviceGuid)) return;
        string path = GetProfilePath(deviceGuid);
        if (File.Exists(path)) File.Delete(path);
    }

    public void CopyProfile(string sourceGuid, string destinationGuid)
    {
        if (string.IsNullOrWhiteSpace(sourceGuid) || string.IsNullOrWhiteSpace(destinationGuid)) return;
        string src = GetProfilePath(sourceGuid);
        if (!File.Exists(src)) return;
        Directory.CreateDirectory(_profilesDir);
        File.Copy(src, GetProfilePath(destinationGuid), overwrite: true);
    }
}
