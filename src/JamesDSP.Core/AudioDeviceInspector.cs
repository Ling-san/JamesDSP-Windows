using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace JamesDSP.Core;

public sealed class AudioEndpointInfo
{
    public string Guid { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsActive { get; set; }
    public bool IsDefault { get; set; }
    public bool HasFxProperties { get; set; }
    public bool IsJamesDspInstalled { get; set; }
    public string InstalledMode { get; set; } = "not-installed";
    public bool IsEqualizerApoInstalled { get; set; }
    public List<string> ExistingEfx { get; set; } = [];
    public List<string> ExistingMfx { get; set; } = [];
    public List<string> ExistingSfx { get; set; } = [];
}

public static class AudioDeviceInspector
{
    public const string ClsidEfx = "{7A3E9C12-4F81-4B2D-9E63-1D8A5C4B2F01}";
    public const string ClsidMfx = "{7A3E9C12-4F81-4B2D-9E63-1D8A5C4B2F02}";
    public const string ClsidSfx = "{7A3E9C12-4F81-4B2D-9E63-1D8A5C4B2F03}";

    public const string EqApoPre = "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}";
    public const string EqApoPost = "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}";

    public const string KeyFxAssociation = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},0";
    public const string KeySfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},5";
    public const string KeyMfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},6";
    public const string KeyEfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},7";
    public const string KeyCompSfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},13";
    public const string KeyCompMfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},14";
    public const string KeyCompEfx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},15";
    public const string KeySfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},5";
    public const string KeyMfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},6";
    public const string KeyEfxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},7";
    public const string KeyDisableEnhancements = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    public const string DefaultProcessingMode = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
    // KSNODETYPE_ANY: works for headphones, speakers, Bluetooth A2DP, USB DAC, etc.
    public const string DefaultFxAssociation = "{00000000-0000-0000-0000-000000000000}";

    private const string RenderRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";

    public static List<AudioEndpointInfo> EnumerateRenderEndpoints()
    {
        var list = new List<AudioEndpointInfo>();
        string defaultGuid = TryGetDefaultRenderGuid();

        using var root = Registry.LocalMachine.OpenSubKey(RenderRoot);
        if (root == null) return list;

        foreach (var guid in root.GetSubKeyNames())
        {
            using var devKey = root.OpenSubKey(guid);
            if (devKey == null) continue;
            var state = Convert.ToInt32(devKey.GetValue("DeviceState", 0));
            // Skip unplugged/not-present (bit 2 = disabled, bit 4 = not present, bit 8 = unplugged)
            if ((state & 0x4) != 0) continue;

            using var props = devKey.OpenSubKey("Properties");
            var name = props?.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2")?.ToString() ?? "";
            var desc = props?.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6")?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(desc)) continue;

            var info = new AudioEndpointInfo
            {
                Guid = guid,
                Name = name,
                Description = desc,
                IsActive = (state == 1),
                IsDefault = string.Equals(guid, defaultGuid, StringComparison.OrdinalIgnoreCase)
            };

            using var fx = devKey.OpenSubKey("FxProperties");
            if (fx != null)
            {
                info.HasFxProperties = true;
                info.ExistingSfx = ReadGuids(fx, KeySfx, KeyCompSfx);
                info.ExistingMfx = ReadGuids(fx, KeyMfx, KeyCompMfx);
                info.ExistingEfx = ReadGuids(fx, KeyEfx, KeyCompEfx);

                var all = info.ExistingSfx.Concat(info.ExistingMfx).Concat(info.ExistingEfx).ToList();
                info.IsEqualizerApoInstalled = all.Any(g =>
                    g.Equals(EqApoPre, StringComparison.OrdinalIgnoreCase) ||
                    g.Equals(EqApoPost, StringComparison.OrdinalIgnoreCase));

                if (ReadMulti(fx, KeyCompEfx).Any(g => g.Equals(ClsidEfx, StringComparison.OrdinalIgnoreCase)))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "composite-efx";
                }
                else if (ReadMulti(fx, KeyCompMfx).Any(g => g.Equals(ClsidMfx, StringComparison.OrdinalIgnoreCase)))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "composite-mfx";
                }
                else if (ReadMulti(fx, KeyCompSfx).Any(g => g.Equals(ClsidSfx, StringComparison.OrdinalIgnoreCase)))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "composite-sfx";
                }
                else if (string.Equals(fx.GetValue(KeyEfx)?.ToString(), ClsidEfx, StringComparison.OrdinalIgnoreCase))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "direct-efx";
                }
                else if (string.Equals(fx.GetValue(KeyMfx)?.ToString(), ClsidMfx, StringComparison.OrdinalIgnoreCase))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "direct-mfx";
                }
                else if (string.Equals(fx.GetValue(KeySfx)?.ToString(), ClsidSfx, StringComparison.OrdinalIgnoreCase))
                {
                    info.IsJamesDspInstalled = true;
                    info.InstalledMode = "direct-sfx";
                }
            }

            list.Add(info);
        }

        return list
            .OrderByDescending(e => e.IsDefault)
            .ThenByDescending(e => e.IsActive)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsDllRegistered()
    {
        using var k1 = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\CLSID\{ClsidEfx}\InprocServer32");
        using var k2 = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\AudioEngine\AudioProcessingObjects\{ClsidEfx}");
        return k1 != null && k2 != null;
    }

    private static List<string> ReadGuids(RegistryKey fx, string singleKey, string compKey)
    {
        var set = new List<string>();
        var s = fx.GetValue(singleKey)?.ToString();
        if (!string.IsNullOrWhiteSpace(s)) set.Add(s);
        foreach (var m in ReadMulti(fx, compKey))
        {
            if (!set.Contains(m, StringComparer.OrdinalIgnoreCase)) set.Add(m);
        }
        return set;
    }

    private static string[] ReadMulti(RegistryKey fx, string key)
    {
        var v = fx.GetValue(key);
        if (v is string[] arr) return arr.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (v is string s && !string.IsNullOrWhiteSpace(s)) return [s];
        return [];
    }

    private static string TryGetDefaultRenderGuid()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            int hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var dev);
            if (hr != 0 || dev == null) return "";
            dev.GetId(out var idPtr);
            var id = Marshal.PtrToStringUni(idPtr) ?? "";
            Marshal.FreeCoTaskMem(idPtr);
            Marshal.ReleaseComObject(dev);
            Marshal.ReleaseComObject(enumerator);
            // Device ID format: {0.0.0.00000000}.{GUID}
            int idx = id.LastIndexOf('{');
            return idx >= 0 ? id[idx..] : "";
        }
        catch
        {
            return "";
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int NotImpl1();
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object? ppInterface);
        [PreserveSig]
        int NotImpl2();
        [PreserveSig]
        int GetId(out IntPtr ppstrId);
        [PreserveSig]
        int GetState(out uint pdwState);
    }
}

public static class ApoInstallPlanner
{
    public static string[] GetCandidateModes(bool hasOriginalEfx) =>
        hasOriginalEfx
            ? ["composite-efx", "direct-efx", "composite-mfx", "direct-mfx", "composite-sfx", "direct-sfx"]
            : ["composite-mfx", "direct-mfx", "composite-sfx", "direct-sfx", "composite-efx", "direct-efx"];
}

public sealed record ApoProbeResult(
    bool StreamOpened,
    bool ApoHeartbeatIncreased,
    bool TraceGrew,
    int HeartbeatDelta,
    long TraceByteDelta,
    string Detail);

public static class ApoLiveProbe
{
    private const uint ClsCtxAll = 23u;
    private const int AudclntSharemodeShared = 0;
    private const uint AudclntBufferFlagsSilent = 0x2u;

    private static readonly Guid IidIAudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    private static readonly Guid IidIAudioRenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");

    public static ApoProbeResult ProbeEndpointSilent(string endpointGuid, int durationMs = 280)
    {
        string normalized = (endpointGuid ?? "").Trim();
        if (string.IsNullOrEmpty(normalized))
            return new ApoProbeResult(false, false, false, 0, 0, "Empty endpoint GUID");

        if (!normalized.StartsWith('{')) normalized = "{" + normalized;
        if (!normalized.EndsWith('}')) normalized += "}";
        string deviceId = "{0.0.0.00000000}." + normalized;
        int waitMs = Math.Max(0, durationMs);

        int hbBefore = 0;
        long traceBefore = GetTraceFileSize();
        using var ipc = new IpcBridge();
        hbBefore = ipc.ReadTelemetry().Heartbeat;

        AudioDeviceInspector.IMMDeviceEnumerator? enumerator = null;
        AudioDeviceInspector.IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioRenderClient? renderClient = null;
        IntPtr pwfx = IntPtr.Zero;
        bool started = false;
        bool streamOpened = false;

        try
        {
            enumerator = (AudioDeviceInspector.IMMDeviceEnumerator)new AudioDeviceInspector.MMDeviceEnumeratorComObject();
            int hr = enumerator.GetDevice(deviceId, out device);
            if (hr != 0 || device == null)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"GetDevice failed hr=0x{hr:X8} id={deviceId}");

            Guid iidAudioClient = IidIAudioClient;
            hr = device.Activate(ref iidAudioClient, ClsCtxAll, IntPtr.Zero, out var audioClientObj);
            if (hr != 0 || audioClientObj is not IAudioClient ac)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IMMDevice.Activate(IAudioClient) failed hr=0x{hr:X8}");
            audioClient = ac;

            hr = audioClient.GetMixFormat(out pwfx);
            if (hr != 0 || pwfx == IntPtr.Zero)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioClient.GetMixFormat failed hr=0x{hr:X8}");

            long hnsDuration = Math.Max(5_000_000L, (long)waitMs * 10_000L + 1_000_000L);
            hr = audioClient.Initialize(AudclntSharemodeShared, 0, hnsDuration, 0, pwfx, IntPtr.Zero);
            if (hr != 0)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioClient.Initialize failed hr=0x{hr:X8}");

            hr = audioClient.GetBufferSize(out uint bufferFrames);
            if (hr != 0 || bufferFrames == 0)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioClient.GetBufferSize failed hr=0x{hr:X8} frames={bufferFrames}");

            Guid iidRenderClient = IidIAudioRenderClient;
            hr = audioClient.GetService(ref iidRenderClient, out var renderClientObj);
            if (hr != 0 || renderClientObj is not IAudioRenderClient rc)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioClient.GetService(IAudioRenderClient) failed hr=0x{hr:X8}");
            renderClient = rc;

            hr = renderClient.GetBuffer(bufferFrames, out _);
            if (hr != 0)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioRenderClient.GetBuffer failed hr=0x{hr:X8}");

            hr = renderClient.ReleaseBuffer(bufferFrames, AudclntBufferFlagsSilent);
            if (hr != 0)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioRenderClient.ReleaseBuffer failed hr=0x{hr:X8}");

            hr = audioClient.Start();
            if (hr != 0)
                return BuildResult(false, ipc, hbBefore, traceBefore, $"IAudioClient.Start failed hr=0x{hr:X8}");

            started = true;
            streamOpened = true;
            if (waitMs > 0)
                Thread.Sleep(waitMs);

            return BuildResult(true, ipc, hbBefore, traceBefore, $"Silent stream ran {waitMs}ms ({bufferFrames} frames)");
        }
        catch (Exception ex)
        {
            return BuildResult(streamOpened, ipc, hbBefore, traceBefore, $"Probe exception: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (started && audioClient != null)
            {
                try { _ = audioClient.Stop(); } catch (COMException) { }
            }
            if (pwfx != IntPtr.Zero)
                Marshal.FreeCoTaskMem(pwfx);
            if (renderClient != null)
                Marshal.ReleaseComObject(renderClient);
            if (audioClient != null)
                Marshal.ReleaseComObject(audioClient);
            if (device != null)
                Marshal.ReleaseComObject(device);
            if (enumerator != null)
                Marshal.ReleaseComObject(enumerator);
        }
    }

    private static ApoProbeResult BuildResult(bool streamOpened, IpcBridge ipc, int hbBefore, long traceBefore, string detail)
    {
        int hbAfter = ipc.ReadTelemetry().Heartbeat;
        long traceAfter = GetTraceFileSize();
        int hbDelta = hbAfter - hbBefore;
        long traceDelta = traceAfter - traceBefore;
        return new ApoProbeResult(
            streamOpened,
            hbDelta > 0,
            traceDelta > 0,
            hbDelta,
            traceDelta,
            detail);
    }

    private static long GetTraceFileSize()
    {
        try
        {
            var fi = new FileInfo(JamesDspPaths.ApoTraceLogPath);
            return fi.Exists ? fi.Length : 0L;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0L;
        }
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig]
        int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);
        [PreserveSig]
        int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig]
        int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig]
        int Start();
        [PreserveSig]
        int Stop();
        [PreserveSig]
        int Reset();
        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);
        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig]
        int GetBuffer(uint numFramesRequested, out IntPtr ppData);
        [PreserveSig]
        int ReleaseBuffer(uint numFramesWritten, uint dwFlags);
    }
}

public sealed record ElevatedActionResult(bool Ok, string Code, string Detail = "", string Message = "");

public static class ConfiguratorLauncher
{
    public static (bool Ok, string Message) RunElevated(string arguments, int timeoutMs = 120_000)
    {
        var res = RunElevatedDetailed(arguments, timeoutMs);
        return (res.Ok, res.Message);
    }

    public static ElevatedActionResult RunElevatedDetailed(string arguments, int timeoutMs = 120_000)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "JamesDSP.Configurator.exe");
        if (!File.Exists(exe))
            return new ElevatedActionResult(false, "not_found", exe, $"Configurator not found: {exe}");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            if (proc == null)
                return new ElevatedActionResult(false, "start_failed", "", "Failed to start configurator");
            if (!proc.WaitForExit(timeoutMs))
            {
                string sec = (timeoutMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return new ElevatedActionResult(false, "timeout", sec, $"Configurator timed out (>{sec}s); refresh diagnostics later");
            }
            return proc.ExitCode == 0
                ? new ElevatedActionResult(true, "ok", "", "Operation completed")
                : new ElevatedActionResult(false, "exit_code", proc.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Configurator exit code: {proc.ExitCode}");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ElevatedActionResult(false, "cancelled", "", "Administrator elevation cancelled");
        }
        catch (Exception ex)
        {
            return new ElevatedActionResult(false, "error", ex.Message, ex.Message);
        }
    }

    public static string RunDiagnoseReadOnly()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "JamesDSP.Configurator.exe");
        if (!File.Exists(exe))
            return JsonSerializer.Serialize(new { error = "Configurator not found" });
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--diagnose",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return "{}";
            string outText = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(10000);
            return outText;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
