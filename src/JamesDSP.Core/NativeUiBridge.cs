using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace JamesDSP.Core;

public sealed record EelVariableItem(string Name, float Value);

public sealed record LiveprogValidationResult(int StatusCode, string ErrorMessage, string LogOutput, IReadOnlyList<EelVariableItem> Variables);

public sealed record IrInfoResult(bool Valid, int Channels, int Frames);

public static class NativeUiBridge
{
    private const string DllName = "libjamesdsp_ui.dll";

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_ipc_struct_size();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_compute_eq_response(
        [In] double[] freqs15,
        [In, Out] double[] gains15,
        int interpolationMode,
        int queryPts,
        [In] double[] dispFreq,
        [Out] float[] outResponse);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_compute_iir_response(
        int sampleRate,
        int filterOrder,
        [In] double[] freqs15,
        [In, Out] double[] gains15,
        int queryPts,
        [In] double[] dispFreq,
        [Out] float[] outResponse);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_compute_comp_response(
        [In] double[] freqs7,
        [In] double[] gains7,
        int queryPts,
        [In] double[] dispFreq,
        [Out] float[] outResponse);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_inspect_ir(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Path,
        int targetSampleRate,
        int convMode,
        [In] int[] advParams6,
        out int outChannels,
        out int outFrames);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_validate_liveprog(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string eelCodeUtf8,
        int sampleRate,
        [Out] byte[] errorBuf, int errorBufSize,
        [Out] byte[] logBuf, int logBufSize,
        [Out] byte[] varsBuf, int varsBufSize);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_process_wav(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string inputWavUtf8,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string outputWavUtf8,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string confUtf8);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_read_ir_waveform(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Path,
        int targetSampleRate,
        int convMode,
        [In] int[] advParams6,
        int maxPoints,
        [Out] float[] outPeaks,
        out int outChannels,
        out int outFrames);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jdsp_ui_run_benchmark(
        [Out] double[] outC0_10,
        [Out] double[] outC1_10);

    public static int GetIpcStructSize() => jdsp_ui_ipc_struct_size();

    public static float[] ComputeEqResponse(double[] freqs15, double[] gains15, int filterType, int interpolationMode, double[] displayFreqs, int sampleRate = 48000)
    {
        var outResp = new float[displayFreqs.Length];
        var gCopy = (double[])gains15.Clone();
        if (filterType == 0)
        {
            jdsp_ui_compute_eq_response(freqs15, gCopy, interpolationMode, displayFreqs.Length, displayFreqs, outResp);
        }
        else
        {
            // filterType 1..4 maps to orders 4, 6, 8, 10, 12 (fallback 4)
            int order = filterType switch { 1 => 4, 2 => 6, 3 => 8, 4 => 10, 5 => 12, _ => 4 };
            jdsp_ui_compute_iir_response(sampleRate, order, freqs15, gCopy, displayFreqs.Length, displayFreqs, outResp);
        }
        return outResp;
    }

    public static float[] ComputeCompanderResponse(double[] freqs7, double[] gains7, double[] displayFreqs)
    {
        var outResp = new float[displayFreqs.Length];
        jdsp_ui_compute_comp_response(freqs7, gains7, displayFreqs.Length, displayFreqs, outResp);
        return outResp;
    }

    public static IrInfoResult InspectIr(string path, int targetSampleRate, int convMode, int[] advParams6)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new IrInfoResult(false, -1, -1);
        int rc = jdsp_ui_inspect_ir(path, targetSampleRate, convMode, advParams6, out int ch, out int frames);
        return rc == 0 && ch > 0 && frames > 0 ? new IrInfoResult(true, ch, frames) : new IrInfoResult(false, -1, -1);
    }

    public static LiveprogValidationResult ValidateLiveprog(string eelCode, int sampleRate = 48000)
    {
        var err = new byte[512];
        var log = new byte[8192];
        var vars = new byte[8192];
        int rc = jdsp_ui_validate_liveprog(eelCode ?? "", sampleRate, err, err.Length, log, log.Length, vars, vars.Length);
        static string DecodeZ(byte[] buf)
        {
            int idx = Array.IndexOf(buf, (byte)0);
            return idx < 0 ? Encoding.UTF8.GetString(buf) : Encoding.UTF8.GetString(buf, 0, idx);
        }

        var varList = new List<EelVariableItem>();
        var rawVars = DecodeZ(vars);
        foreach (var line in rawVars.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string name = line[..eq];
            if (name is "spl0" or "spl1" or "srate") continue;
            if (float.TryParse(line[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
            {
                varList.Add(new EelVariableItem(name, v));
            }
        }
        return new LiveprogValidationResult(rc, DecodeZ(err), DecodeZ(log), varList);
    }

    public static int ProcessWav(string inputWavPath, string outputWavPath, DspConfigModel config)
    {
        return jdsp_ui_process_wav(inputWavPath, outputWavPath, config.ToConfString(includeExtended: true));
    }

    public static (bool Ok, float[] Peaks, int Channels, int Frames) ReadIrWaveform(
        string path, int targetSampleRate, int convMode, int[] advParams6, int maxPoints = 180)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || maxPoints <= 0)
            return (false, [], -1, -1);
        var peaks = new float[maxPoints];
        int rc = jdsp_ui_read_ir_waveform(path, targetSampleRate, convMode, advParams6, maxPoints, peaks, out int ch, out int frames);
        return rc == 0 && ch > 0 && frames > 0 ? (true, peaks, ch, frames) : (false, [], -1, -1);
    }

    public static (bool Ok, double[] C0, double[] C1) RunBenchmark()
    {
        var c0 = new double[10];
        var c1 = new double[10];
        int rc = jdsp_ui_run_benchmark(c0, c1);
        return (rc == 0, c0, c1);
    }
}
