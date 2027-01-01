using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using JamesDSP.Core;

namespace JamesDSP.Core.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static void Check(bool cond, string message)
    {
        if (cond)
        {
            _passed++;
            Console.WriteLine($"[PASS] {message}");
        }
        else
        {
            _failed++;
            Console.Error.WriteLine($"[FAIL] {message}");
        }
    }

    private static int Main()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string tempDir = Path.Combine(Path.GetTempPath(), $"jdsp_cs_test_{Environment.ProcessId}");
        Directory.CreateDirectory(tempDir);
        Environment.SetEnvironmentVariable("JAMESDSP_DATA_DIR", tempDir);

        try
        {
            // 1. DspConfigModel 51-key round-trip
            var cfg = new DspConfigModel
            {
                MasterEnable = true,
                MasterPostGain = -3.5f,
                MasterLimThreshold = -1.2f,
                MasterLimRelease = 120f,
                BassEnable = true,
                BassMaxGain = 8.5f,
                TubeEnable = true,
                TubePregain = 350f,
                ToneEnable = true,
                ToneFilterType = 1,
                ToneInterpolation = 1,
                GraphicEqEnable = true,
                GraphicEqParam = "GraphicEQ: 25 2; 1000 -1.5; 16000 3",
                CompanderEnable = true,
                CompanderGranularity = 4,
                CompanderTimeConstant = 0.45f,
                CompanderTimeFreqTransforms = 1,
                ConvolverEnable = true,
                ConvolverFile = @"C:\测试目录\impulse.wav",
                ConvolverOptimizationMode = 2,
                ConvolverWaveformEdit = "-70;-90;5;5;10;10",
                DdcEnable = true,
                DdcFile = @"C:\测试目录\hd600.vdc",
                StereoWideEnable = true,
                StereoWideLevel = 75f,
                CrossfeedEnable = true,
                CrossfeedMode = 99,
                CrossfeedBs2bFcut = 650,
                CrossfeedBs2bFeed = 70,
                ReverbEnable = true,
                ReverbDecay = 3.4f,
                ReverbDelay = 15f,
                LiveprogEnable = true,
                LiveprogFile = @"C:\测试目录\test.eel"
            };
            string confText = cfg.ToConfString();
            int keyLines = confText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
            Check(keyLines == 51, $"DspConfigModel emits 51 keys (actual={keyLines})");

            var rt = DspConfigModel.FromConfString(confText);
            Check(Math.Abs(rt.MasterPostGain - (-3.5f)) < 1e-3f &&
                  rt.ConvolverFile == @"C:\测试目录\impulse.wav" &&
                  rt.CrossfeedMode == 99 &&
                  Math.Abs(rt.ReverbDecay - 3.4f) < 1e-3f &&
                  rt.BassEnable && rt.TubeEnable && rt.LiveprogEnable,
                  "DspConfigModel round-trip preserves UTF-8 paths and all values");

            // 2. AutoEqParser tests
            bool okG = AutoEqParser.TryConvertToGraphicEq("GraphicEQ: 20 -2.0; 100 0; 1000 3.5; 10000 -1.0", out var gOut, out _);
            Check(okG && AutoEqParser.ParseGraphicEqPoints(gOut).Count == 4, "AutoEqParser handles GraphicEQ format");

            string peq = """
                Preamp: -4.2 dB
                Filter 1: ON LSC Fc 105 Hz Gain 4.0 dB Q 0.70
                Filter 2: ON PK Fc 1000 Hz Gain -3.0 dB Q 1.41
                Filter 3: ON HSC Fc 10000 Hz Gain 2.5 dB Q 0.70
                """;
            bool okP = AutoEqParser.TryConvertToGraphicEq(peq, out var pOut, out var pSummary);
            var pPts = AutoEqParser.ParseGraphicEqPoints(pOut);
            Check(okP && pPts.Count == 64, $"AutoEqParser converts Parametric EQ ({pSummary})");

            // 3. DdcDatabase on real bundled assets/DDCData.json
            string ddcJson = Path.Combine(root, "assets", "DDCData.json");
            var db = DdcDatabase.LoadFromFile(ddcJson);
            Check(db.Entries.Count > 5, $"DdcDatabase parsed real DDCData.json ({db.Entries.Count} entries)");
            if (db.Entries.Count > 0)
            {
                string exported = db.ExportEntryToVdc(db.Entries[0], Path.Combine(tempDir, "vdc"));
                string vdcText = File.ReadAllText(exported);
                Check(vdcText.Contains("SR_44100:") && vdcText.Contains("SR_48000:"), "DdcDatabase exports valid .vdc");
            }

            // 4. NativeUiBridge ABI check & P/Invoke
            int csSize = Marshal.SizeOf<JamesDspIpcState>();
            int cppSize = NativeUiBridge.GetIpcStructSize();
            Check(csSize == cppSize, $"C#/C++ JamesDspIpcState ABI matches ({csSize} == {cppSize})");

            var eqResp = NativeUiBridge.ComputeEqResponse(
                DspConfigModel.DefaultEqFreqs,
                [0, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0],
                0, 0, [100, 1000, 10000]);
            Check(eqResp[1] > 5.5f, $"NativeUiBridge ComputeEqResponse FIR +6dB @ 1kHz = {eqResp[1]:0.00}");

            var iirResp = NativeUiBridge.ComputeEqResponse(
                DspConfigModel.DefaultEqFreqs,
                [0, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0],
                1, 0, [100, 1000, 10000]);
            Check(float.IsFinite(iirResp[1]), $"NativeUiBridge ComputeEqResponse IIR = {iirResp[1]:0.00}");

            var compResp = NativeUiBridge.ComputeCompanderResponse(
                DspConfigModel.DefaultCompFreqs, [2, 2, 0, 0, 0, -2, -2], [100, 1000, 10000]);
            Check(float.IsFinite(compResp[0]), $"NativeUiBridge ComputeCompanderResponse = {compResp[0]:0.00}");

            var eelRes = NativeUiBridge.ValidateLiveprog("@init\ntestGain = 0.6;\n@sample\nspl0 *= testGain;\nspl1 *= testGain;");
            Check(eelRes.StatusCode > 0 && eelRes.Variables.Any(v => v.Name == "testGain"),
                $"NativeUiBridge ValidateLiveprog found {eelRes.Variables.Count} vars");

            // 5. IpcBridge round-trip
            using (var ipc = new IpcBridge())
            {
                ipc.PublishConfig(new DspConfigModel { MasterPostGain = -2.0f });
                var tele = ipc.ReadTelemetry();
                Check(File.Exists(JamesDspPaths.AudioConfPath) && File.Exists(JamesDspPaths.IpcFilePath),
                    "IpcBridge creates audio.conf and ipc_state.bin");
            }

            // 6. Parametric EQ APO import/export & merge with GEQ
            var peqList = new ParametricEqBandList();
            var imp = peqList.FromApoString(peq);
            Check(peqList.Count == 3 && Math.Abs(imp.PreampDb - (-4.2)) < 1e-3 && peqList.ToApoString(imp.PreampDb).Contains("LSC"),
                "ParametricEqBandList imports & exports EqualizerAPO format");

            var mergedPeqOnly = ParametricEqMath.MergeGraphicAndParametricEq(false, "", true, peqList.Serialize(), -4.2f);
            var mergedBoth = ParametricEqMath.MergeGraphicAndParametricEq(true, "GraphicEQ: 20 2; 1000 3; 20000 1", true, peqList.Serialize(), -4.2f);
            Check(mergedPeqOnly.EffectiveEnable && mergedBoth.EffectiveEnable &&
                  AutoEqParser.ParseGraphicEqPoints(mergedPeqOnly.EffectiveGraphicEqParam).Count == 512 &&
                  AutoEqParser.ParseGraphicEqPoints(mergedBoth.EffectiveGraphicEqParam).Count == 512,
                "ParametricEqMath merges PEQ-only and PEQ+GEQ into 512-point GraphicEQ");

            // 7. Extended DspConfigModel round-trip (PEQ + raw GEQ + per-SR convolver IR map)
            var extCfg = new DspConfigModel
            {
                PeqEnable = true,
                PeqPreamp = -3.5f,
                PeqBands = peqList.Serialize(),
                GraphicEqEnable = true,
                GraphicEqParam = "GraphicEQ: 25 1.5; 1000 -2.0; 16000 3.0",
                ConvolverSampleRateFiles = new Dictionary<int, string>
                {
                    [44100] = @"C:\ir\44k.wav",
                    [48000] = @"C:\ir\48k.wav"
                }
            };
            var extRt = DspConfigModel.FromConfString(extCfg.ToConfString(includeExtended: true));
            Check(extRt.PeqEnable && Math.Abs(extRt.PeqPreamp - (-3.5f)) < 1e-3f &&
                  extRt.GraphicEqEnable && extRt.GraphicEqParam.Contains("1000 -2") &&
                  extRt.ConvolverSampleRateFiles.TryGetValue(48000, out var sr48) && sr48 == @"C:\ir\48k.wav",
                "DspConfigModel extended round-trip preserves PEQ, raw GEQ, and per-SR IR files");

            // 8. EelScriptParser on real viper_dynamicbass_preset.eel
            string viperEel = Path.Combine(root, "assets", "liveprog", "viper_dynamicbass_preset.eel");
            var eelDoc = EelScriptParser.Parse(File.ReadAllText(viperEel), viperEel);
            var listProp = eelDoc.Properties.OfType<EelListProperty>().FirstOrDefault();
            var rangeProp = eelDoc.Properties.OfType<EelNumberRangeProperty>().FirstOrDefault(p => p.Key == "dBassGain");
            Check(eelDoc.Description.Contains("Dynamic Bass") && listProp != null && listProp.Options.Count == 19 && rangeProp != null,
                $"EelScriptParser parsed {eelDoc.Properties.Count} properties from viper_dynamicbass_preset.eel");
            if (rangeProp != null)
            {
                rangeProp.Value = 42;
                string updatedSrc = EelScriptParser.UpdatePropertyInSource(eelDoc.Contents, rangeProp);
                Check(updatedSrc.Contains("dBassGain = 42;"), "EelScriptParser updates script source value cleanly");
            }

            string hpEel = Path.Combine(root, "assets", "liveprog", "highpass200Hz.eel");
            var hpDoc = EelScriptParser.Parse(File.ReadAllText(hpEel), hpEel);
            var hpFreq = hpDoc.Properties.OfType<EelNumberRangeProperty>().FirstOrDefault(p => p.Key == "freq");
            var hpQ = hpDoc.Properties.OfType<EelNumberRangeProperty>().FirstOrDefault(p => p.Key == "qFactor");
            Check(hpDoc.Tags.Contains("filter") && hpFreq != null && Math.Abs(hpFreq.Value - 80.0) < 1e-3 &&
                  hpQ != null && Math.Abs(hpQ.Value - 0.707) < 1e-3,
                $"EelScriptParser parsed freq={hpFreq?.Value} and qFactor={hpQ?.Value} from highpass200Hz.eel");

            // 9. Official Android 18 EQ presets & 19 Reverb presets sanity
            Check(DspConfigModel.OfficialEqPresets.Length == 18 && DspConfigModel.OfficialEqPresets.All(p => p.Gains15.Length == 15) &&
                  DspConfigModel.OfficialReverbPresets.Length == 19 && DspConfigModel.OfficialReverbPresets.All(r => r.Osf is >= 1 and <= 2),
                "All 18 official EQ presets and 19 official reverb presets verified");

            // 10. BackupManager ZIP create + restore round-trip
            string zipPath = Path.Combine(tempDir, "backup_test.zip");
            int packed = BackupManager.CreateBackupZip(zipPath);
            int restored = BackupManager.RestoreBackupZip(zipPath);
            Check(packed > 0 && restored == packed && File.Exists(zipPath),
                $"BackupManager packed & restored {restored} files via ZIP");

            // 11. UpdateManager tests
            var defaultUpdSettings = new UpdateSettings();
            Check(defaultUpdSettings.UpdateFeedUrl == UpdateManager.DefaultUpdateFeedUrl &&
                  UpdateManager.ResolveFeedTarget(defaultUpdSettings.UpdateFeedUrl) ==
                  "https://api.github.com/repos/Ling-san/JamesDSP-Windows/releases/latest",
                "UpdateSettings defaults to official GitHub release feed Ling-san/JamesDSP-Windows");

            Check(UpdateManager.CompareVersions("1.0.0", "1.1.0") < 0 &&
                  UpdateManager.CompareVersions("v1.0.0", "1.0.0.0") == 0 &&
                  UpdateManager.CompareVersions("1.2.0", "1.10.0") < 0 &&
                  UpdateManager.CompareVersions("1.1.0-beta.1", "1.1.0") < 0,
                "UpdateManager.CompareVersions handles SemVer, v-prefix, 4-part, and prerelease");

            Check(UpdateManager.ResolveFeedTarget("user/jamesdsp-win") ==
                  "https://api.github.com/repos/user/jamesdsp-win/releases/latest" &&
                  UpdateManager.ResolveFeedTarget("https://github.com/user/jamesdsp-win/releases") ==
                  "https://api.github.com/repos/user/jamesdsp-win/releases/latest",
                "UpdateManager.ResolveFeedTarget normalizes GitHub slug and URL");

            string sampleSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            string ghJson = $$"""
                {
                  "tag_name": "v1.2.0",
                  "name": "JamesDSP 1.2.0",
                  "body": "Bug fixes and improvements\nSHA256: {{sampleSha}}",
                  "published_at": "2026-12-26T08:00:00Z",
                  "html_url": "https://github.com/user/jamesdsp-win/releases/tag/v1.2.0",
                  "assets": [
                    { "name": "notes.txt", "browser_download_url": "https://example.com/notes.txt", "size": 100 },
                    { "name": "JamesDSP_Portable.exe", "browser_download_url": "https://example.com/portable.exe", "size": 5000 },
                    { "name": "JamesDSP_Windows_Setup_1.2.0_x64.exe", "browser_download_url": "https://example.com/setup.exe", "size": 58000000 }
                  ]
                }
                """;
            var ghRelease = UpdateManager.ParseReleaseJson(ghJson, "https://api.github.com/repos/user/jamesdsp-win/releases/latest");
            Check(ghRelease.Version == "1.2.0" &&
                  ghRelease.DownloadUrl == "https://example.com/setup.exe" &&
                  ghRelease.FileSizeBytes == 58000000 &&
                  ghRelease.ExpectedSha256 == sampleSha,
                "UpdateManager.ParseReleaseJson selects x64 setup asset and extracts SHA256");

            string updateDir = Path.Combine(tempDir, "upd_feed");
            Directory.CreateDirectory(updateDir);
            string dummyExePath = Path.Combine(updateDir, "JamesDSP_Windows_Setup_1.1.0_x64.exe");
            byte[] dummyPe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0xDE, 0xAD, 0xBE, 0xEF];
            File.WriteAllBytes(dummyExePath, dummyPe);
            string dummySha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dummyPe)).ToLowerInvariant();

            string manifestPath = Path.Combine(updateDir, "latest.json");
            File.WriteAllText(manifestPath, $$"""
                {
                  "version": "1.1.0",
                  "tag_name": "v1.1.0",
                  "name": "JamesDSP for Windows 1.1.0",
                  "notes": "Added auto-update test release",
                  "html_url": "https://example.com/releases/v1.1.0",
                  "download_url": "JamesDSP_Windows_Setup_1.1.0_x64.exe",
                  "sha256": "{{dummySha}}",
                  "size_bytes": {{dummyPe.Length}}
                }
                """);

            var updSettings = new UpdateSettings { AutoCheckOnStartup = true, UpdateFeedUrl = manifestPath };
            var chkAvail = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: false, updSettings).GetAwaiter().GetResult();
            Check(chkAvail.Status == UpdateCheckStatus.UpdateAvailable &&
                  chkAvail.LatestRelease != null &&
                  chkAvail.MessageCode == "update_available" &&
                  Path.GetFullPath(chkAvail.LatestRelease.DownloadUrl) == Path.GetFullPath(dummyExePath),
                "UpdateManager detects UpdateAvailable and resolves relative local download_url");

            var notCfgSettings = new UpdateSettings { AutoCheckOnStartup = true, UpdateFeedUrl = "" };
            var chkNotCfg = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: true, notCfgSettings).GetAwaiter().GetResult();
            var missingFeedSettings = new UpdateSettings { AutoCheckOnStartup = true, UpdateFeedUrl = Path.Combine(updateDir, "missing_manifest.json") };
            var chkErr = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: true, missingFeedSettings).GetAwaiter().GetResult();
            Check(chkNotCfg.Status == UpdateCheckStatus.NotConfigured && chkNotCfg.MessageCode == "not_configured" &&
                  chkErr.Status == UpdateCheckStatus.Error && chkErr.MessageCode == "manifest_not_found",
                "UpdateManager populates MessageCode on NotConfigured and Error results");

            var skipSettings = new UpdateSettings { AutoCheckOnStartup = true, UpdateFeedUrl = manifestPath, SkippedVersion = "1.1.0" };
            var chkSkipped = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: false, skipSettings).GetAwaiter().GetResult();
            var chkManualOverride = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: true, skipSettings).GetAwaiter().GetResult();
            Check(chkSkipped.Status == UpdateCheckStatus.Skipped &&
                  chkSkipped.MessageCode == "skipped" &&
                  chkManualOverride.Status == UpdateCheckStatus.UpdateAvailable &&
                  chkManualOverride.MessageCode == "update_available",
                "UpdateManager respects SkippedVersion on startup and allows manual override");

            var snoozeSettings = new UpdateSettings { AutoCheckOnStartup = true, UpdateFeedUrl = manifestPath, SnoozeUntilUtc = DateTime.UtcNow.AddHours(12) };
            var chkSnoozed = UpdateManager.CheckForUpdatesAsync("1.0.0", manualCheck: false, snoozeSettings).GetAwaiter().GetResult();
            var chkUpToDate = UpdateManager.CheckForUpdatesAsync("1.1.0", manualCheck: false, updSettings).GetAwaiter().GetResult();
            Check(chkSnoozed.Status == UpdateCheckStatus.Snoozed && chkSnoozed.MessageCode == "snoozed" &&
                  chkUpToDate.Status == UpdateCheckStatus.UpToDate && chkUpToDate.MessageCode == "up_to_date",
                "UpdateManager respects SnoozeUntilUtc and reports UpToDate");

            string downloadedPath = UpdateManager.DownloadInstallerAsync(chkAvail.LatestRelease!).GetAwaiter().GetResult();
            Check(File.Exists(downloadedPath) && Path.GetFullPath(downloadedPath).StartsWith(Path.GetFullPath(JamesDspPaths.UpdatesCacheDirectory)),
                "UpdateManager.DownloadInstallerAsync verifies PE header + SHA256 and caches installer");

            bool badShaThrew = false;
            string badShaCode = "";
            try
            {
                var badRelease = chkAvail.LatestRelease! with { ExpectedSha256 = sampleSha };
                UpdateManager.DownloadInstallerAsync(badRelease).GetAwaiter().GetResult();
            }
            catch (InvalidDataException ex)
            {
                badShaThrew = true;
                (badShaCode, _) = UpdateManager.GetErrorInfo(ex);
            }
            Check(badShaThrew && badShaCode == "installer_sha_mismatch" && !File.Exists(downloadedPath + ".part"),
                "UpdateManager.DownloadInstallerAsync rejects mismatched SHA256 and removes .part file");

            // 12. AudioDeviceInspector & ApoInstallPlanner tests
            Check(AudioDeviceInspector.DefaultFxAssociation == "{00000000-0000-0000-0000-000000000000}",
                "AudioDeviceInspector.DefaultFxAssociation equals KSNODETYPE_ANY zero GUID");

            var expectedNoEfx = new[]
            {
                "composite-mfx", "direct-mfx", "composite-sfx", "direct-sfx", "composite-efx", "direct-efx"
            };
            var expectedWithEfx = new[]
            {
                "composite-efx", "direct-efx", "composite-mfx", "direct-mfx", "composite-sfx", "direct-sfx"
            };
            var modesNoEfx = ApoInstallPlanner.GetCandidateModes(false);
            var modesWithEfx = ApoInstallPlanner.GetCandidateModes(true);
            Check(modesNoEfx.SequenceEqual(expectedNoEfx),
                $"ApoInstallPlanner.GetCandidateModes(false) order = [{string.Join(", ", modesNoEfx)}]");
            Check(modesWithEfx.SequenceEqual(expectedWithEfx),
                $"ApoInstallPlanner.GetCandidateModes(true) order = [{string.Join(", ", modesWithEfx)}]");
            Check(modesNoEfx.Distinct(StringComparer.Ordinal).Count() == 6 &&
                  modesWithEfx.Distinct(StringComparer.Ordinal).Count() == 6,
                "ApoInstallPlanner returns all 6 distinct concrete modes in both orders");

            // 13. UiPreferencesManager tests
            Check(UiPreferencesManager.NormalizeLanguageSetting("zh") == "zh-CN" &&
                  UiPreferencesManager.NormalizeLanguageSetting("zh-Hans") == "zh-CN" &&
                  UiPreferencesManager.NormalizeLanguageSetting("zh-CN") == "zh-CN" &&
                  UiPreferencesManager.NormalizeLanguageSetting("ZH_TW") == "zh-CN" &&
                  UiPreferencesManager.NormalizeLanguageSetting("en") == "en-US" &&
                  UiPreferencesManager.NormalizeLanguageSetting("en-US") == "en-US" &&
                  UiPreferencesManager.NormalizeLanguageSetting("en-GB") == "en-US" &&
                  UiPreferencesManager.NormalizeLanguageSetting("auto") == "auto" &&
                  UiPreferencesManager.NormalizeLanguageSetting("") == "auto" &&
                  UiPreferencesManager.NormalizeLanguageSetting(null) == "auto" &&
                  UiPreferencesManager.NormalizeLanguageSetting("fr-FR") == "auto",
                "UiPreferencesManager.NormalizeLanguageSetting maps variants and falls back to auto");

            Check(UiPreferencesManager.ResolveEffectiveLanguage("zh-CN", new CultureInfo("en-US")) == "zh-CN" &&
                  UiPreferencesManager.ResolveEffectiveLanguage("en-US", new CultureInfo("zh-CN")) == "en-US" &&
                  UiPreferencesManager.ResolveEffectiveLanguage("auto", new CultureInfo("zh-CN")) == "zh-CN" &&
                  UiPreferencesManager.ResolveEffectiveLanguage("auto", new CultureInfo("en-US")) == "en-US" &&
                  UiPreferencesManager.ResolveEffectiveLanguage("unknown", new CultureInfo("en-GB")) == "en-US" &&
                  UiPreferencesManager.ResolveEffectiveLanguage("unknown", new CultureInfo("zh-Hans")) == "zh-CN",
                "UiPreferencesManager.ResolveEffectiveLanguage handles explicit overrides and auto culture");

            var savedPrefs = new UiPreferences { Language = "en-US", ActivePresetName = "  Night Listening  " };
            UiPreferencesManager.Save(savedPrefs);
            var loadedPrefs = UiPreferencesManager.Load();
            Check(File.Exists(JamesDspPaths.UiSettingsPath) &&
                  loadedPrefs.Language == "en-US" &&
                  loadedPrefs.ActivePresetName == "Night Listening" &&
                  !File.Exists(JamesDspPaths.UiSettingsPath + ".tmp"),
                "UiPreferencesManager Save/Load round-trips Language and ActivePresetName atomically without leaving .tmp");

            File.WriteAllText(JamesDspPaths.UiSettingsPath, "{ invalid json !!!");
            var corruptPrefs = UiPreferencesManager.Load();
            Check(corruptPrefs.Language == "auto",
                "UiPreferencesManager.Load returns default on corrupt JSON without throwing");

            // 14. Full Localization Dictionary & Usage Integrity Audit
            string zhPath = Path.Combine(root, "src", "JamesDSP.App", "Localization", "Strings.zh-CN.xaml");
            string enPath = Path.Combine(root, "src", "JamesDSP.App", "Localization", "Strings.en-US.xaml");
            XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
            XNamespace sysNs = "clr-namespace:System;assembly=mscorlib";

            static Dictionary<string, string> LoadStringDict(string path, XNamespace x, XNamespace sys)
            {
                var doc = XDocument.Load(path);
                var dict = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var el in doc.Root?.Elements(sys + "String") ?? [])
                {
                    string key = el.Attribute(x + "Key")?.Value ?? "";
                    if (!string.IsNullOrEmpty(key))
                        dict[key] = el.Value;
                }
                return dict;
            }

            var zhDict = LoadStringDict(zhPath, xNs, sysNs);
            var enDict = LoadStringDict(enPath, xNs, sysNs);
            Check(zhDict.Count > 150 && enDict.Count > 150,
                $"Localization dictionaries loaded >150 keys (zh={zhDict.Count}, en={enDict.Count})");

            var zhKeys = zhDict.Keys.ToHashSet(StringComparer.Ordinal);
            var enKeys = enDict.Keys.ToHashSet(StringComparer.Ordinal);
            var onlyZh = zhKeys.Except(enKeys).OrderBy(k => k).ToList();
            var onlyEn = enKeys.Except(zhKeys).OrderBy(k => k).ToList();
            Check(zhKeys.SetEquals(enKeys),
                $"Localization key parity exact (onlyZh=[{string.Join(",", onlyZh)}], onlyEn=[{string.Join(",", onlyEn)}])");

            var emptyKeys = zhDict.Concat(enDict)
                .Where(kv => string.IsNullOrWhiteSpace(kv.Value))
                .Select(kv => kv.Key)
                .Distinct()
                .ToList();
            Check(emptyKeys.Count == 0,
                $"Localization has zero empty/whitespace values (empty=[{string.Join(",", emptyKeys)}])");

            var placeholderRx = new Regex(@"\{\d+\}", RegexOptions.Compiled);
            var placeholderMismatches = new List<string>();
            foreach (var key in zhKeys.Intersect(enKeys))
            {
                var pZh = placeholderRx.Matches(zhDict[key]).Select(m => m.Value).OrderBy(v => v).ToList();
                var pEn = placeholderRx.Matches(enDict[key]).Select(m => m.Value).OrderBy(v => v).ToList();
                if (!pZh.SequenceEqual(pEn))
                    placeholderMismatches.Add($"{key}({string.Join(",", pZh)}!={string.Join(",", pEn)})");
            }
            Check(placeholderMismatches.Count == 0,
                $"Localization placeholder parity exact (mismatches=[{string.Join("; ", placeholderMismatches)}])");

            string mainXaml = File.ReadAllText(Path.Combine(root, "src", "JamesDSP.App", "MainWindow.xaml"));
            var xamlDynKeys = Regex.Matches(mainXaml, @"\{DynamicResource\s+(S_[A-Za-z0-9_]+)\}")
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var missingXamlKeys = xamlDynKeys.Where(k => !zhKeys.Contains(k) || !enKeys.Contains(k)).ToList();
            Check(xamlDynKeys.Count > 100 && missingXamlKeys.Count == 0,
                $"MainWindow.xaml DynamicResource keys valid ({xamlDynKeys.Count} refs, missing=[{string.Join(",", missingXamlKeys)}])");

            string mainCs = File.ReadAllText(Path.Combine(root, "src", "JamesDSP.App", "MainWindow.xaml.cs"));
            string appCs = File.ReadAllText(Path.Combine(root, "src", "JamesDSP.App", "App.xaml.cs"));
            var csLocKeys = Regex.Matches(mainCs + "\n" + appCs, @"Loc\.[TF]\(\s*""(S_[A-Za-z0-9_]+)""")
                .Select(m => m.Groups[1].Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var missingCsKeys = csLocKeys.Where(k => !zhKeys.Contains(k) || !enKeys.Contains(k)).ToList();
            Check(csLocKeys.Count > 50 && missingCsKeys.Count == 0,
                $"C# Loc.T/Loc.F literal keys valid ({csLocKeys.Count} refs, missing=[{string.Join(",", missingCsKeys)}])");

            var convEmpty = AutoEqParser.ConvertToGraphicEq("   ");
            var convBad = AutoEqParser.ConvertToGraphicEq("not a filter");
            var convGeq = AutoEqParser.ConvertToGraphicEq("GraphicEQ: 20 0; 1000 2");
            var convPeq = AutoEqParser.ConvertToGraphicEq(peq);
            Check(!convEmpty.Ok && convEmpty.Code == "empty" &&
                  !convBad.Ok && convBad.Code == "unrecognized" &&
                  convGeq.Ok && convGeq.Code == "graphic_eq" &&
                  convPeq.Ok && convPeq.Code == "parametric_eq",
                "AutoEqParser.ConvertToGraphicEq emits structured status codes");

            var cjkRx = new Regex(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
            string[] coreNoCjkFiles =
            [
                Path.Combine(root, "src", "JamesDSP.Core", "AutoEqParser.cs"),
                Path.Combine(root, "src", "JamesDSP.Core", "AudioDeviceInspector.cs"),
                Path.Combine(root, "src", "JamesDSP.Core", "UpdateManager.cs"),
                Path.Combine(root, "src", "JamesDSP.Core", "AssetStaging.cs"),
                Path.Combine(root, "src", "JamesDSP.Core", "FeedbackHelper.cs"),
                Path.Combine(root, "src", "JamesDSP.Core", "PresetManager.cs")
            ];
            var filesWithCjk = coreNoCjkFiles.Where(f => cjkRx.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
            Check(filesWithCjk.Count == 0,
                $"Core message sources free of hardcoded CJK (hits=[{string.Join(",", filesWithCjk)}])");

            // 15. AssetStaging unit tests
            RunAssetStagingTests(tempDir);

            // 15b. Preset Matching & FeedbackHelper unit tests (v1.1.0)
            RunPresetMatchingAndFeedbackTests(tempDir);

            // 16. Full Cross-Layer C# DspConfigModel -> ToConfString -> NativeUiBridge.ProcessWav Audio Matrix (44.1 kHz & 48 kHz)
            RunCrossLayerAudioMatrix(root, tempDir);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        Console.WriteLine($"\nSummary: {_passed}/{_passed + _failed} C# checks passed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void RunPresetMatchingAndFeedbackTests(string tempDir)
    {
        // All 19 official reverb presets match back cleanly and return -1 when modified
        var revCfg = new DspConfigModel();
        bool allReverbMatch = true;
        foreach (var rp in DspConfigModel.OfficialReverbPresets)
        {
            revCfg.ApplyReverbPreset(rp.Index);
            if (revCfg.FindMatchingReverbPresetIndex() != rp.Index)
            {
                allReverbMatch = false;
                break;
            }
        }
        revCfg.ApplyReverbPreset(1);
        revCfg.ReverbDecay += 0.25f;
        Check(allReverbMatch && revCfg.FindMatchingReverbPresetIndex() == -1,
            "DspConfigModel.FindMatchingReverbPresetIndex matches all 19 official presets and returns -1 when modified");

        // All 18 official EQ presets match back cleanly and return null when customized
        var eqCfg = new DspConfigModel();
        bool allEqMatch = true;
        foreach (var ep in DspConfigModel.OfficialEqPresets)
        {
            eqCfg.SetToneEq(DspConfigModel.DefaultEqFreqs, ep.Gains15);
            if (eqCfg.FindMatchingEqPresetName() != ep.Name)
            {
                allEqMatch = false;
                break;
            }
        }
        double[] customGains = [1.5, 0, -2.0, 0, 3.0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        eqCfg.SetToneEq(DspConfigModel.DefaultEqFreqs, customGains);
        Check(allEqMatch && eqCfg.FindMatchingEqPresetName() == null,
            "DspConfigModel.FindMatchingEqPresetName matches all 18 official EQ presets and returns null when customized");

        // PresetManager.FindMatchingPreset tests
        string presetDir = Path.Combine(tempDir, "presets_match_test");
        var pm = new PresetManager(presetDir);
        var cfgA = new DspConfigModel { BassEnable = true, BassMaxGain = 7.5f, MasterPostGain = -1.5f };
        var cfgB = new DspConfigModel { TubeEnable = true, TubePregain = 300f };
        pm.SavePreset("Alpha", cfgA);
        pm.SavePreset("Beta", cfgA);
        pm.SavePreset("Gamma", cfgB);

        var prefMatch = pm.FindMatchingPreset(cfgA, preferredName: "beta");
        var nonPrefMatch = pm.FindMatchingPreset(cfgB, preferredName: "Alpha");
        var cfgDiverged = cfgA.Clone();
        cfgDiverged.BassMaxGain = 9.0f;
        var noMatch = pm.FindMatchingPreset(cfgDiverged, preferredName: "Alpha");

        // Overwrite Beta with a different config to confirm cache invalidation on SavePreset
        pm.SavePreset("Beta", cfgDiverged);
        var updatedMatch = pm.FindMatchingPreset(cfgDiverged, preferredName: "Beta");
        var betaPath = Path.Combine(presetDir, "Beta.conf");
        pm.DeletePreset(betaPath);
        var deletedMatch = pm.FindMatchingPreset(cfgDiverged, preferredName: "Beta");

        bool emptyThrew = false;
        try { pm.SavePreset("   ", cfgA); }
        catch (ArgumentException) { emptyThrew = true; }

        Check(prefMatch?.Name == "Beta" &&
              nonPrefMatch?.Name == "Gamma" &&
              noMatch == null &&
              updatedMatch?.Name == "Beta" &&
              deletedMatch == null &&
              emptyThrew,
            "PresetManager.FindMatchingPreset resolves preferred, non-preferred, diverged=null, cache invalidation on Save/Delete, and rejects empty name");

        // FeedbackHelper.SanitizeForPublicDiagnostics (backslash, forward-slash, UNC, admin share, URL preservation)
        string dirty = "File: C:\\Users\\SecretName\\Desktop\\foo.wav\x00\x07\nLine2\tOK";
        string clean = FeedbackHelper.SanitizeForPublicDiagnostics(dirty);
        string fwdDirty = "C:/Users/SecretName/Desktop/foo.wav";
        string uncDirty = @"\\PC01\Users\SecretName\file.wav";
        string uncAdminDirty = @"\\PC01\C$\Users\SecretName\file.wav";
        string webUrl = "https://example.com/users/alice";
        Check(clean == "File: C:\\Users\\<user>\\Desktop\\foo.wav\nLine2\tOK" &&
              FeedbackHelper.SanitizeForPublicDiagnostics(fwdDirty) == "C:/Users/<user>/Desktop/foo.wav" &&
              FeedbackHelper.SanitizeForPublicDiagnostics(uncDirty) == @"\\PC01\Users\<user>\file.wav" &&
              FeedbackHelper.SanitizeForPublicDiagnostics(uncAdminDirty) == @"\\PC01\C$\Users\<user>\file.wav" &&
              FeedbackHelper.SanitizeForPublicDiagnostics(webUrl) == webUrl,
            "FeedbackHelper.SanitizeForPublicDiagnostics scrubs backslash/forward-slash/UNC/admin-share paths, control chars, and preserves web URLs");

        // FeedbackHelper.BuildDiagnosticsMarkdown
        var diag = new FeedbackDiagnostics(
            AppVersion: "1.1.0",
            OsVersion: "Microsoft Windows NT 10.0.26100.0",
            UiLanguage: "en-US",
            ApoLive: true,
            DllRegistered: true,
            SampleRate: 48000,
            Channels: 2,
            LastProcessUs: 120,
            InstalledMode: "composite-mfx",
            ActiveModulesSummary: "MultimodalEQ, Reverb",
            DefaultEndpointName: @"Headphones C:\Users\SecretName\Device");
        string md = FeedbackHelper.BuildDiagnosticsMarkdown(diag);
        Check(md.Contains("v1.1.0") &&
              md.Contains("Microsoft Windows NT 10.0.26100.0") &&
              md.Contains("Live") &&
              md.Contains("48000 Hz / 2ch / 120 us") &&
              md.Contains("MultimodalEQ, Reverb") &&
              !md.Contains("SecretName", StringComparison.OrdinalIgnoreCase),
            "FeedbackHelper.BuildDiagnosticsMarkdown includes telemetry & active modules without leaking username");

        // FeedbackHelper.BuildGitHubIssueUrl
        string bugUrl = FeedbackHelper.BuildGitHubIssueUrl(FeedbackKind.BugReport, diag, "Audio glitch", @"Path C:\Users\SecretName\test.wav");
        string featUrl = FeedbackHelper.BuildGitHubIssueUrl(FeedbackKind.FeatureSuggestion, diag, "Darker theme", "Add OLED option");
        string genUrl = FeedbackHelper.BuildGitHubIssueUrl(FeedbackKind.General, diag);
        string hugeInput = new string('中', 1200) + new string('A', 2000);
        string hugeUrl = FeedbackHelper.BuildGitHubIssueUrl(FeedbackKind.BugReport, diag, hugeInput, hugeInput);
        Check(bugUrl.StartsWith("https://github.com/Ling-san/JamesDSP-Windows/issues/new?template=bug_report.yml", StringComparison.Ordinal) &&
              bugUrl.Contains("labels=bug") &&
              !bugUrl.Contains("SecretName", StringComparison.OrdinalIgnoreCase) &&
              featUrl.StartsWith("https://github.com/Ling-san/JamesDSP-Windows/issues/new?template=feature_request.yml", StringComparison.Ordinal) &&
              featUrl.Contains("labels=enhancement") &&
              genUrl == FeedbackHelper.NewIssueChooseUrl &&
              hugeUrl.Length <= 1900 &&
              Uri.TryCreate(hugeUrl, UriKind.Absolute, out _),
            $"FeedbackHelper.BuildGitHubIssueUrl produces valid template URLs and clamps huge inputs (len={hugeUrl.Length})");

        // FeedbackHelper.BuildCrashReportUrl
        Exception crashEx;
        try
        {
            throw new InvalidOperationException(@"Cannot read C:\Users\SecretName\Documents\ir.wav");
        }
        catch (Exception ex)
        {
            crashEx = ex;
        }
        string crashUrl = FeedbackHelper.BuildCrashReportUrl("1.1.0", crashEx);
        Check(crashUrl.StartsWith("https://github.com/Ling-san/JamesDSP-Windows/issues/new?template=bug_report.yml", StringComparison.Ordinal) &&
              crashUrl.Contains("%5BCrash%5D") &&
              !crashUrl.Contains("SecretName", StringComparison.OrdinalIgnoreCase) &&
              crashUrl.Length <= 1900,
            $"FeedbackHelper.BuildCrashReportUrl builds sanitized crash report URL (len={crashUrl.Length})");
    }

    private static void RunAssetStagingTests(string tempDir)
    {
        // Empty / whitespace
        bool okEmpty = AssetStaging.TryStageForApo("   ", "irs", out string emptyOut, out string? emptyErr);
        Check(!okEmpty && emptyOut == "" && emptyErr == null, "AssetStaging empty path returns false cleanly");

        // Missing file
        string missing = Path.Combine(tempDir, "does_not_exist.wav");
        bool okMissing = AssetStaging.TryStageForApo(missing, "irs", out string missOut, out string? missErr);
        Check(!okMissing && missOut == missing && missErr == "File not found", "AssetStaging missing file returns false with error");

        // External file + Unicode Chinese filename
        string extDir = Path.Combine(tempDir, "external_src_\u6D4B\u8BD5");
        Directory.CreateDirectory(extDir);
        string dataSubDir = Path.Combine(tempDir, "staged_data");
        Directory.CreateDirectory(dataSubDir);

        string prevDataDir = Environment.GetEnvironmentVariable("JAMESDSP_DATA_DIR") ?? "";
        Environment.SetEnvironmentVariable("JAMESDSP_DATA_DIR", dataSubDir);
        try
        {
            string extFile = Path.Combine(extDir, "\u6D4B\u8BD5\u8109\u51B2.wav");
            byte[] payload = [0x52, 0x49, 0x46, 0x46, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06];
            File.WriteAllBytes(extFile, payload);

            bool okStage = AssetStaging.TryStageForApo(extFile, "irs", out string staged1, out string? err1);
            string expectedPrefix = Path.GetFullPath(Path.Combine(dataSubDir, "user_assets", "irs")) + Path.DirectorySeparatorChar;
            Check(okStage && err1 == null && File.Exists(staged1) &&
                  Path.GetFullPath(staged1).StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase) &&
                  Path.GetExtension(staged1).Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
                  File.ReadAllBytes(staged1).SequenceEqual(payload),
                "AssetStaging stages external Unicode file into user_assets preserving extension and bytes");

            // Idempotent reuse
            var firstWrite = File.GetLastWriteTimeUtc(staged1);
            bool okReuse = AssetStaging.TryStageForApo(extFile, "irs", out string staged2, out string? err2);
            var secondWrite = File.GetLastWriteTimeUtc(staged2);
            string stagedDir = Path.Combine(dataSubDir, "user_assets", "irs");
            Check(okReuse && err2 == null && staged1 == staged2 &&
                  firstWrite == secondWrite && Directory.GetFiles(stagedDir).Length == 1,
                "AssetStaging reuses staged file idempotently without duplicating");

            // Already inside DataDirectory passthrough
            string insideFile = Path.Combine(dataSubDir, "presets", "local.vdc");
            Directory.CreateDirectory(Path.GetDirectoryName(insideFile)!);
            File.WriteAllText(insideFile, "SR_44100:1,0,0,0,0\nSR_48000:1,0,0,0,0\n");
            bool okPass = AssetStaging.TryStageForApo(insideFile, "vdc", out string passOut, out string? passErr);
            Check(okPass && passErr == null &&
                  string.Equals(Path.GetFullPath(passOut), Path.GetFullPath(insideFile), StringComparison.OrdinalIgnoreCase),
                "AssetStaging passes through files already inside DataDirectory");

            // Sibling prefix guard (DataDir=".../staged_data" must NOT match ".../staged_data_sibling/file.vdc")
            string siblingDir = Path.Combine(tempDir, "staged_data_sibling");
            Directory.CreateDirectory(siblingDir);
            string siblingFile = Path.Combine(siblingDir, "outside.vdc");
            File.WriteAllText(siblingFile, "SR_44100:1,0,0,0,0\nSR_48000:1,0,0,0,0\n");
            bool okSibling = AssetStaging.TryStageForApo(siblingFile, "vdc", out string sibOut, out _);
            Check(okSibling && sibOut.Contains(Path.Combine("user_assets", "vdc"), StringComparison.OrdinalIgnoreCase),
                "AssetStaging stages sibling-prefix directory instead of treating it as inside DataDirectory");

            // Category sanitization & convenience wrapper
            string wrapped = AssetStaging.StageForApo(extFile, "../bad!cat");
            Check(File.Exists(wrapped) && wrapped.Contains(Path.Combine("user_assets", "badcat"), StringComparison.OrdinalIgnoreCase),
                "AssetStaging.StageForApo sanitizes category path characters");
        }
        finally
        {
            Environment.SetEnvironmentVariable("JAMESDSP_DATA_DIR", prevDataDir);
        }
    }

    private static void RunCrossLayerAudioMatrix(string root, string tempDir)
    {
        string matrixDir = Path.Combine(tempDir, "audio_matrix");
        Directory.CreateDirectory(matrixDir);

        string assetsDir = Path.Combine(root, "assets");
        string[] irFiles = Directory.GetFiles(Path.Combine(assetsDir, "irs"), "*.wav").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] vdcFiles = Directory.GetFiles(Path.Combine(assetsDir, "vdc"), "*.vdc").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        string[] eelFiles = Directory.GetFiles(Path.Combine(assetsDir, "liveprog"), "*.eel").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();

        Check(vdcFiles.Length == 3 && irFiles.Length == 6 && eelFiles.Length == 47,
            $"Bundled asset counts verified (vdc={vdcFiles.Length}, irs={irFiles.Length}, liveprog={eelFiles.Length})");

        // Export one DDCData.json entry for DDC matrix test
        var ddcDb = DdcDatabase.LoadFromFile(Path.Combine(assetsDir, "DDCData.json"));
        string exportedVdcPath = ddcDb.Entries.Count > 0
            ? ddcDb.ExportEntryToVdc(ddcDb.Entries[0], Path.Combine(matrixDir, "ddc_export"))
            : "";

        // Prepare Unicode Chinese IR files for per-SR switching test
        string cnDir = Path.Combine(matrixDir, "\u6D4B\u8BD5\u8109\u51B2\u76EE\u5F55");
        Directory.CreateDirectory(cnDir);
        string ir44Cn = Path.Combine(cnDir, "\u8109\u51B2_44k.wav");
        string ir48Cn = Path.Combine(cnDir, "\u8109\u51B2_48k.wav");
        var ir44Buf = new float[256 * 2]; ir44Buf[0] = 0.8f; ir44Buf[1] = 0.8f;
        var ir48Buf = new float[256 * 2]; ir48Buf[0] = 0.3f; ir48Buf[1] = 0.3f;
        WriteFloatWav(ir44Cn, ir44Buf, 2, 44100);
        WriteFloatWav(ir48Cn, ir48Buf, 2, 48000);

        int[] sampleRates = [44100, 48000];
        foreach (int sr in sampleRates)
        {
            string srTag = sr == 44100 ? "[44.1k]" : "[48k]";
            string outWav = Path.Combine(matrixDir, $"out_{sr}.wav");

            // Reusable synthetic stimuli
            var sine1k = MakeSineStereo(16384, sr, 1000, 1000, 0.4f, 0.4f);
            var sine80 = MakeSineStereo(24000, sr, 80, 80, 0.25f, 0.25f);
            var sine500L = MakeSineStereo(16384, sr, 500, 500, 0.5f, 0.0f);
            var sine1kAsym = MakeSineStereo(16384, sr, 1000, 1000, 0.4f, 0.1f);
            var dualTone = MakeDualToneStereo(24000, sr, 120, 4000, 0.25f, 0.25f);
            var dynSig = MakeDynamicStereo(32768, sr);
            var impulse = new float[24000 * 2];
            for (int i = 0; i < 200; i++) { impulse[i * 2] = 0.6f; impulse[i * 2 + 1] = 0.6f; }

            string wav1k = Path.Combine(matrixDir, $"in1k_{sr}.wav");
            string wav80 = Path.Combine(matrixDir, $"in80_{sr}.wav");
            string wav500L = Path.Combine(matrixDir, $"in500L_{sr}.wav");
            string wavAsym = Path.Combine(matrixDir, $"inAsym_{sr}.wav");
            string wavDual = Path.Combine(matrixDir, $"inDual_{sr}.wav");
            string wavDyn = Path.Combine(matrixDir, $"inDyn_{sr}.wav");
            string wavImp = Path.Combine(matrixDir, $"inImp_{sr}.wav");
            WriteFloatWav(wav1k, sine1k, 2, sr);
            WriteFloatWav(wav80, sine80, 2, sr);
            WriteFloatWav(wav500L, sine500L, 2, sr);
            WriteFloatWav(wavAsym, sine1kAsym, 2, sr);
            WriteFloatWav(wavDual, dualTone, 2, sr);
            WriteFloatWav(wavDyn, dynSig, 2, sr);
            WriteFloatWav(wavImp, impulse, 2, sr);

            // 1. Master Bypass (bit-exact), PostGain (-6 dB), Limiter (-6 dB)
            {
                var bypassCfg = new DspConfigModel { MasterEnable = false, MasterPostGain = -12f };
                int rc = NativeUiBridge.ProcessWav(wav1k, outWav, bypassCfg);
                var outPcm = ReadFloatWav(outWav, out _, out _);
                Check(rc == 0 && outPcm.Length == sine1k.Length && outPcm.SequenceEqual(sine1k),
                    $"{srTag} M1 Master bypass is bit-exact");

                var gainCfg = new DspConfigModel { MasterPostGain = -6f };
                rc = NativeUiBridge.ProcessWav(wav1k, outWav, gainCfg);
                outPcm = ReadFloatWav(outWav, out _, out _);
                float ratio = RmsOf(outPcm, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                Check(rc == 0 && AllFinite(outPcm) && ratio is > 0.45f and < 0.56f,
                    $"{srTag} M1 PostGain -6 dB ratio={ratio:0.000}");

                var limCfg = new DspConfigModel { MasterPostGain = 12f, MasterLimThreshold = -6f, MasterLimRelease = 60f };
                rc = NativeUiBridge.ProcessWav(wav1k, outWav, limCfg);
                outPcm = ReadFloatWav(outWav, out _, out _);
                float maxPk = MaxAbs(outPcm, 2, 0, 4000, 16384);
                Check(rc == 0 && AllFinite(outPcm) && maxPk < 0.60f,
                    $"{srTag} M1 Limiter -6 dB maxPeak={maxPk:0.000}");
            }

            // 2. Compander (+1.0 vs -1.0 across all 4 TF modes 0..3)
            for (int tf = 0; tf <= 3; tf++)
            {
                var cNeg = new DspConfigModel { CompanderEnable = true, CompanderGranularity = 2, CompanderTimeConstant = 0.22f, CompanderTimeFreqTransforms = tf };
                cNeg.SetCompanderResponse(DspConfigModel.DefaultCompFreqs, [-1.0, -1.0, -1.0, -1.0, -1.0, -1.0, -1.0]);
                int rcN = NativeUiBridge.ProcessWav(wavDyn, outWav, cNeg);
                var pNeg = ReadFloatWav(outWav, out _, out _);
                float rNeg = RmsOf(pNeg, 2, 0, 16000, 30000);

                var cPos = new DspConfigModel { CompanderEnable = true, CompanderGranularity = 2, CompanderTimeConstant = 0.22f, CompanderTimeFreqTransforms = tf };
                cPos.SetCompanderResponse(DspConfigModel.DefaultCompFreqs, [1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0]);
                int rcP = NativeUiBridge.ProcessWav(wavDyn, outWav, cPos);
                var pPos = ReadFloatWav(outWav, out _, out _);
                float rPos = RmsOf(pPos, 2, 0, 16000, 30000);

                Check(rcN == 0 && rcP == 0 && AllFinite(pNeg) && AllFinite(pPos) && rNeg > 0.01f && rPos > 0.01f && Math.Abs(rPos - rNeg) > 0.005f,
                    $"{srTag} M2 Compander tf={tf} neg={rNeg:0.000} pos={rPos:0.000}");
            }

            // 3. Dynamic Bass Boost (+10 dB @ 80 Hz)
            {
                NativeUiBridge.ProcessWav(wav80, outWav, new DspConfigModel());
                var offPcm = ReadFloatWav(outWav, out _, out _);
                var bassCfg = new DspConfigModel { BassEnable = true, BassMaxGain = 10f };
                int rc = NativeUiBridge.ProcessWav(wav80, outWav, bassCfg);
                var onPcm = ReadFloatWav(outWav, out _, out _);
                float offRms = RmsOf(offPcm, 2, 0, 8000, 22000);
                float onRms = RmsOf(onPcm, 2, 0, 8000, 22000);
                Check(rc == 0 && AllFinite(onPcm) && onRms > offRms * 1.15f,
                    $"{srTag} M3 BassBoost +10 dB ({offRms:0.000} -> {onRms:0.000})");
            }

            // 4. Multimodal EQ (FIR 0 + all 5 IIR filter types 1..5 + Akima + custom freqs + official Bass preset)
            {
                double[] customFreqs = (double[])DspConfigModel.DefaultEqFreqs.Clone();
                customFreqs[8] = 1000.0;
                double[] g1k = [0, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0];
                for (int ft = 0; ft <= 5; ft++)
                {
                    var eqCfg = new DspConfigModel { ToneEnable = true, ToneFilterType = ft, ToneInterpolation = ft == 0 ? 0 : 1 };
                    eqCfg.SetToneEq(customFreqs, g1k);
                    int rc = NativeUiBridge.ProcessWav(wav1k, outWav, eqCfg);
                    var eqPcm = ReadFloatWav(outWav, out _, out _);
                    float ratio = RmsOf(eqPcm, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                    Check(rc == 0 && AllFinite(eqPcm) && ratio > 1.3f,
                        $"{srTag} M4 Multimodal EQ ft={ft} +6dB @ 1kHz ratio={ratio:0.000}");
                }

                var bassPreset = DspConfigModel.OfficialEqPresets.First(p => p.Name == "Bass");
                var presetCfg = new DspConfigModel { ToneEnable = true, ToneFilterType = 0, ToneInterpolation = 0 };
                presetCfg.SetToneEq(DspConfigModel.DefaultEqFreqs, bassPreset.Gains15);
                int prc = NativeUiBridge.ProcessWav(wav80, outWav, presetCfg);
                var prePcm = ReadFloatWav(outWav, out _, out _);
                float preRatio = RmsOf(prePcm, 2, 0, 8000, 22000) / RmsOf(sine80, 2, 0, 8000, 22000);
                Check(prc == 0 && AllFinite(prePcm) && preRatio > 1.5f,
                    $"{srTag} M4 Multimodal EQ official Bass preset @ 80Hz ratio={preRatio:0.000}");
            }

            // 5. Parametric EQ (PEQ-only +6 dB PK @ 1 kHz, PEQ+GEQ merge, PEQ Preamp -6 dB)
            {
                var pkBand = new ParametricEqBandList { new(1000, 6.0, 1.41, ParametricEqFilterType.Peaking) };
                var peqOnly = new DspConfigModel { PeqEnable = true, PeqPreamp = 0f, PeqBands = pkBand.Serialize() };
                int rc = NativeUiBridge.ProcessWav(wav1k, outWav, peqOnly);
                var pcm1 = ReadFloatWav(outWav, out _, out _);
                float r1 = RmsOf(pcm1, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                Check(rc == 0 && AllFinite(pcm1) && r1 is > 1.4f and < 2.4f,
                    $"{srTag} M5 PEQ-only +6dB PK @ 1kHz ratio={r1:0.000}");

                var flatBand = new ParametricEqBandList { new(1000, 0.0, 1.41, ParametricEqFilterType.Peaking) };
                var peqPreamp = new DspConfigModel { PeqEnable = true, PeqPreamp = -6f, PeqBands = flatBand.Serialize() };
                rc = NativeUiBridge.ProcessWav(wav1k, outWav, peqPreamp);
                var pcm2 = ReadFloatWav(outWav, out _, out _);
                float r2 = RmsOf(pcm2, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                Check(rc == 0 && AllFinite(pcm2) && r2 is > 0.43f and < 0.58f,
                    $"{srTag} M5 PEQ Preamp -6 dB (with flat 0dB band) ratio={r2:0.000}");

                var peqGeq = new DspConfigModel
                {
                    PeqEnable = true,
                    PeqPreamp = 0f,
                    PeqBands = pkBand.Serialize(),
                    GraphicEqEnable = true,
                    GraphicEqParam = "GraphicEQ: 25 0; 1000 3; 16000 0"
                };
                rc = NativeUiBridge.ProcessWav(wav1k, outWav, peqGeq);
                var pcm3 = ReadFloatWav(outWav, out _, out _);
                float r3 = RmsOf(pcm3, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                Check(rc == 0 && AllFinite(pcm3) && r3 > r1 * 1.15f,
                    $"{srTag} M5 PEQ+GEQ merge (+9dB total) ratio={r3:0.000} > peqOnly={r1:0.000}");
            }

            // 6. GraphicEQ & AutoEQ conversion -> real audio boost
            {
                var conv = AutoEqParser.ConvertToGraphicEq("Preamp: 0 dB\nFilter 1: ON PK Fc 1000 Hz Gain 6.0 dB Q 1.41\n");
                var geqCfg = new DspConfigModel { GraphicEqEnable = conv.Ok, GraphicEqParam = conv.GraphicEqParam };
                int rc = NativeUiBridge.ProcessWav(wav1k, outWav, geqCfg);
                var pcm = ReadFloatWav(outWav, out _, out _);
                float ratio = RmsOf(pcm, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                Check(conv.Ok && rc == 0 && AllFinite(pcm) && ratio is > 1.4f and < 2.4f,
                    $"{srTag} M6 AutoEQ->GraphicEQ +6dB @ 1kHz ratio={ratio:0.000}");
            }

            // 7. ViPER-DDC (ALL 3 bundled .vdc files + exported DDCData.json entry)
            {
                var allVdc = vdcFiles.ToList();
                if (!string.IsNullOrEmpty(exportedVdcPath)) allVdc.Add(exportedVdcPath);
                NativeUiBridge.ProcessWav(wavDual, outWav, new DspConfigModel());
                var flatRef = ReadFloatWav(outWav, out _, out _);
                foreach (string vdc in allVdc)
                {
                    var ddcCfg = new DspConfigModel { DdcEnable = true, DdcFile = vdc };
                    int rc = NativeUiBridge.ProcessWav(wavDual, outWav, ddcCfg);
                    var pcm = ReadFloatWav(outWav, out _, out _);
                    float diff = RmsDiff(pcm, flatRef, 2, 4000, 20000);
                    Check(rc == 0 && AllFinite(pcm) && diff > 1e-4f,
                        $"{srTag} M7 ViPER-DDC '{Path.GetFileName(vdc)}' diff={diff:0.0000}");
                }
            }

            // 8. Convolver (ALL 6 bundled IRs + SwapChannels L->R + Church tail + per-SR + Unicode Chinese)
            {
                foreach (string ir in irFiles)
                {
                    string name = Path.GetFileName(ir);
                    string inPath = name.Equals("SwapChannels.wav", StringComparison.OrdinalIgnoreCase) ? wav500L
                        : name.Equals("Church.wav", StringComparison.OrdinalIgnoreCase) ? wavImp : wav1k;
                    var irCfg = new DspConfigModel { ConvolverEnable = true, ConvolverFile = ir };
                    int rc = NativeUiBridge.ProcessWav(inPath, outWav, irCfg);
                    var pcm = ReadFloatWav(outWav, out _, out _);
                    if (name.Equals("SwapChannels.wav", StringComparison.OrdinalIgnoreCase))
                    {
                        float l = RmsOf(pcm, 2, 0, 4000, 14000);
                        float r = RmsOf(pcm, 2, 1, 4000, 14000);
                        Check(rc == 0 && AllFinite(pcm) && r > 0.20f && l < r * 0.1f,
                            $"{srTag} M8 Convolver SwapChannels.wav swaps L->R (L={l:0.000}, R={r:0.000})");
                    }
                    else if (name.Equals("Church.wav", StringComparison.OrdinalIgnoreCase))
                    {
                        float tail = RmsOf(pcm, 2, 0, 4000, 18000);
                        Check(rc == 0 && AllFinite(pcm) && tail > 0.005f,
                            $"{srTag} M8 Convolver Church.wav tail RMS={tail:0.0000}");
                    }
                    else
                    {
                        float rms = RmsOf(pcm, 2, 0, 4000, 14000);
                        Check(rc == 0 && AllFinite(pcm) && rms > 0.01f,
                            $"{srTag} M8 Convolver '{name}' RMS={rms:0.0000}");
                    }
                }

                // Per-SR switching + Unicode Chinese path
                var perSrCfg = new DspConfigModel
                {
                    ConvolverEnable = true,
                    ConvolverFile = sr == 44100 ? ir48Cn : ir44Cn, // intentionally wrong fallback
                    ConvolverSampleRateFiles = new Dictionary<int, string> { [44100] = ir44Cn, [48000] = ir48Cn }
                };
                int srRc = NativeUiBridge.ProcessWav(wav1k, outWav, perSrCfg);
                var srPcm = ReadFloatWav(outWav, out _, out _);
                float srRatio = RmsOf(srPcm, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                bool expectedOk = sr == 44100 ? srRatio > 0.65f : srRatio < 0.45f;
                Check(srRc == 0 && AllFinite(srPcm) && expectedOk,
                    $"{srTag} M8 Convolver per-SR + Unicode path ratio={srRatio:0.000}");
            }

            // 9. Liveprog EEL2 (ALL 47 bundled scripts: ValidateLiveprog + ProcessWav)
            {
                var eelFailures = new List<string>();
                int eelPassed = 0;
                foreach (string eelPath in eelFiles)
                {
                    string name = Path.GetFileName(eelPath);
                    string code = File.ReadAllText(eelPath);
                    var val = NativeUiBridge.ValidateLiveprog(code, sr);
                    if (val.StatusCode <= 0)
                    {
                        eelFailures.Add($"{name} [compile status={val.StatusCode}, err=\"{val.ErrorMessage}\"]");
                        continue;
                    }

                    string inPath = name.Equals("swapChannels.eel", StringComparison.OrdinalIgnoreCase) ? wav500L : wav1k;
                    var lpCfg = new DspConfigModel { LiveprogEnable = true, LiveprogFile = eelPath };
                    int rc = NativeUiBridge.ProcessWav(inPath, outWav, lpCfg);
                    if (rc != 0)
                    {
                        eelFailures.Add($"{name} [processWav rc={rc}]");
                        continue;
                    }

                    var pcm = ReadFloatWav(outWav, out _, out _);
                    if (!AllFinite(pcm))
                    {
                        eelFailures.Add($"{name} [non-finite samples]");
                        continue;
                    }

                    if (name.Equals("swapChannels.eel", StringComparison.OrdinalIgnoreCase))
                    {
                        float l = RmsOf(pcm, 2, 0, 4000, 14000);
                        float r = RmsOf(pcm, 2, 1, 4000, 14000);
                        if (!(r > 0.25f && l < 0.01f))
                        {
                            eelFailures.Add($"{name} [expected L->R swap, got L={l:0.000} R={r:0.000}]");
                            continue;
                        }
                    }
                    else if (name.Equals("gainControl.eel", StringComparison.OrdinalIgnoreCase))
                    {
                        float ratio = RmsOf(pcm, 2, 0, 4000, 14000) / RmsOf(sine1k, 2, 0, 4000, 14000);
                        if (!(ratio is > 0.35f and < 0.45f))
                        {
                            eelFailures.Add($"{name} [expected -8dB ~0.398x, got ratio={ratio:0.000}]");
                            continue;
                        }
                    }
                    eelPassed++;
                }

                Check(eelFailures.Count == 0,
                    $"{srTag} M9 Liveprog EEL2 all {eelFiles.Length} bundled scripts ({eelPassed}/{eelFiles.Length} ok)" +
                    (eelFailures.Count > 0 ? $" FAILURES: {string.Join("; ", eelFailures)}" : ""));
            }

            // 10. Vacuum Tube Modeling (TubePregain = 800 -> THD clearly higher than off)
            {
                NativeUiBridge.ProcessWav(wav1k, outWav, new DspConfigModel());
                var offPcm = ReadFloatWav(outWav, out _, out _);
                var tubeCfg = new DspConfigModel { TubeEnable = true, TubePregain = 800f };
                int rc = NativeUiBridge.ProcessWav(wav1k, outWav, tubeCfg);
                var onPcm = ReadFloatWav(outWav, out _, out _);
                float thdOff = ComputeThdRatio(offPcm, 2, 0, 8000, 8192, sr, 1000.0);
                float thdOn = ComputeThdRatio(onPcm, 2, 0, 8000, 8192, sr, 1000.0);
                Check(rc == 0 && AllFinite(onPcm) && thdOn > thdOff * 2.0f + 1e-4f,
                    $"{srTag} M10 VacuumTube +8dB THD ({thdOff:0.0000} -> {thdOn:0.0000})");
            }

            // 11. Soundstage Wideness (20 narrows vs 90 widens side energy)
            {
                var cN = new DspConfigModel { StereoWideEnable = true, StereoWideLevel = 20f };
                var cW = new DspConfigModel { StereoWideEnable = true, StereoWideLevel = 90f };
                int rcN = NativeUiBridge.ProcessWav(wavAsym, outWav, cN);
                var pN = ReadFloatWav(outWav, out _, out _);
                int rcW = NativeUiBridge.ProcessWav(wavAsym, outWav, cW);
                var pW = ReadFloatWav(outWav, out _, out _);
                double sideN = SideEnergy(pN, 2, 4000, 14000);
                double sideW = SideEnergy(pW, 2, 4000, 14000);
                Check(rcN == 0 && rcW == 0 && AllFinite(pN) && AllFinite(pW) && sideW > sideN * 1.3,
                    $"{srTag} M11 StereoWide 20<90 side energy ({sideN:0.00} < {sideW:0.00})");
            }

            // 12. Crossfeed (ALL 7 modes 0,1,2,3,4,5,99)
            {
                int[] modes = [0, 1, 2, 3, 4, 5, 99];
                foreach (int m in modes)
                {
                    var cfCfg = new DspConfigModel
                    {
                        CrossfeedEnable = true,
                        CrossfeedMode = m,
                        CrossfeedBs2bFcut = 1600,
                        CrossfeedBs2bFeed = 130
                    };
                    int rc = NativeUiBridge.ProcessWav(wav500L, outWav, cfCfg);
                    var pcm = ReadFloatWav(outWav, out _, out _);
                    float l = RmsOf(pcm, 2, 0, 4000, 14000);
                    float r = RmsOf(pcm, 2, 1, 4000, 14000);
                    Check(rc == 0 && AllFinite(pcm) && l > 0.05f && r > 0.01f,
                        $"{srTag} M12 Crossfeed mode={m} L={l:0.000} R_bleed={r:0.000}");
                }
            }

            // 13. Virtual Room Reverb (presets 7 Small Room 1, 5 Large Hall 1, 15 Plate High osf=2, 17 Long Reverb 1 osf=2)
            {
                int[] revPresets = [7, 5, 15, 17];
                foreach (int pi in revPresets)
                {
                    var revCfg = new DspConfigModel { ReverbEnable = true };
                    revCfg.ApplyReverbPreset(pi);
                    int rc = NativeUiBridge.ProcessWav(wavImp, outWav, revCfg);
                    var pcm = ReadFloatWav(outWav, out _, out _);
                    float tail = RmsOf(pcm, 2, 0, 4000, 18000);
                    Check(rc == 0 && AllFinite(pcm) && tail > 0.002f,
                        $"{srTag} M13 Reverb preset={pi} (osf={revCfg.ReverbOsf}) tail={tail:0.0000}");
                }
            }
        }
    }

    private static void WriteFloatWav(string path, float[] interleaved, uint channels, int sampleRate)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);
        uint dataBytes = (uint)(interleaved.Length * sizeof(float));
        bw.Write("RIFF"u8);
        bw.Write(36u + dataBytes);
        bw.Write("WAVEfmt "u8);
        bw.Write(16u);
        bw.Write((ushort)3); // IEEE float
        bw.Write((ushort)channels);
        bw.Write((uint)sampleRate);
        bw.Write((uint)(sampleRate * channels * 4));
        bw.Write((ushort)(channels * 4));
        bw.Write((ushort)32);
        bw.Write("data"u8);
        bw.Write(dataBytes);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(interleaved.AsSpan());
        bw.Write(bytes);
    }

    private static float[] ReadFloatWav(string path, out int channels, out int sampleRate)
    {
        channels = 0;
        sampleRate = 0;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var br = new BinaryReader(fs);
        var riff = br.ReadBytes(4);
        br.ReadUInt32(); // file size
        var wave = br.ReadBytes(4);
        if (System.Text.Encoding.ASCII.GetString(riff) != "RIFF" ||
            System.Text.Encoding.ASCII.GetString(wave) != "WAVE")
            throw new InvalidDataException($"Invalid WAV header: {path}");

        ushort fmtTag = 0;
        ushort bits = 0;
        byte[]? dataBytes = null;
        while (fs.Position + 8 <= fs.Length)
        {
            string chunkId = System.Text.Encoding.ASCII.GetString(br.ReadBytes(4));
            uint chunkSize = br.ReadUInt32();
            long nextPos = fs.Position + chunkSize + (chunkSize & 1);
            if (chunkId == "fmt ")
            {
                fmtTag = br.ReadUInt16();
                channels = br.ReadUInt16();
                sampleRate = (int)br.ReadUInt32();
                br.ReadUInt32(); // byte rate
                br.ReadUInt16(); // block align
                bits = br.ReadUInt16();
            }
            else if (chunkId == "data")
            {
                dataBytes = br.ReadBytes((int)chunkSize);
            }
            fs.Position = Math.Min(nextPos, fs.Length);
        }

        if (fmtTag != 3 || bits != 32 || dataBytes == null)
            throw new InvalidDataException($"Expected 32-bit float WAV: {path} (fmt={fmtTag}, bits={bits})");

        var samples = new float[dataBytes.Length / sizeof(float)];
        Buffer.BlockCopy(dataBytes, 0, samples, 0, samples.Length * sizeof(float));
        return samples;
    }

    private static float[] MakeSineStereo(int frames, int fs, double freqL, double freqR, float ampL, float ampR)
    {
        var buf = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            buf[i * 2] = (float)(ampL * Math.Sin(2.0 * Math.PI * freqL * i / fs));
            buf[i * 2 + 1] = (float)(ampR * Math.Sin(2.0 * Math.PI * freqR * i / fs));
        }
        return buf;
    }

    private static float[] MakeDualToneStereo(int frames, int fs, double f1, double f2, float a1, float a2)
    {
        var buf = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            float s = (float)(a1 * Math.Sin(2.0 * Math.PI * f1 * i / fs) + a2 * Math.Sin(2.0 * Math.PI * f2 * i / fs));
            buf[i * 2] = s;
            buf[i * 2 + 1] = s;
        }
        return buf;
    }

    private static float[] MakeDynamicStereo(int frames, int fs)
    {
        var buf = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            double t = (double)i / fs;
            double env = 0.08 + 0.42 * (0.5 + 0.5 * Math.Sin(2.0 * Math.PI * 3.0 * t));
            float s = (float)(env * (0.6 * Math.Sin(2.0 * Math.PI * 1000.0 * t) + 0.4 * Math.Sin(2.0 * Math.PI * 220.0 * t)));
            buf[i * 2] = s;
            buf[i * 2 + 1] = s;
        }
        return buf;
    }

    private static bool AllFinite(float[] buf)
    {
        for (int i = 0; i < buf.Length; i++)
            if (!float.IsFinite(buf[i])) return false;
        return true;
    }

    private static float RmsOf(float[] buf, int channels, int chIdx, int startFrame, int endFrame)
    {
        double sum = 0.0;
        int count = 0;
        int hi = Math.Min(endFrame, buf.Length / channels);
        for (int i = startFrame; i < hi; i++)
        {
            float v = buf[i * channels + chIdx];
            sum += (double)v * v;
            count++;
        }
        return count > 0 ? (float)Math.Sqrt(sum / count) : 0f;
    }

    private static float RmsDiff(float[] a, float[] b, int channels, int startFrame, int endFrame)
    {
        double sum = 0.0;
        int count = 0;
        int hi = Math.Min(endFrame, Math.Min(a.Length, b.Length) / channels);
        for (int i = startFrame; i < hi; i++)
        {
            double d = a[i * channels] - b[i * channels];
            sum += d * d;
            count++;
        }
        return count > 0 ? (float)Math.Sqrt(sum / count) : 0f;
    }

    private static float MaxAbs(float[] buf, int channels, int chIdx, int startFrame, int endFrame)
    {
        float max = 0f;
        int hi = Math.Min(endFrame, buf.Length / channels);
        for (int i = startFrame; i < hi; i++)
            max = Math.Max(max, Math.Abs(buf[i * channels + chIdx]));
        return max;
    }

    private static double SideEnergy(float[] buf, int channels, int startFrame, int endFrame)
    {
        double sum = 0.0;
        int hi = Math.Min(endFrame, buf.Length / channels);
        for (int i = startFrame; i < hi; i++)
        {
            double s = buf[i * channels] - buf[i * channels + 1];
            sum += s * s;
        }
        return sum;
    }

    private static float ComputeThdRatio(float[] buf, int channels, int chIdx, int startFrame, int count, double fs, double fundHz)
    {
        double re1 = 0, im1 = 0, re2 = 0, im2 = 0, re3 = 0, im3 = 0;
        for (int i = 0; i < count; i++)
        {
            double w = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (count - 1));
            double x = buf[(startFrame + i) * channels + chIdx] * w;
            double ph = 2.0 * Math.PI * fundHz * i / fs;
            re1 += x * Math.Cos(ph); im1 += x * Math.Sin(ph);
            re2 += x * Math.Cos(2.0 * ph); im2 += x * Math.Sin(2.0 * ph);
            re3 += x * Math.Cos(3.0 * ph); im3 += x * Math.Sin(3.0 * ph);
        }
        double m1 = Math.Sqrt(re1 * re1 + im1 * im1) + 1e-12;
        double m2 = Math.Sqrt(re2 * re2 + im2 * im2);
        double m3 = Math.Sqrt(re3 * re3 + im3 * im3);
        return (float)((m2 + m3) / m1);
    }
}
