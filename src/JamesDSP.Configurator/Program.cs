using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using JamesDSP.Core;
using Microsoft.Win32;

namespace JamesDSP.Configurator;

internal static class Program
{
    private const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
    private const string ChildApoRoot = @"SOFTWARE\JamesDSP\ChildAPOs";
    private const string ProtectedAudioKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";
    private const string ProtectedAudioVal = "DisableProtectedAudioDG";

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length == 0)
        {
            PrintUsage();
            return 1;
        }

        try
        {
            string cmd = args[0].ToLowerInvariant();
            return cmd switch
            {
                "--list-devices" => CmdListDevices(),
                "--diagnose" => CmdDiagnose(),
                "--register-dll" => args.Length >= 2 ? CmdRegisterDll(args[1]) : Fail("Missing DLL path"),
                "--unregister-dll" => CmdUnregisterDll(),
                "--install-device" => CmdInstallDevice(args),
                "--install-default-device" => CmdInstallDefaultDevice(args),
                "--probe-device" => args.Length >= 2 ? CmdProbeDevice(args[1]) : Fail("Missing endpoint GUID"),
                "--uninstall-device" => args.Length >= 2 ? CmdUninstallDevice(args[1]) : Fail("Missing endpoint GUID"),
                "--uninstall-all-devices" => CmdUninstallAllDevices(),
                "--restart-audio" => CmdRestartAudio(),
                _ => Fail($"Unknown command: {cmd}")
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail($"Access denied (run as Administrator): {ex.Message}", 5);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message, 2);
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("JamesDSP.Configurator commands:");
        Console.WriteLine("  --list-devices");
        Console.WriteLine("  --diagnose");
        Console.WriteLine("  --register-dll <sourceDllPath>");
        Console.WriteLine("  --unregister-dll");
        Console.WriteLine("  --install-device <endpointGuid> [--mode auto|composite-efx|composite-mfx|composite-sfx|direct-efx|direct-mfx|direct-sfx]");
        Console.WriteLine("  --install-default-device [--mode auto|composite-efx|composite-mfx|composite-sfx|direct-efx|direct-mfx|direct-sfx]");
        Console.WriteLine("  --probe-device <endpointGuid>");
        Console.WriteLine("  --uninstall-device <endpointGuid>");
        Console.WriteLine("  --uninstall-all-devices");
        Console.WriteLine("  --restart-audio");
    }

    private static int Fail(string message, int code = 1)
    {
        Console.Error.WriteLine($"[ERROR] {message}");
        return code;
    }

    private static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int CmdListDevices()
    {
        var devices = AudioDeviceInspector.EnumerateRenderEndpoints();
        Console.WriteLine(JsonSerializer.Serialize(devices, JsonOpts));
        return 0;
    }

    private static int CmdDiagnose()
    {
        bool dllExists = File.Exists(JamesDspPaths.InstalledApoDllPath);
        bool dllRegistered = AudioDeviceInspector.IsDllRegistered();
        bool dataDirExists = Directory.Exists(JamesDspPaths.DataDirectory);
        int disableProtected = 0;
        using (var k = Registry.LocalMachine.OpenSubKey(ProtectedAudioKey))
        {
            if (k != null) disableProtected = Convert.ToInt32(k.GetValue(ProtectedAudioVal, 0));
        }

        string[] traceTail = ReadTraceTail(JamesDspPaths.ApoTraceLogPath, 25);

        using var ipc = new IpcBridge();
        var tele = ipc.ReadTelemetry();
        var report = new
        {
            isAdmin = IsAdministrator(),
            installedDllPath = JamesDspPaths.InstalledApoDllPath,
            installedDllExists = dllExists,
            comAndApoRegistered = dllRegistered,
            disableProtectedAudioDG = disableProtected,
            dataDirectory = JamesDspPaths.DataDirectory,
            dataDirectoryExists = dataDirExists,
            audioConfExists = File.Exists(JamesDspPaths.AudioConfPath),
            ipcStructSize = Marshal.SizeOf<JamesDspIpcState>(),
            apoLive = tele.IsApoLive,
            activeInstances = tele.ActiveInstances,
            sampleRate = tele.SampleRate,
            channels = tele.ChannelCount,
            lastProcessUs = tele.LastProcessUs,
            activeEndpointGuid = tele.ActiveEndpointGuid,
            installedEndpoints = AudioDeviceInspector.EnumerateRenderEndpoints()
                .Where(d => d.IsJamesDspInstalled)
                .Select(d => new { d.Guid, d.Name, d.InstalledMode })
                .ToList(),
            apoTraceTail = traceTail
        };
        Console.WriteLine(JsonSerializer.Serialize(report, JsonOpts));
        return 0;
    }

    private static string[] ReadTraceTail(string path, int maxLines)
    {
        try
        {
            if (!File.Exists(path)) return [];
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var lines = new List<string>();
            while (!sr.EndOfStream)
            {
                var line = sr.ReadLine();
                if (line != null) lines.Add(line);
            }
            if (lines.Count <= maxLines) return lines.ToArray();
            return lines.Skip(lines.Count - maxLines).ToArray();
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static int CmdRegisterDll(string sourceDll)
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --register-dll", 5);
        if (!File.Exists(sourceDll)) return Fail($"Source DLL not found: {sourceDll}");

        // 1. Copy DLL to C:\Program Files\JamesDSP\JamesDSPAPO.dll
        Directory.CreateDirectory(JamesDspPaths.ProgramInstallDirectory);
        string destDll = JamesDspPaths.InstalledApoDllPath;
        if (!string.Equals(Path.GetFullPath(sourceDll), Path.GetFullPath(destDll), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                File.Copy(sourceDll, destDll, overwrite: true);
            }
            catch (IOException)
            {
                // Rename locked DLL aside before replacing (loaded in audiodg.exe)
                string old = destDll + ".old_" + DateTime.UtcNow.Ticks;
                File.Move(destDll, old);
                File.Copy(sourceDll, destDll, overwrite: true);
            }
        }
        GrantReadExecuteToLocalService(destDll);

        // 2. Prepare %ProgramData%\JamesDSP with explicit ACLs for Users and LOCAL SERVICE
        Directory.CreateDirectory(JamesDspPaths.DataDirectory);
        Directory.CreateDirectory(JamesDspPaths.PresetsDirectory);
        Directory.CreateDirectory(JamesDspPaths.BackupsDirectory);
        Directory.CreateDirectory(Path.Combine(JamesDspPaths.DataDirectory, "user_assets"));
        GrantModifyOnDirectory(JamesDspPaths.DataDirectory);

        string programAssets = Path.Combine(JamesDspPaths.ProgramInstallDirectory, "assets");
        if (Directory.Exists(programAssets))
        {
            GrantReadExecuteOnDirectoryToLocalService(programAssets);
        }

        if (!File.Exists(JamesDspPaths.AudioConfPath))
        {
            new DspConfigModel().SaveToFileAtomic(JamesDspPaths.AudioConfPath);
        }

        // Copy bundled assets next to exe if present
        string srcAssets = Path.Combine(AppContext.BaseDirectory, "assets");
        string dstAssets = Path.Combine(JamesDspPaths.DataDirectory, "assets");
        if (Directory.Exists(srcAssets))
        {
            CopyDirectoryRecursive(srcAssets, dstAssets);
        }

        // 3. Register COM & APO entries via regsvr32 /s
        int rc = RunProcess("regsvr32.exe", $"/s \"{destDll}\"");
        if (rc != 0) return Fail($"regsvr32 failed with code {rc}");

        // 4. Allow unsigned APOs in Protected Audio Device Graph
        using (var k = Registry.LocalMachine.CreateSubKey(ProtectedAudioKey, writable: true))
        {
            k.SetValue(ProtectedAudioVal, 1, RegistryValueKind.DWord);
        }

        Console.WriteLine($"Registered {destDll} successfully.");
        return 0;
    }

    private static int CmdUnregisterDll()
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --unregister-dll", 5);
        string destDll = JamesDspPaths.InstalledApoDllPath;
        if (File.Exists(destDll))
        {
            RunProcess("regsvr32.exe", $"/u /s \"{destDll}\"");
        }
        Console.WriteLine("Unregistered JamesDSPAPO COM/APO entries.");
        return 0;
    }

    private sealed class FxBackupValue
    {
        public bool Existed { get; set; }
        public string Kind { get; set; } = "";
        public string? StringVal { get; set; }
        public string[]? MultiVal { get; set; }
        public int? DwordVal { get; set; }
    }

    private sealed class EndpointBackup
    {
        public string EndpointGuid { get; set; } = "";
        public bool FxPropertiesExisted { get; set; }
        public string Mode { get; set; } = "";
        public Dictionary<string, FxBackupValue> Values { get; set; } = new();
    }

    private static readonly string[] BackedUpKeys =
    [
        AudioDeviceInspector.KeyFxAssociation,
        AudioDeviceInspector.KeySfx,
        AudioDeviceInspector.KeyMfx,
        AudioDeviceInspector.KeyEfx,
        AudioDeviceInspector.KeyCompSfx,
        AudioDeviceInspector.KeyCompMfx,
        AudioDeviceInspector.KeyCompEfx,
        AudioDeviceInspector.KeySfxModes,
        AudioDeviceInspector.KeyMfxModes,
        AudioDeviceInspector.KeyEfxModes,
        AudioDeviceInspector.KeyDisableEnhancements
    ];

    private static int CmdProbeDevice(string guid)
    {
        var result = ApoLiveProbe.ProbeEndpointSilent(guid.Trim(), 300);
        Console.WriteLine(JsonSerializer.Serialize(result, JsonOpts));
        return 0;
    }

    private static int CmdInstallDevice(string[] args)
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --install-device", 5);
        if (args.Length < 2) return Fail("Missing endpoint GUID");

        string guid = args[1].Trim();
        string mode = "auto";
        for (int i = 2; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--mode", StringComparison.OrdinalIgnoreCase))
                mode = args[i + 1].Trim().ToLowerInvariant();
        }

        if (mode is not ("auto" or "composite-efx" or "composite-mfx" or "composite-sfx" or "direct-efx" or "direct-mfx" or "direct-sfx"))
            return Fail($"Invalid mode: {mode}");

        // Auto-sync newer bundled JamesDSPAPO.dll if missing, unregistered, or hash differs
        string localDll = Path.Combine(AppContext.BaseDirectory, "JamesDSPAPO.dll");
        if (File.Exists(localDll))
        {
            bool needsRegister = !AudioDeviceInspector.IsDllRegistered() ||
                                 !File.Exists(JamesDspPaths.InstalledApoDllPath) ||
                                 !FilesHaveSameSha256(localDll, JamesDspPaths.InstalledApoDllPath);
            if (needsRegister)
            {
                int regRc = CmdRegisterDll(localDll);
                if (regRc != 0) return regRc;
            }
        }

        if (!AudioDeviceInspector.IsDllRegistered())
            return Fail("JamesDSPAPO.dll is not registered. Run --register-dll first.");

        string devKeyPath = $@"{RenderRoot}\{guid}";
        string fxKeyPath = $@"{devKeyPath}\FxProperties";

        // Ensure registry write permission (TrustedInstaller ownership takeover if needed)
        TakeOwnershipAndGrantAdmins($@"MACHINE\{devKeyPath}");
        if (Registry.LocalMachine.OpenSubKey(fxKeyPath) != null)
            TakeOwnershipAndGrantAdmins($@"MACHINE\{fxKeyPath}");

        using var devKey = Registry.LocalMachine.OpenSubKey(devKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Endpoint not found: {guid}");

        bool fxExisted = false;
        using (var existing = devKey.OpenSubKey("FxProperties"))
            fxExisted = existing != null;

        // Save original backup ONLY if no backup exists yet (preserve true pre-JamesDSP state).
        // If a backup already exists (re-install / mode switch), restore backed-up values first
        // so switching modes never leaves stale CLSIDs or old wrong FxAssociation behind.
        Directory.CreateDirectory(JamesDspPaths.BackupsDirectory);
        string backupPath = Path.Combine(JamesDspPaths.BackupsDirectory, $"{guid.Trim('{', '}')}.json");
        bool pristineFxExisted = fxExisted;
        bool hasOriginalEfx = false;
        if (!File.Exists(backupPath))
        {
            var backup = new EndpointBackup
            {
                EndpointGuid = guid,
                FxPropertiesExisted = fxExisted,
                Mode = mode
            };
            using var fxRead = devKey.OpenSubKey("FxProperties");
            foreach (var name in BackedUpKeys)
            {
                var bv = new FxBackupValue { Existed = false };
                if (fxRead != null)
                {
                    var raw = fxRead.GetValue(name);
                    if (raw != null)
                    {
                        bv.Existed = true;
                        var kind = fxRead.GetValueKind(name);
                        bv.Kind = kind.ToString();
                        if (kind == RegistryValueKind.String) bv.StringVal = raw.ToString();
                        else if (kind == RegistryValueKind.MultiString) bv.MultiVal = (string[])raw;
                        else if (kind == RegistryValueKind.DWord) bv.DwordVal = Convert.ToInt32(raw);
                    }
                }
                backup.Values[name] = bv;
            }
            File.WriteAllText(backupPath, JsonSerializer.Serialize(backup, JsonOpts), new UTF8Encoding(false));
            pristineFxExisted = backup.FxPropertiesExisted;
            hasOriginalEfx = BackupHasOriginalEfx(backup);
        }
        else
        {
            var backup = JsonSerializer.Deserialize<EndpointBackup>(File.ReadAllText(backupPath, Encoding.UTF8));
            if (backup != null)
            {
                pristineFxExisted = backup.FxPropertiesExisted;
                hasOriginalEfx = BackupHasOriginalEfx(backup);
            }
            RestoreBackupValues(devKey, backupPath, deleteBackup: false);
            Registry.LocalMachine.DeleteSubKeyTree($@"{ChildApoRoot}\{guid}", throwOnMissingSubKey: false);
        }

        if (mode == "auto")
        {
            string[] candidates = ApoInstallPlanner.GetCandidateModes(hasOriginalEfx);
            var attempts = new List<object>();

            foreach (string candidate in candidates)
            {
                RestoreBackupValues(devKey, backupPath, deleteBackup: false);
                Registry.LocalMachine.DeleteSubKeyTree($@"{ChildApoRoot}\{guid}", throwOnMissingSubKey: false);

                ApplyModeToEndpoint(devKey, guid, pristineFxExisted, candidate);
                RestartAudioService();
                Thread.Sleep(400);

                var probe = ApoLiveProbe.ProbeEndpointSilent(guid, 300);
                attempts.Add(new
                {
                    mode = candidate,
                    probe.StreamOpened,
                    probe.ApoHeartbeatIncreased,
                    probe.TraceGrew,
                    probe.HeartbeatDelta,
                    probe.TraceByteDelta,
                    probe.Detail
                });

                if (probe.ApoHeartbeatIncreased || probe.TraceGrew)
                {
                    Console.WriteLine($"Installed JamesDSP (auto -> {candidate}) on endpoint {guid} [LIVE VERIFIED].");
                    Console.WriteLine(JsonSerializer.Serialize(new { verifiedMode = candidate, hasOriginalEfx, attempts }, JsonOpts));
                    return 0;
                }

                if (!probe.StreamOpened)
                {
                    Console.WriteLine($"Installed JamesDSP (auto -> {candidate}) on endpoint {guid} [NO LIVE PROBE: endpoint inactive/disconnected].");
                    Console.WriteLine(JsonSerializer.Serialize(new { selectedMode = candidate, liveVerified = false, hasOriginalEfx, attempts }, JsonOpts));
                    return 0;
                }
            }

            // All candidates failed live probing on an active endpoint: fall back to first preferred candidate.
            string fallbackMode = candidates[0];
            RestoreBackupValues(devKey, backupPath, deleteBackup: false);
            Registry.LocalMachine.DeleteSubKeyTree($@"{ChildApoRoot}\{guid}", throwOnMissingSubKey: false);
            ApplyModeToEndpoint(devKey, guid, pristineFxExisted, fallbackMode);
            RestartAudioService();

            Console.WriteLine($"Installed JamesDSP (auto -> {fallbackMode}) on endpoint {guid} [UNVERIFIED: all candidates failed live probe].");
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                selectedMode = fallbackMode,
                liveVerified = false,
                hasOriginalEfx,
                attempts,
                apoTraceTail = ReadTraceTail(JamesDspPaths.ApoTraceLogPath, 25)
            }, JsonOpts));
            return 0;
        }

        ApplyModeToEndpoint(devKey, guid, pristineFxExisted, mode);
        RestartAudioService();
        Console.WriteLine($"Installed JamesDSP ({mode}) on endpoint {guid}.");
        return 0;
    }

    private static bool BackupHasOriginalEfx(EndpointBackup backup) =>
        (backup.Values.TryGetValue(AudioDeviceInspector.KeyEfx, out var efx) && efx.Existed) ||
        (backup.Values.TryGetValue(AudioDeviceInspector.KeyCompEfx, out var compEfx) && compEfx.Existed);

    private static void ApplyModeToEndpoint(RegistryKey devKey, string guid, bool pristineFxExisted, string concreteMode)
    {
        using var fx = devKey.CreateSubKey("FxProperties", writable: true);
        if (!pristineFxExisted)
        {
            fx.SetValue(AudioDeviceInspector.KeyFxAssociation, AudioDeviceInspector.DefaultFxAssociation, RegistryValueKind.String);
        }

        switch (concreteMode)
        {
            case "composite-efx":
                InstallComposite(fx, AudioDeviceInspector.KeyEfx, AudioDeviceInspector.KeyCompEfx,
                    AudioDeviceInspector.KeyEfxModes, AudioDeviceInspector.ClsidEfx);
                break;
            case "composite-mfx":
                InstallComposite(fx, AudioDeviceInspector.KeyMfx, AudioDeviceInspector.KeyCompMfx,
                    AudioDeviceInspector.KeyMfxModes, AudioDeviceInspector.ClsidMfx);
                break;
            case "composite-sfx":
                InstallComposite(fx, AudioDeviceInspector.KeySfx, AudioDeviceInspector.KeyCompSfx,
                    AudioDeviceInspector.KeySfxModes, AudioDeviceInspector.ClsidSfx);
                break;
            case "direct-efx":
                InstallDirect(fx, guid, "EFXChild", AudioDeviceInspector.KeyEfx, AudioDeviceInspector.KeyCompEfx,
                    AudioDeviceInspector.KeyEfxModes, AudioDeviceInspector.ClsidEfx);
                break;
            case "direct-mfx":
                InstallDirect(fx, guid, "MFXChild", AudioDeviceInspector.KeyMfx, AudioDeviceInspector.KeyCompMfx,
                    AudioDeviceInspector.KeyMfxModes, AudioDeviceInspector.ClsidMfx);
                break;
            case "direct-sfx":
                InstallDirect(fx, guid, "SFXChild", AudioDeviceInspector.KeySfx, AudioDeviceInspector.KeyCompSfx,
                    AudioDeviceInspector.KeySfxModes, AudioDeviceInspector.ClsidSfx);
                break;
        }

        // Clear DisableEnhancements so Windows runs APOs
        fx.DeleteValue(AudioDeviceInspector.KeyDisableEnhancements, throwOnMissingValue: false);
    }

    private static bool FilesHaveSameSha256(string pathA, string pathB)
    {
        try
        {
            using var sA = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sB = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] hA = System.Security.Cryptography.SHA256.HashData(sA);
            byte[] hB = System.Security.Cryptography.SHA256.HashData(sB);
            return hA.SequenceEqual(hB);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string[] ReadMulti(RegistryKey fx, string key)
    {
        var v = fx.GetValue(key);
        if (v is string[] arr) return arr.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (v is string s && !string.IsNullOrWhiteSpace(s)) return [s];
        return [];
    }

    private static string? NormalizeSlotToSingle(RegistryKey fx, string singleKey, string compKey, params string[] excludeClsids)
    {
        var candidates = new List<string>();
        var single = fx.GetValue(singleKey)?.ToString();
        if (!string.IsNullOrWhiteSpace(single) && !excludeClsids.Contains(single, StringComparer.OrdinalIgnoreCase))
            candidates.Add(single);

        foreach (var g in ReadMulti(fx, compKey))
        {
            if (!excludeClsids.Contains(g, StringComparer.OrdinalIgnoreCase) &&
                !candidates.Contains(g, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(g);
            }
        }

        fx.DeleteValue(compKey, throwOnMissingValue: false);

        if (candidates.Count > 1)
        {
            Console.Error.WriteLine($"[WARN] Slot {compKey} had {candidates.Count} original CLSIDs; keeping {candidates[0]} in single-APO mode (dropped: {string.Join(", ", candidates.Skip(1))}).");
        }

        return candidates.Count > 0 ? candidates[0] : null;
    }

    private static void MigrateLegacySlotToComposite(RegistryKey fx, string singleKey, string compKey, string modesKey)
    {
        var list = new List<string>(ReadMulti(fx, compKey));

        var single = fx.GetValue(singleKey)?.ToString();
        if (!string.IsNullOrWhiteSpace(single))
        {
            if (!list.Contains(single, StringComparer.OrdinalIgnoreCase))
                list.Add(single);
            fx.DeleteValue(singleKey, throwOnMissingValue: false);
        }

        if (list.Count > 0)
        {
            fx.SetValue(compKey, list.ToArray(), RegistryValueKind.MultiString);
            if (fx.GetValue(modesKey) == null)
                fx.SetValue(modesKey, new[] { AudioDeviceInspector.DefaultProcessingMode }, RegistryValueKind.MultiString);
        }
    }

    private static void InstallComposite(RegistryKey fx, string singleKey, string compKey, string modesKey, string ourClsid)
    {
        // Windows 11 Audio Endpoint Builder must NOT mix legacy PKEY_FX_* (,5/,6/,7)
        // with PKEY_CompositeFX_* (,13/,14/,15) on the same endpoint. Migrate ALL slots cleanly!
        MigrateLegacySlotToComposite(fx, AudioDeviceInspector.KeySfx, AudioDeviceInspector.KeyCompSfx, AudioDeviceInspector.KeySfxModes);
        MigrateLegacySlotToComposite(fx, AudioDeviceInspector.KeyMfx, AudioDeviceInspector.KeyCompMfx, AudioDeviceInspector.KeyMfxModes);
        MigrateLegacySlotToComposite(fx, AudioDeviceInspector.KeyEfx, AudioDeviceInspector.KeyCompEfx, AudioDeviceInspector.KeyEfxModes);

        var list = new List<string>(ReadMulti(fx, compKey));

        var single = fx.GetValue(singleKey)?.ToString();
        if (!string.IsNullOrWhiteSpace(single))
        {
            if (!list.Contains(single, StringComparer.OrdinalIgnoreCase))
                list.Add(single);
            fx.DeleteValue(singleKey, throwOnMissingValue: false);
        }

        if (!list.Contains(ourClsid, StringComparer.OrdinalIgnoreCase))
            list.Add(ourClsid);

        fx.SetValue(compKey, list.ToArray(), RegistryValueKind.MultiString);
        if (fx.GetValue(modesKey) is string[] existingModes)
        {
            var modeList = existingModes.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
            if (!modeList.Contains(AudioDeviceInspector.DefaultProcessingMode, StringComparer.OrdinalIgnoreCase))
            {
                modeList.Add(AudioDeviceInspector.DefaultProcessingMode);
                fx.SetValue(modesKey, modeList.ToArray(), RegistryValueKind.MultiString);
            }
        }
        else
        {
            fx.SetValue(modesKey, new[] { AudioDeviceInspector.DefaultProcessingMode }, RegistryValueKind.MultiString);
        }
    }

    private static void InstallDirect(RegistryKey fx, string guid, string childValName, string singleKey, string compKey, string modesKey, string ourClsid)
    {
        // Windows 11 Audio Endpoint Builder must NOT mix legacy PKEY_FX_* (,5/,6/,7)
        // with PKEY_CompositeFX_* (,13/,14/,15) on the same endpoint. Normalize ALL slots to single!
        var slots = new[]
        {
            (Single: AudioDeviceInspector.KeySfx, Comp: AudioDeviceInspector.KeyCompSfx, Modes: AudioDeviceInspector.KeySfxModes),
            (Single: AudioDeviceInspector.KeyMfx, Comp: AudioDeviceInspector.KeyCompMfx, Modes: AudioDeviceInspector.KeyMfxModes),
            (Single: AudioDeviceInspector.KeyEfx, Comp: AudioDeviceInspector.KeyCompEfx, Modes: AudioDeviceInspector.KeyEfxModes)
        };

        string? existing = null;
        foreach (var slot in slots)
        {
            bool isTarget = string.Equals(slot.Single, singleKey, StringComparison.OrdinalIgnoreCase);
            string? first = isTarget
                ? NormalizeSlotToSingle(fx, slot.Single, slot.Comp, ourClsid)
                : NormalizeSlotToSingle(fx, slot.Single, slot.Comp);

            if (isTarget)
            {
                existing = first;
            }
            else if (!string.IsNullOrWhiteSpace(first))
            {
                fx.SetValue(slot.Single, first, RegistryValueKind.String);
                if (fx.GetValue(slot.Modes) == null)
                    fx.SetValue(slot.Modes, new[] { AudioDeviceInspector.DefaultProcessingMode }, RegistryValueKind.MultiString);
            }
        }

        if (!string.IsNullOrWhiteSpace(existing) && !existing.Equals(ourClsid, StringComparison.OrdinalIgnoreCase))
        {
            using var childKey = Registry.LocalMachine.CreateSubKey($@"{ChildApoRoot}\{guid}", writable: true);
            childKey.SetValue(childValName, existing, RegistryValueKind.String);
        }

        fx.SetValue(singleKey, ourClsid, RegistryValueKind.String);
        if (fx.GetValue(modesKey) == null)
        {
            fx.SetValue(modesKey, new[] { AudioDeviceInspector.DefaultProcessingMode }, RegistryValueKind.MultiString);
        }
    }

    private static int CmdInstallDefaultDevice(string[] args)
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --install-default-device", 5);
        string mode = "auto";
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--mode", StringComparison.OrdinalIgnoreCase))
                mode = args[i + 1].Trim().ToLowerInvariant();
        }
        var endpoints = AudioDeviceInspector.EnumerateRenderEndpoints();
        var target = endpoints.FirstOrDefault(d => d.IsDefault);
        if (target == null)
        {
            Console.WriteLine("No default render audio endpoint found; skipped APO hook.");
            return 0;
        }
        return CmdInstallDevice(["--install-device", target.Guid, "--mode", mode]);
    }

    private static int CmdUninstallDevice(string guid)
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --uninstall-device", 5);
        UninstallEndpointInternal(guid.Trim(), restartAudio: true);
        Console.WriteLine($"Uninstalled JamesDSP from endpoint {guid.Trim()}.");
        return 0;
    }

    private static int CmdUninstallAllDevices()
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --uninstall-all-devices", 5);
        var installed = AudioDeviceInspector.EnumerateRenderEndpoints()
            .Where(d => d.IsJamesDspInstalled)
            .ToList();

        int count = 0;
        foreach (var d in installed)
        {
            UninstallEndpointInternal(d.Guid, restartAudio: false);
            count++;
        }

        if (count > 0)
        {
            RestartAudioService();
        }
        Console.WriteLine($"Uninstalled JamesDSP from {count} endpoint(s).");
        return 0;
    }

    private static void UninstallEndpointInternal(string guid, bool restartAudio)
    {
        string devKeyPath = $@"{RenderRoot}\{guid}";
        string fxKeyPath = $@"{devKeyPath}\FxProperties";
        TakeOwnershipAndGrantAdmins($@"MACHINE\{devKeyPath}");
        if (Registry.LocalMachine.OpenSubKey(fxKeyPath) != null)
            TakeOwnershipAndGrantAdmins($@"MACHINE\{fxKeyPath}");

        string backupPath = Path.Combine(JamesDspPaths.BackupsDirectory, $"{guid.Trim('{', '}')}.json");
        using var devKey = Registry.LocalMachine.OpenSubKey(devKeyPath, writable: true);
        if (devKey != null)
        {
            if (File.Exists(backupPath))
            {
                RestoreBackupValues(devKey, backupPath, deleteBackup: true);
            }
            else
            {
                // Fallback: remove only our CLSIDs cleanly
                using var fx = devKey.OpenSubKey("FxProperties", writable: true);
                if (fx != null)
                {
                    RemoveClsidFromMulti(fx, AudioDeviceInspector.KeyCompEfx, AudioDeviceInspector.ClsidEfx);
                    RemoveClsidFromMulti(fx, AudioDeviceInspector.KeyCompMfx, AudioDeviceInspector.ClsidMfx);
                    RemoveClsidFromMulti(fx, AudioDeviceInspector.KeyCompSfx, AudioDeviceInspector.ClsidSfx);
                    if (string.Equals(fx.GetValue(AudioDeviceInspector.KeyEfx)?.ToString(), AudioDeviceInspector.ClsidEfx, StringComparison.OrdinalIgnoreCase))
                        fx.DeleteValue(AudioDeviceInspector.KeyEfx, false);
                    if (string.Equals(fx.GetValue(AudioDeviceInspector.KeyMfx)?.ToString(), AudioDeviceInspector.ClsidMfx, StringComparison.OrdinalIgnoreCase))
                        fx.DeleteValue(AudioDeviceInspector.KeyMfx, false);
                    if (string.Equals(fx.GetValue(AudioDeviceInspector.KeySfx)?.ToString(), AudioDeviceInspector.ClsidSfx, StringComparison.OrdinalIgnoreCase))
                        fx.DeleteValue(AudioDeviceInspector.KeySfx, false);
                }
            }
        }

        Registry.LocalMachine.DeleteSubKeyTree($@"{ChildApoRoot}\{guid}", throwOnMissingSubKey: false);
        if (restartAudio)
        {
            RestartAudioService();
        }
    }

    private static void RestoreBackupValues(RegistryKey devKey, string backupPath, bool deleteBackup)
    {
        var backup = JsonSerializer.Deserialize<EndpointBackup>(File.ReadAllText(backupPath, Encoding.UTF8));
        if (backup != null)
        {
            if (!backup.FxPropertiesExisted)
            {
                devKey.DeleteSubKeyTree("FxProperties", throwOnMissingSubKey: false);
            }
            else
            {
                using var fx = devKey.CreateSubKey("FxProperties", writable: true);
                foreach (var kv in backup.Values)
                {
                    if (!kv.Value.Existed)
                    {
                        fx.DeleteValue(kv.Key, throwOnMissingValue: false);
                    }
                    else if (kv.Value.Kind == nameof(RegistryValueKind.String) && kv.Value.StringVal != null)
                    {
                        fx.SetValue(kv.Key, kv.Value.StringVal, RegistryValueKind.String);
                    }
                    else if (kv.Value.Kind == nameof(RegistryValueKind.MultiString) && kv.Value.MultiVal != null)
                    {
                        fx.SetValue(kv.Key, kv.Value.MultiVal, RegistryValueKind.MultiString);
                    }
                    else if (kv.Value.Kind == nameof(RegistryValueKind.DWord) && kv.Value.DwordVal.HasValue)
                    {
                        fx.SetValue(kv.Key, kv.Value.DwordVal.Value, RegistryValueKind.DWord);
                    }
                }
            }
        }
        if (deleteBackup)
            File.Delete(backupPath);
    }

    private static void RemoveClsidFromMulti(RegistryKey fx, string key, string clsid)
    {
        if (fx.GetValue(key) is string[] arr)
        {
            var remaining = arr.Where(x => !x.Equals(clsid, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (remaining.Length == 0) fx.DeleteValue(key, false);
            else fx.SetValue(key, remaining, RegistryValueKind.MultiString);
        }
    }

    private static int CmdRestartAudio()
    {
        if (!IsAdministrator()) return Fail("Administrator privileges required for --restart-audio", 5);
        RestartAudioService();
        Console.WriteLine("Windows Audio service restarted.");
        return 0;
    }

    private static void RestartAudioService()
    {
        RunProcess("net.exe", "stop AudioEndpointBuilder /y");
        RunProcess("net.exe", "start AudioEndpointBuilder");
        RunProcess("net.exe", "start Audiosrv");
    }

    private static int RunProcess(string file, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var p = Process.Start(psi);
        if (p == null) return -1;
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        if (!p.WaitForExit(20000))
        {
            Console.Error.WriteLine($"[WARN] Process timed out (>20s): {file} {args}");
            return -1;
        }
        p.WaitForExit();
        return p.ExitCode;
    }

    private static void GrantReadExecuteToLocalService(string filePath)
    {
        var fi = new FileInfo(filePath);
        var sec = fi.GetAccessControl();
        var localSvc = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        sec.AddAccessRule(new FileSystemAccessRule(localSvc, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        fi.SetAccessControl(sec);
    }

    private static void GrantReadExecuteOnDirectoryToLocalService(string dirPath)
    {
        var di = new DirectoryInfo(dirPath);
        var sec = di.GetAccessControl();
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var localSvc = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        sec.AddAccessRule(new FileSystemAccessRule(localSvc, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(sec);
    }

    private static void GrantModifyOnDirectory(string dirPath)
    {
        var di = new DirectoryInfo(dirPath);
        var sec = di.GetAccessControl();
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var localSvc = new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null);
        sec.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify, inherit, PropagationFlags.None, AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(localSvc, FileSystemRights.Modify, inherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(sec);
    }

    private static void CopyDirectoryRecursive(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.EnumerateFiles(srcDir))
        {
            File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var sub in Directory.EnumerateDirectories(srcDir))
        {
            CopyDirectoryRecursive(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
        }
    }

    // ---- Win32 privilege + registry ownership takeover (for TrustedInstaller-locked MMDevices keys) ----
    private const uint SE_REGISTRY_KEY = 4;
    private const uint OWNER_SECURITY_INFORMATION = 0x00000001;
    private const uint DACL_SECURITY_INFORMATION = 0x00000004;
    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID_AND_ATTRIBUTES { public LUID Luid; public uint Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public LUID_AND_ATTRIBUTES Privileges; }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAll, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr prevState, IntPtr returnLength);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint SetNamedSecurityInfoW(
        string pObjectName,
        uint objectType,
        uint securityInfo,
        byte[]? psidOwner,
        byte[]? psidGroup,
        IntPtr pDacl,
        IntPtr pSacl);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    private static void EnablePrivilege(string name)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token))
            return;
        try
        {
            if (LookupPrivilegeValue(null, name, out var luid))
            {
                var tp = new TOKEN_PRIVILEGES
                {
                    PrivilegeCount = 1,
                    Privileges = new LUID_AND_ATTRIBUTES { Luid = luid, Attributes = SE_PRIVILEGE_ENABLED }
                };
                AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
            }
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static void TakeOwnershipAndGrantAdmins(string win32RegObjectName)
    {
        EnablePrivilege("SeTakeOwnershipPrivilege");
        EnablePrivilege("SeRestorePrivilege");

        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        byte[] sidBytes = new byte[admins.BinaryLength];
        admins.GetBinaryForm(sidBytes, 0);

        SetNamedSecurityInfoW(win32RegObjectName, SE_REGISTRY_KEY, OWNER_SECURITY_INFORMATION, sidBytes, null, IntPtr.Zero, IntPtr.Zero);

        string subKey = win32RegObjectName.StartsWith(@"MACHINE\", StringComparison.OrdinalIgnoreCase)
            ? win32RegObjectName[8..]
            : win32RegObjectName;

        using var key = Registry.LocalMachine.OpenSubKey(
            subKey,
            RegistryKeyPermissionCheck.ReadWriteSubTree,
            RegistryRights.ReadPermissions | RegistryRights.ChangePermissions);
        if (key == null) return;
        var rs = key.GetAccessControl();
        rs.AddAccessRule(new RegistryAccessRule(
            admins,
            RegistryRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        key.SetAccessControl(rs);
    }
}
