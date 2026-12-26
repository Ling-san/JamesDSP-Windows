using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace JamesDSP.Core;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public unsafe struct JamesDspIpcState
{
    public const uint ExpectedMagic = 0x4A445350u;
    public const uint ExpectedVersion = 1u;
    public const int LogRingSize = 4096;

    // Header & commands (GUI -> APO)
    public uint Magic;
    public uint Version;
    public int ConfigGeneration;
    public int ReloadLiveprogSeq;
    public int LiveprogFreeze;
    public int EelVarCmdSeq;
    public fixed byte EelVarName[64];
    public float EelVarValue;
    public uint Pad0;

    // Telemetry (APO -> GUI)
    public int Heartbeat;
    public uint Pad1;
    public long LastAudioTickMs;
    public int ActiveInstances;
    public uint SampleRate;
    public uint ChannelCount;
    public uint BlockSize;
    public uint MasterEnabled;
    public float InputPeakL;
    public float InputPeakR;
    public float OutputPeakL;
    public float OutputPeakR;
    public float InputRmsL;
    public float InputRmsR;
    public float OutputRmsL;
    public float OutputRmsR;
    public uint LastProcessUs;
    public int ConvolverChannels;
    public int ConvolverFrames;
    public int LiveprogStatus;
    public fixed byte LiveprogError[256];
    public fixed byte ActiveEndpointGuid[64];
    public int LogWriteSeq;
    public fixed byte LogRing[LogRingSize];
}

public sealed record TelemetrySnapshot(
    bool IsApoLive,
    int ActiveInstances,
    uint SampleRate,
    uint ChannelCount,
    uint BlockSize,
    bool MasterEnabled,
    float InputPeakL,
    float InputPeakR,
    float OutputPeakL,
    float OutputPeakR,
    float InputRmsL,
    float InputRmsR,
    float OutputRmsL,
    float OutputRmsR,
    uint LastProcessUs,
    int ConvolverChannels,
    int ConvolverFrames,
    int LiveprogStatus,
    string LiveprogError,
    string ActiveEndpointGuid,
    string LogTail,
    int Heartbeat = 0);

public static class JamesDspPaths
{
    public static string DataDirectory
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("JAMESDSP_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(env))
                return env.TrimEnd('\\', '/');
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(pd, "JamesDSP");
        }
    }

    public static string AudioConfPath => Path.Combine(DataDirectory, "audio.conf");
    public static string IpcFilePath => Path.Combine(DataDirectory, "ipc_state.bin");
    public static string ApoTraceLogPath => Path.Combine(DataDirectory, "apo_trace.log");
    public static string PresetsDirectory => Path.Combine(DataDirectory, "presets");
    public static string BackupsDirectory => Path.Combine(DataDirectory, "backups");
    public static string UserLocalDirectory
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("JAMESDSP_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(env))
                return env.TrimEnd('\\', '/');
            var lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(lad, "JamesDSP");
        }
    }
    public static string UpdateSettingsPath => Path.Combine(UserLocalDirectory, "update_settings.json");
    public static string UiSettingsPath => Path.Combine(UserLocalDirectory, "ui_settings.json");
    public static string UpdatesCacheDirectory => Path.Combine(UserLocalDirectory, "updates");
    public static string ProgramInstallDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "JamesDSP");
    public static string InstalledApoDllPath => Path.Combine(ProgramInstallDirectory, "JamesDSPAPO.dll");
}

public sealed class IpcBridge : IDisposable
{
    private FileStream? _stream;
    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _accessor;
    private bool _disposed;

    public bool IsOpen => _accessor != null;

    public bool OpenOrCreate()
    {
        if (_accessor != null) return true;
        try
        {
            var dir = JamesDspPaths.DataDirectory;
            Directory.CreateDirectory(dir);
            var size = Marshal.SizeOf<JamesDspIpcState>();

            _stream = new FileStream(
                JamesDspPaths.IpcFilePath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);

            if (_stream.Length < size)
                _stream.SetLength(size);

            _mmf = MemoryMappedFile.CreateFromFile(
                _stream,
                mapName: null,
                capacity: size,
                MemoryMappedFileAccess.ReadWrite,
                HandleInheritability.None,
                leaveOpen: true);

            _accessor = _mmf.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite);

            unsafe
            {
                byte* ptr = null;
                _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
                try
                {
                    var state = (JamesDspIpcState*)ptr;
                    if (state->Magic != JamesDspIpcState.ExpectedMagic || state->Version != JamesDspIpcState.ExpectedVersion)
                    {
                        new Span<byte>(ptr, size).Clear();
                        state->Magic = JamesDspIpcState.ExpectedMagic;
                        state->Version = JamesDspIpcState.ExpectedVersion;
                        state->MasterEnabled = 1;
                        state->ConvolverChannels = -1;
                        state->ConvolverFrames = -1;
                    }
                }
                finally
                {
                    _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
                }
            }
            return true;
        }
        catch
        {
            Dispose();
            return false;
        }
    }

    public void PublishConfig(DspConfigModel config, bool forceLiveprogReload = false)
    {
        config.SaveToFileAtomic(JamesDspPaths.AudioConfPath);
        if (!OpenOrCreate() || _accessor == null) return;
        unsafe
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var state = (JamesDspIpcState*)ptr;
                if (forceLiveprogReload)
                    Interlocked.Increment(ref state->ReloadLiveprogSeq);
                Interlocked.Increment(ref state->ConfigGeneration);
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    public void SetLiveprogFreeze(bool freeze)
    {
        if (!OpenOrCreate() || _accessor == null) return;
        unsafe
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var state = (JamesDspIpcState*)ptr;
                Interlocked.Exchange(ref state->LiveprogFreeze, freeze ? 1 : 0);
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    public void SetEelVariable(string name, float value)
    {
        if (string.IsNullOrWhiteSpace(name) || !OpenOrCreate() || _accessor == null) return;
        var bytes = Encoding.UTF8.GetBytes(name);
        unsafe
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var state = (JamesDspIpcState*)ptr;
                int len = Math.Min(bytes.Length, 63);
                for (int i = 0; i < len; i++) state->EelVarName[i] = bytes[i];
                state->EelVarName[len] = 0;
                state->EelVarValue = value;
                Interlocked.Increment(ref state->EelVarCmdSeq);
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    public TelemetrySnapshot ReadTelemetry()
    {
        if (!OpenOrCreate() || _accessor == null)
        {
            return new TelemetrySnapshot(false, 0, 48000, 2, 256, true, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, -1, 0, "", "", "");
        }

        unsafe
        {
            byte* ptr = null;
            _accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
            try
            {
                var s = (JamesDspIpcState*)ptr;
                long nowMs = Environment.TickCount64;
                bool live = s->ActiveInstances > 0 && s->LastAudioTickMs > 0 && (nowMs - s->LastAudioTickMs) < 1500;
                string err = ReadNullTerminatedUtf8(s->LiveprogError, 256);
                string ep = ReadNullTerminatedUtf8(s->ActiveEndpointGuid, 64);

                int writeSeq = s->LogWriteSeq;
                string logTail = "";
                if (writeSeq > 0)
                {
                    int take = Math.Min(writeSeq, 1024);
                    var logBuf = new byte[take];
                    int start = writeSeq - take;
                    for (int i = 0; i < take; i++)
                    {
                        logBuf[i] = s->LogRing[(start + i) % JamesDspIpcState.LogRingSize];
                    }
                    logTail = Encoding.UTF8.GetString(logBuf).Replace("\0", "");
                }

                return new TelemetrySnapshot(
                    live,
                    s->ActiveInstances,
                    s->SampleRate > 0 ? s->SampleRate : 48000,
                    s->ChannelCount > 0 ? s->ChannelCount : 2,
                    s->BlockSize > 0 ? s->BlockSize : 256,
                    s->MasterEnabled != 0,
                    s->InputPeakL,
                    s->InputPeakR,
                    s->OutputPeakL,
                    s->OutputPeakR,
                    s->InputRmsL,
                    s->InputRmsR,
                    s->OutputRmsL,
                    s->OutputRmsR,
                    s->LastProcessUs,
                    s->ConvolverChannels,
                    s->ConvolverFrames,
                    s->LiveprogStatus,
                    err,
                    ep,
                    logTail,
                    Volatile.Read(ref s->Heartbeat));
            }
            finally
            {
                _accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
    }

    private static unsafe string ReadNullTerminatedUtf8(byte* buf, int maxLen)
    {
        int len = 0;
        while (len < maxLen && buf[len] != 0) len++;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(buf, len);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _accessor?.Dispose();
        _mmf?.Dispose();
        _stream?.Dispose();
        _accessor = null;
        _mmf = null;
        _stream = null;
    }
}
