#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <sstream>
#include <string>
#include <vector>

#include "../common/DspConfig.h"
#include "../common/DspEngineWrapper.h"
#include "../common/IpcSharedState.h"

extern "C" {
#include <jdsp_header.h>
#include <JdspImpResToolbox.h>
#include <EELStdOutExtension.h>
#include <Effects/eel2/ns-eel-int.h>
#include <Effects/eel2/dr_wav.h>
}

static std::wstring utf8ToWideLocal(const char* utf8)
{
    if (!utf8 || !*utf8) return {};
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, nullptr, 0);
    if (n <= 1) return {};
    std::wstring out(static_cast<size_t>(n - 1), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, utf8, -1, out.data(), n - 1);
    return out;
}

static void copyStrToBuf(const std::string& src, char* dst, int dstSize)
{
    if (!dst || dstSize <= 0) return;
    if (src.empty())
    {
        dst[0] = '\0';
        return;
    }
    size_t n = src.size();
    if (n >= static_cast<size_t>(dstSize)) n = static_cast<size_t>(dstSize - 1);
    std::memcpy(dst, src.data(), n);
    dst[n] = '\0';
}

extern "C" {

__declspec(dllexport) int32_t __cdecl jdsp_ui_ipc_struct_size(void)
{
    return static_cast<int32_t>(sizeof(JamesDspIpcState));
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_compute_eq_response(
    const double* freqs15,
    double* gains15,
    int32_t interpolationMode,
    int32_t queryPts,
    double* dispFreq,
    float* outResponse)
{
    if (!freqs15 || !gains15 || !dispFreq || !outResponse || queryPts <= 0)
        return -1;
    return ComputeEqResponse(freqs15, gains15, interpolationMode, queryPts, dispFreq, outResponse);
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_compute_iir_response(
    int32_t sampleRate,
    int32_t filterOrder,
    const double* freqs15,
    double* gains15,
    int32_t queryPts,
    const double* dispFreq,
    float* outResponse)
{
    if (!freqs15 || !gains15 || !dispFreq || !outResponse || queryPts <= 0)
        return -1;
    std::vector<double> re(static_cast<size_t>(queryPts), 0.0);
    std::vector<double> im(static_cast<size_t>(queryPts), 0.0);
    ComputeIIREqualizerCplx(sampleRate, filterOrder, freqs15, gains15, queryPts, dispFreq, re.data(), im.data());
    ComputeIIREqualizerResponse(queryPts, re.data(), im.data(), outResponse);
    return 0;
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_compute_comp_response(
    const double* freqs7,
    const double* gains7,
    int32_t queryPts,
    const double* dispFreq,
    float* outResponse)
{
    if (!freqs7 || !gains7 || !dispFreq || !outResponse || queryPts <= 0)
        return -1;
    return ComputeCompResponse(7, freqs7, gains7, queryPts, dispFreq, outResponse);
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_inspect_ir(
    const char* utf8Path,
    int32_t targetSampleRate,
    int32_t convMode,
    const int32_t* advParams6,
    int32_t* outChannels,
    int32_t* outFrames)
{
    if (!utf8Path || !*utf8Path || !outChannels || !outFrames)
        return -1;
    *outChannels = -1;
    *outFrames = -1;

    int params[6] = { -80, -100, 0, 0, 0, 0 };
    if (advParams6)
    {
        for (int i = 0; i < 6; ++i) params[i] = advParams6[i];
    }
    int impInfo[2] = { -1, -1 };
    float* buf = ReadImpulseResponseToFloat(utf8Path, targetSampleRate > 0 ? targetSampleRate : 48000, impInfo, convMode, params);
    if (!buf || impInfo[0] <= 0 || impInfo[1] <= 0)
    {
        std::free(buf);
        return -2;
    }
    *outChannels = impInfo[0];
    *outFrames = impInfo[1];
    std::free(buf);
    return 0;
}

struct LiveprogLogAccum
{
    std::string text;
};

static void liveprogCaptureStdOut(const char* buf, void* userData)
{
    if (!buf || !userData) return;
    auto* acc = static_cast<LiveprogLogAccum*>(userData);
    if (acc->text.size() < 8192)
    {
        acc->text += buf;
        if (!acc->text.empty() && acc->text.back() != '\n')
            acc->text.push_back('\n');
    }
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_validate_liveprog(
    const char* eelCodeUtf8,
    int32_t sampleRate,
    char* errorBuf, int32_t errorBufSize,
    char* logBuf, int32_t logBufSize,
    char* varsBuf, int32_t varsBufSize)
{
    if (errorBuf && errorBufSize > 0) errorBuf[0] = '\0';
    if (logBuf && logBufSize > 0) logBuf[0] = '\0';
    if (varsBuf && varsBufSize > 0) varsBuf[0] = '\0';
    if (!eelCodeUtf8 || !*eelCodeUtf8)
    {
        copyStrToBuf("Empty script", errorBuf, errorBufSize);
        return 0;
    }

    jdsp::DspEngineWrapper::ensureGlobalInit();
    JamesDSPLib* lib = static_cast<JamesDSPLib*>(std::calloc(1, sizeof(JamesDSPLib)));
    if (!lib) return -99;

    float fs = (sampleRate > 0) ? static_cast<float>(sampleRate) : 48000.0f;
    JamesDSPInit(lib, 256, fs);
    LiveprogLogAccum acc;
    setStdOutHandler(&liveprogCaptureStdOut, &acc);

    std::string codeCopy(eelCodeUtf8);
    int32_t ret = LiveProgStringParser(lib, codeCopy.data());
    const char* vmErr = NSEEL_code_getcodeerror(lib->eel.vm);
    std::string errText;
    if (vmErr && *vmErr) errText = vmErr;
    else errText = checkErrorCode(ret);

    std::ostringstream vars;
    compileContext* ctx = reinterpret_cast<compileContext*>(lib->eel.vm);
    if (ctx)
    {
        bool first = true;
        for (int i = 0; i < ctx->varTable_numBlocks; ++i)
        {
            for (int j = 0; j < NSEEL_VARS_PER_BLOCK; ++j)
            {
                if (ctx->varTable_Names[i][j])
                {
                    if (!first) vars << '\n';
                    first = false;
                    char numBuf[64]{};
                    std::snprintf(numBuf, sizeof(numBuf), "%.6g", static_cast<double>(ctx->varTable_Values[i][j]));
                    vars << ctx->varTable_Names[i][j] << '=' << numBuf;
                }
            }
        }
    }

    setStdOutHandler(nullptr, nullptr);
    JamesDSPFree(lib);
    std::free(lib);

    copyStrToBuf(errText, errorBuf, errorBufSize);
    copyStrToBuf(acc.text, logBuf, logBufSize);
    copyStrToBuf(vars.str(), varsBuf, varsBufSize);
    return ret;
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_process_wav(
    const char* inputWavUtf8,
    const char* outputWavUtf8,
    const char* confUtf8)
{
    if (!inputWavUtf8 || !outputWavUtf8 || !confUtf8) return -1;
    std::wstring wIn = utf8ToWideLocal(inputWavUtf8);
    std::wstring wOut = utf8ToWideLocal(outputWavUtf8);
    if (wIn.empty() || wOut.empty()) return -2;

    unsigned int channels = 0;
    unsigned int sampleRate = 0;
    drwav_uint64 totalFrames = 0;
    float* pcm = drwav_open_file_and_read_pcm_frames_f32_w(wIn.c_str(), &channels, &sampleRate, &totalFrames, nullptr);
    if (!pcm || channels == 0 || sampleRate == 0 || totalFrames == 0)
    {
        std::free(pcm);
        return -3;
    }

    jdsp::DspConfig cfg = jdsp::DspConfig::fromConfString(confUtf8);
    jdsp::DspEngineWrapper engine;
    engine.initialize(static_cast<float>(sampleRate));
    engine.applyConfig(cfg, true, true);

    std::vector<float> outBuf(static_cast<size_t>(totalFrames) * channels, 0.0f);
    const uint32_t chunk = 512;
    for (drwav_uint64 offset = 0; offset < totalFrames; offset += chunk)
    {
        uint32_t count = static_cast<uint32_t>((totalFrames - offset < chunk) ? (totalFrames - offset) : chunk);
        engine.processInterleaved(
            pcm + offset * channels,
            outBuf.data() + offset * channels,
            count,
            channels,
            nullptr);
    }
    std::free(pcm);

    drwav wavOut{};
    drwav_data_format fmt{};
    fmt.container = drwav_container_riff;
    fmt.format = DR_WAVE_FORMAT_IEEE_FLOAT;
    fmt.channels = channels;
    fmt.sampleRate = sampleRate;
    fmt.bitsPerSample = 32;
    if (!drwav_init_file_write_w(&wavOut, wOut.c_str(), &fmt, nullptr))
        return -4;

    drwav_uint64 written = drwav_write_pcm_frames(&wavOut, totalFrames, outBuf.data());
    drwav_uninit(&wavOut);
    return (written == totalFrames) ? 0 : -5;
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_read_ir_waveform(
    const char* utf8Path,
    int32_t targetSampleRate,
    int32_t convMode,
    const int32_t* advParams6,
    int32_t maxPoints,
    float* outPeaks,
    int32_t* outChannels,
    int32_t* outFrames)
{
    if (!utf8Path || !*utf8Path || !outPeaks || !outChannels || !outFrames || maxPoints <= 0)
        return -1;
    *outChannels = -1;
    *outFrames = -1;

    int params[6] = { -80, -100, 0, 0, 0, 0 };
    if (advParams6)
    {
        for (int i = 0; i < 6; ++i) params[i] = advParams6[i];
    }
    int impInfo[2] = { -1, -1 };
    float* buf = ReadImpulseResponseToFloat(utf8Path, targetSampleRate > 0 ? targetSampleRate : 48000, impInfo, convMode, params);
    if (!buf || impInfo[0] <= 0 || impInfo[1] <= 0)
    {
        std::free(buf);
        return -2;
    }

    int channels = impInfo[0];
    int frames = impInfo[1];
    float globalMax = 1e-6f;
    for (int p = 0; p < maxPoints; ++p)
    {
        int start = static_cast<int>((static_cast<int64_t>(p) * frames) / maxPoints);
        int end = static_cast<int>((static_cast<int64_t>(p + 1) * frames) / maxPoints);
        if (end <= start) end = (start < frames) ? start + 1 : frames;
        float pk = 0.0f;
        for (int f = start; f < end; ++f)
        {
            for (int c = 0; c < channels; ++c)
            {
                float a = std::fabs(buf[static_cast<size_t>(f) * channels + c]);
                if (std::isfinite(a) && a > pk) pk = a;
            }
        }
        outPeaks[p] = pk;
        if (pk > globalMax) globalMax = pk;
    }
    for (int p = 0; p < maxPoints; ++p)
        outPeaks[p] /= globalMax;

    *outChannels = channels;
    *outFrames = frames;
    std::free(buf);
    return 0;
}

__declspec(dllexport) int32_t __cdecl jdsp_ui_run_benchmark(
    double* outC0_10,
    double* outC1_10)
{
    if (!outC0_10 || !outC1_10) return -1;
    jdsp::DspEngineWrapper::ensureGlobalInit();
    JamesDSP_Start_benchmark();
    JamesDSP_Save_benchmark(outC0_10, outC1_10);
    return 0;
}

} // extern "C"
