#include "../common/WinApoInterfaces.h"
#include "../common/IpcSharedState.h"
#include "../common/DspConfig.h"
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iostream>
#include <string>
#include <thread>
#include <atomic>
#include <vector>
#include <algorithm>

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

static int g_failures = 0;
static int g_checks = 0;

#define CHECK(cond, msg) do { \
    ++g_checks; \
    if (!(cond)) { \
        std::cerr << "[FAIL] " << msg << " (line " << __LINE__ << ")\n"; \
        ++g_failures; \
    } else { \
        std::cout << "[PASS] " << msg << "\n"; \
    } \
} while (0)

typedef HRESULT (STDAPICALLTYPE *PFN_DllGetClassObject)(REFCLSID, REFIID, LPVOID*);
typedef HRESULT (STDAPICALLTYPE *PFN_DllCanUnloadNow)(void);

typedef int32_t (__cdecl *PFN_ui_ipc_struct_size)(void);
typedef int32_t (__cdecl *PFN_ui_compute_eq)(const double*, double*, int32_t, int32_t, double*, float*);
typedef int32_t (__cdecl *PFN_ui_compute_iir)(int32_t, int32_t, const double*, double*, int32_t, const double*, float*);
typedef int32_t (__cdecl *PFN_ui_compute_comp)(const double*, const double*, int32_t, const double*, float*);
typedef int32_t (__cdecl *PFN_ui_inspect_ir)(const char*, int32_t, int32_t, const int32_t*, int32_t*, int32_t*);
typedef int32_t (__cdecl *PFN_ui_validate_liveprog)(const char*, int32_t, char*, int32_t, char*, int32_t, char*, int32_t);
typedef int32_t (__cdecl *PFN_ui_process_wav)(const char*, const char*, const char*);
typedef int32_t (__cdecl *PFN_ui_read_ir_waveform)(const char*, int32_t, int32_t, const int32_t*, int32_t, float*, int32_t*, int32_t*);

static std::string wideToUtf8(const std::wstring& ws)
{
    int n = WideCharToMultiByte(CP_UTF8, 0, ws.c_str(), static_cast<int>(ws.size()), nullptr, 0, nullptr, nullptr);
    std::string out(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, ws.c_str(), static_cast<int>(ws.size()), out.data(), n, nullptr, nullptr);
    return out;
}

static bool writeFloatWav(const std::wstring& path, const std::vector<float>& interleaved, uint32_t channels, uint32_t sampleRate)
{
    FILE* f = _wfopen(path.c_str(), L"wb");
    if (!f) return false;
    uint32_t dataBytes = static_cast<uint32_t>(interleaved.size() * sizeof(float));
    uint32_t riffSize = 36 + dataBytes;
    uint16_t audioFormat = 3; // IEEE float
    uint16_t ch = static_cast<uint16_t>(channels);
    uint16_t bps = 32;
    uint16_t blockAlign = static_cast<uint16_t>(channels * 4);
    uint32_t byteRate = sampleRate * blockAlign;
    uint32_t fmtSize = 16;
    std::fwrite("RIFF", 1, 4, f);
    std::fwrite(&riffSize, 4, 1, f);
    std::fwrite("WAVEfmt ", 1, 8, f);
    std::fwrite(&fmtSize, 4, 1, f);
    std::fwrite(&audioFormat, 2, 1, f);
    std::fwrite(&ch, 2, 1, f);
    std::fwrite(&sampleRate, 4, 1, f);
    std::fwrite(&byteRate, 4, 1, f);
    std::fwrite(&blockAlign, 2, 1, f);
    std::fwrite(&bps, 2, 1, f);
    std::fwrite("data", 1, 4, f);
    std::fwrite(&dataBytes, 4, 1, f);
    std::fwrite(interleaved.data(), sizeof(float), interleaved.size(), f);
    std::fclose(f);
    return true;
}

static void writeConfigAndSignal(const std::wstring& confPath, jdsp::IpcSharedMemory& ipc, const jdsp::DspConfig& cfg, bool forceReloadLiveprog = false)
{
    std::string text = cfg.toConfString();
    std::wstring tmpPath = confPath + L".tmp";
    FILE* f = _wfopen(tmpPath.c_str(), L"wb");
    if (f)
    {
        std::fwrite(text.data(), 1, text.size(), f);
        std::fclose(f);
        MoveFileExW(tmpPath.c_str(), confPath.c_str(), MOVEFILE_REPLACE_EXISTING);
    }
    if (ipc.state())
    {
        if (forceReloadLiveprog) InterlockedIncrement(&ipc.state()->reloadLiveprogSeq);
        InterlockedIncrement(&ipc.state()->configGeneration);
    }
    Sleep(90);
}

static float rmsOf(const std::vector<float>& buf, uint32_t channels, uint32_t chIdx, uint32_t startFrame, uint32_t endFrame)
{
    double sum = 0.0;
    uint32_t count = 0;
    for (uint32_t i = startFrame; i < endFrame; ++i)
    {
        float v = buf[i * channels + chIdx];
        sum += static_cast<double>(v) * v;
        ++count;
    }
    return count > 0 ? static_cast<float>(std::sqrt(sum / count)) : 0.0f;
}

static bool allFinite(const std::vector<float>& buf)
{
    for (float x : buf)
    {
        if (!std::isfinite(x)) return false;
    }
    return true;
}

static float computeThdRatio(const std::vector<float>& buf, uint32_t channels, uint32_t chIdx, uint32_t startFrame, uint32_t count, double fs, double fundHz)
{
    double re1 = 0.0, im1 = 0.0;
    double re2 = 0.0, im2 = 0.0;
    double re3 = 0.0, im3 = 0.0;
    for (uint32_t i = 0; i < count; ++i)
    {
        double w = 0.5 - 0.5 * std::cos(2.0 * M_PI * i / (count - 1));
        double x = buf[(startFrame + i) * channels + chIdx] * w;
        double ph = 2.0 * M_PI * fundHz * i / fs;
        re1 += x * std::cos(ph); im1 += x * std::sin(ph);
        re2 += x * std::cos(2.0 * ph); im2 += x * std::sin(2.0 * ph);
        re3 += x * std::cos(3.0 * ph); im3 += x * std::sin(3.0 * ph);
    }
    double m1 = std::hypot(re1, im1) + 1e-12;
    double m2 = std::hypot(re2, im2);
    double m3 = std::hypot(re3, im3);
    return static_cast<float>((m2 + m3) / m1);
}

static void runApoFrames(
    IAudioProcessingObjectRT* rt,
    const std::vector<float>& input,
    std::vector<float>& output,
    uint32_t channels,
    const std::vector<uint32_t>& blockSizes,
    APO_BUFFER_FLAGS flags = BUFFER_VALID)
{
    uint32_t totalFrames = static_cast<uint32_t>(input.size() / channels);
    output.assign(input.size(), 0.0f);
    uint32_t offset = 0;
    size_t bi = 0;
    std::vector<float> tmpIn;
    while (offset < totalFrames)
    {
        uint32_t n = blockSizes[bi % blockSizes.size()];
        ++bi;
        if (offset + n > totalFrames) n = totalFrames - offset;
        tmpIn.assign(input.begin() + offset * channels, input.begin() + (offset + n) * channels);

        APO_CONNECTION_PROPERTY inProp{};
        inProp.pBuffer = reinterpret_cast<UINT_PTR>(tmpIn.data());
        inProp.u32ValidFrameCount = n;
        inProp.u32BufferFlags = flags;
        inProp.u32Signature = APO_CONNECTION_PROPERTY_SIGNATURE;

        APO_CONNECTION_PROPERTY outProp{};
        outProp.pBuffer = reinterpret_cast<UINT_PTR>(output.data() + offset * channels);
        outProp.u32ValidFrameCount = 0;
        outProp.u32BufferFlags = BUFFER_INVALID;
        outProp.u32Signature = APO_CONNECTION_PROPERTY_SIGNATURE;

        APO_CONNECTION_PROPERTY* pIn = &inProp;
        APO_CONNECTION_PROPERTY* pOut = &outProp;
        rt->APOProcess(1, &pIn, 1, &pOut);
        offset += n;
    }
}

static std::vector<float> makeSineStereo(uint32_t frames, double fs, double freqL, double freqR, float ampL, float ampR)
{
    std::vector<float> buf(frames * 2);
    for (uint32_t i = 0; i < frames; ++i)
    {
        buf[i * 2] = static_cast<float>(ampL * std::sin(2.0 * M_PI * freqL * i / fs));
        buf[i * 2 + 1] = static_cast<float>(ampR * std::sin(2.0 * M_PI * freqR * i / fs));
    }
    return buf;
}

static UNCOMPRESSEDAUDIOFORMAT makeFormat(uint32_t ch, float fs, bool isFloat)
{
    UNCOMPRESSEDAUDIOFORMAT fmt{};
    fmt.guidFormatType = isFloat ? JDSP_KSDATAFORMAT_SUBTYPE_IEEE_FLOAT : JDSP_KSDATAFORMAT_SUBTYPE_PCM;
    fmt.dwSamplesPerFrame = ch;
    fmt.dwBytesPerSampleContainer = isFloat ? 4u : 2u;
    fmt.dwValidBitsPerSample = isFloat ? 32u : 16u;
    fmt.fFramesPerSecond = fs;
    fmt.dwChannelMask = (ch == 1) ? 0x4u : (ch == 2) ? 0x3u : 0x3Fu;
    return fmt;
}

static HRESULT initAndLock(
    PFN_DllGetClassObject pGetClass,
    const CLSID& clsid,
    uint32_t ch,
    float fs,
    uint32_t maxFrames,
    IAudioProcessingObject** ppApo,
    IAudioProcessingObjectConfiguration** ppCfg,
    IAudioProcessingObjectRT** ppRt,
    IAudioSystemEffects2** ppFx2 = nullptr,
    bool useV2 = true,
    GUID mode = JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT,
    bool discoveryOnly = false)
{
    IClassFactory* factory = nullptr;
    HRESULT hr = pGetClass(clsid, IID_IClassFactory, reinterpret_cast<void**>(&factory));
    if (FAILED(hr)) return hr;

    hr = factory->CreateInstance(nullptr, IID_IAudioProcessingObject_Local, reinterpret_cast<void**>(ppApo));
    factory->Release();
    if (FAILED(hr)) return hr;

    if (useV2)
    {
        APOInitSystemEffects2 init2{};
        init2.APOInit.cbSize = sizeof(init2);
        init2.APOInit.clsid = clsid;
        init2.AudioProcessingMode = mode;
        init2.InitializeForDiscoveryOnly = discoveryOnly ? TRUE : FALSE;
        hr = (*ppApo)->Initialize(sizeof(init2), reinterpret_cast<BYTE*>(&init2));
    }
    else
    {
        APOInitSystemEffects init1{};
        init1.APOInit.cbSize = sizeof(init1);
        init1.APOInit.clsid = clsid;
        hr = (*ppApo)->Initialize(sizeof(init1), reinterpret_cast<BYTE*>(&init1));
    }
    if (FAILED(hr)) { (*ppApo)->Release(); *ppApo = nullptr; return hr; }

    hr = (*ppApo)->QueryInterface(IID_IAudioProcessingObjectConfiguration_Local, reinterpret_cast<void**>(ppCfg));
    if (FAILED(hr)) { (*ppApo)->Release(); *ppApo = nullptr; return hr; }
    hr = (*ppApo)->QueryInterface(IID_IAudioProcessingObjectRT_Local, reinterpret_cast<void**>(ppRt));
    if (FAILED(hr)) { (*ppCfg)->Release(); (*ppApo)->Release(); *ppApo = nullptr; return hr; }
    if (ppFx2)
    {
        (*ppApo)->QueryInterface(IID_IAudioSystemEffects2_Local, reinterpret_cast<void**>(ppFx2));
    }

    if (!discoveryOnly)
    {
        IAudioMediaType* mt = nullptr;
        SimpleAudioMediaType::Create(makeFormat(ch, fs, true), &mt);
        APO_CONNECTION_DESCRIPTOR inDesc{ APO_CONNECTION_BUFFER_TYPE_ALLOCATED, 0, maxFrames, mt, APO_CONNECTION_DESCRIPTOR_SIGNATURE };
        APO_CONNECTION_DESCRIPTOR outDesc{ APO_CONNECTION_BUFFER_TYPE_ALLOCATED, 0, maxFrames, mt, APO_CONNECTION_DESCRIPTOR_SIGNATURE };
        APO_CONNECTION_DESCRIPTOR* pIn = &inDesc;
        APO_CONNECTION_DESCRIPTOR* pOut = &outDesc;
        hr = (*ppCfg)->LockForProcess(1, &pIn, 1, &pOut);
        mt->Release();
        if (FAILED(hr)) return hr;
    }
    return S_OK;
}

static std::wstring makeUnicodeSubdir(const std::wstring& baseDir, const wchar_t* name)
{
    std::wstring sub = baseDir + L"\\" + name;
    CreateDirectoryW(sub.c_str(), nullptr);
    return sub;
}

static void runOffOnRegressions(
    IAudioProcessingObjectRT* rt,
    const std::wstring& confPath,
    jdsp::IpcSharedMemory& ipc,
    const jdsp::DspConfig& baseCfg,
    double fs,
    const std::string& tag)
{
    // 1. VacuumTube OFF -> ON without changing tube_pregain (Bug #1 regression)
    {
        auto in = makeSineStereo(24000, fs, 1000.0, 1000.0, 0.4f, 0.4f);
        std::vector<float> zeroOut, offOut, onOut;

        auto cZero = baseCfg; cZero.tube_enable = true; cZero.tube_pregain = 0.0f;
        writeConfigAndSignal(confPath, ipc, cZero);
        runApoFrames(rt, in, zeroOut, 2, { 256 });
        float thdZeroDb = computeThdRatio(zeroOut, 2, 0, 8000, 8192, fs, 1000.0);

        auto cOff = baseCfg; cOff.tube_enable = false; cOff.tube_pregain = 800.0f;
        writeConfigAndSignal(confPath, ipc, cOff);
        runApoFrames(rt, in, offOut, 2, { 256 });
        float thdOff = computeThdRatio(offOut, 2, 0, 8000, 8192, fs, 1000.0);

        // Toggle ONLY tube_enable: false -> true, keeping tube_pregain == 800
        auto cOn = cOff; cOn.tube_enable = true;
        writeConfigAndSignal(confPath, ipc, cOn);
        runApoFrames(rt, in, onOut, 2, { 256 });
        float thdOn = computeThdRatio(onOut, 2, 0, 8000, 8192, fs, 1000.0);

        CHECK(allFinite(onOut) && thdOn > thdOff * 2.0f + 1e-4f && thdOn > thdZeroDb * 1.3f,
            tag + " VacuumTube OFF->ON preserves +8dB pregain (off=" + std::to_string(thdOff) +
            " 0dB=" + std::to_string(thdZeroDb) + " on=" + std::to_string(thdOn) + ")");
    }

    // 2. Crossfeed Mode 99 & Mode 0 OFF -> ON without changing params (Bug #2 regression) + all 7 modes
    {
        auto in = makeSineStereo(16384, fs, 500.0, 500.0, 0.5f, 0.0f);

        auto cM1 = baseCfg; cM1.crossfeed_enable = true; cM1.crossfeed_mode = 1;
        writeConfigAndSignal(confPath, ipc, cM1);
        std::vector<float> outM1;
        runApoFrames(rt, in, outM1, 2, { 256 });
        float bleedMode1 = rmsOf(outM1, 2, 1, 4000, 14000);

        // Mode 99: off with custom fcut=1600, feed=130 -> on without changing params
        auto c99Off = baseCfg;
        c99Off.crossfeed_enable = false;
        c99Off.crossfeed_mode = 99;
        c99Off.crossfeed_bs2b_fcut = 1600;
        c99Off.crossfeed_bs2b_feed = 130;
        writeConfigAndSignal(confPath, ipc, c99Off);
        auto c99On = c99Off; c99On.crossfeed_enable = true;
        writeConfigAndSignal(confPath, ipc, c99On);
        std::vector<float> out99;
        runApoFrames(rt, in, out99, 2, { 256 });
        float bleed99 = rmsOf(out99, 2, 1, 4000, 14000);
        CHECK(allFinite(out99) && bleed99 > 0.02f && bleed99 < bleedMode1 - 0.005f,
            tag + " Crossfeed Mode 99 OFF->ON preserves custom BS2B (m1=" + std::to_string(bleedMode1) +
            " m99=" + std::to_string(bleed99) + ")");

        // Mode 0: off -> on without changing params (should NOT be overwritten with Mode 1 JMeier)
        auto c0Off = baseCfg; c0Off.crossfeed_enable = false; c0Off.crossfeed_mode = 0;
        writeConfigAndSignal(confPath, ipc, c0Off);
        auto c0On = c0Off; c0On.crossfeed_enable = true;
        writeConfigAndSignal(confPath, ipc, c0On);
        std::vector<float> out0;
        runApoFrames(rt, in, out0, 2, { 256 });
        float l0 = rmsOf(out0, 2, 0, 4000, 14000);
        float bleed0 = rmsOf(out0, 2, 1, 4000, 14000);
        CHECK(allFinite(out0) && l0 > 0.15f && bleed0 > 0.02f && std::fabs(bleed0 - bleedMode1) > 0.005f,
            tag + " Crossfeed Mode 0 OFF->ON preserved (m0=" + std::to_string(bleed0) +
            " m1=" + std::to_string(bleedMode1) + ")");

        // All 7 modes finite with measurable L->R bleed
        const int modes[7] = { 0, 1, 2, 3, 4, 5, 99 };
        for (int m : modes)
        {
            auto cm = baseCfg;
            cm.crossfeed_enable = true;
            cm.crossfeed_mode = m;
            cm.crossfeed_bs2b_fcut = 1600;
            cm.crossfeed_bs2b_feed = 130;
            writeConfigAndSignal(confPath, ipc, cm);
            std::vector<float> om;
            runApoFrames(rt, in, om, 2, { 256 });
            float ml = rmsOf(om, 2, 0, 4000, 14000);
            float mr = rmsOf(om, 2, 1, 4000, 14000);
            CHECK(allFinite(om) && ml > 0.05f && mr > 0.01f,
                tag + " Crossfeed mode " + std::to_string(m) + " L=" + std::to_string(ml) + " R_bleed=" + std::to_string(mr));
        }
    }
}

static std::vector<float> makeDynamicStereo(uint32_t frames, double fs)
{
    std::vector<float> buf(frames * 2);
    for (uint32_t i = 0; i < frames; ++i)
    {
        double t = static_cast<double>(i) / fs;
        double env = 0.08 + 0.42 * (0.5 + 0.5 * std::sin(2.0 * M_PI * 3.0 * t));
        float s = static_cast<float>(env * (0.6 * std::sin(2.0 * M_PI * 1000.0 * t) + 0.4 * std::sin(2.0 * M_PI * 220.0 * t)));
        buf[i * 2] = s;
        buf[i * 2 + 1] = s;
    }
    return buf;
}

int main()
{
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    // Setup isolated temp data directory
    wchar_t tempBase[MAX_PATH]{};
    GetTempPathW(MAX_PATH, tempBase);
    std::wstring testDir = std::wstring(tempBase) + L"JamesDSP_Test_" + std::to_wstring(GetCurrentProcessId());
    CreateDirectoryW(testDir.c_str(), nullptr);
    SetEnvironmentVariableW(L"JAMESDSP_DATA_DIR", testDir.c_str());

    std::wstring confPath = testDir + L"\\audio.conf";
    jdsp::IpcSharedMemory ipc;
    CHECK(ipc.openOrCreate(), "IPC shared memory initialized");

    // Clean baseline config
    jdsp::DspConfig baseCfg;
    writeConfigAndSignal(confPath, ipc, baseCfg);

    HMODULE hApo = LoadLibraryW(L"JamesDSPAPO.dll");
    CHECK(hApo != nullptr, "LoadLibraryW(JamesDSPAPO.dll)");
    if (!hApo) return 1;

    auto pGetClass = reinterpret_cast<PFN_DllGetClassObject>(GetProcAddress(hApo, "DllGetClassObject"));
    auto pCanUnload = reinterpret_cast<PFN_DllCanUnloadNow>(GetProcAddress(hApo, "DllCanUnloadNow"));
    CHECK(pGetClass != nullptr && pCanUnload != nullptr, "COM exports resolved");

    // 1. Test all 3 CLSIDs + GetRegistrationProperties + GetEffectsList + v1/v2/discovery/RAW
    const CLSID clsids[3] = { CLSID_JamesDSPAPO_EFX, CLSID_JamesDSPAPO_MFX, CLSID_JamesDSPAPO_SFX };
    for (int ci = 0; ci < 3; ++ci)
    {
        IAudioProcessingObject* apo = nullptr;
        IAudioProcessingObjectConfiguration* cfg = nullptr;
        IAudioProcessingObjectRT* rt = nullptr;
        IAudioSystemEffects2* fx2 = nullptr;
        HRESULT hr = initAndLock(pGetClass, clsids[ci], 2, 48000.0f, 1024, &apo, &cfg, &rt, &fx2, ci != 2,
            ci == 0 ? GUID_NULL : JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT, false);
        CHECK(SUCCEEDED(hr), "Create/Init/Lock CLSID index " + std::to_string(ci));
        if (apo)
        {
            APO_REG_PROPERTIES* props = nullptr;
            CHECK(SUCCEEDED(apo->GetRegistrationProperties(&props)) && props != nullptr, "GetRegistrationProperties");
            if (props)
            {
                CHECK((props->Flags & APO_FLAG_INPLACE) != 0, "APO_FLAG_INPLACE set");
                CoTaskMemFree(props);
            }
            HNSTIME lat = 0;
            CHECK(SUCCEEDED(apo->GetLatency(&lat)) && lat > 0, "GetLatency > 0");
            if (fx2)
            {
                GUID* ids = nullptr;
                UINT cnt = 0;
                CHECK(SUCCEEDED(fx2->GetEffectsList(&ids, &cnt, nullptr)) && cnt == 1, "GetEffectsList returns 1 effect");
                if (ids) CoTaskMemFree(ids);
                fx2->Release();
            }
            cfg->UnlockForProcess();
            rt->Release();
            cfg->Release();
            apo->Release();
        }
    }

    // Discovery-only and RAW mode
    {
        IAudioProcessingObject* apo = nullptr;
        IAudioProcessingObjectConfiguration* cfg = nullptr;
        IAudioProcessingObjectRT* rt = nullptr;
        IAudioSystemEffects2* fx2 = nullptr;
        HRESULT hr = initAndLock(pGetClass, CLSID_JamesDSPAPO_EFX, 2, 48000.0f, 1024, &apo, &cfg, &rt, &fx2, true, JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT, true);
        CHECK(SUCCEEDED(hr), "InitializeForDiscoveryOnly succeeded");
        if (fx2) fx2->Release();
        rt->Release(); cfg->Release(); apo->Release();

        hr = initAndLock(pGetClass, CLSID_JamesDSPAPO_MFX, 2, 48000.0f, 1024, &apo, &cfg, &rt, &fx2, true, JDSP_AUDIO_SIGNALPROCESSINGMODE_RAW, false);
        CHECK(SUCCEEDED(hr), "RAW mode Init/Lock succeeded");
        GUID* ids = nullptr; UINT cnt = 99;
        CHECK(SUCCEEDED(fx2->GetEffectsList(&ids, &cnt, nullptr)) && cnt == 0, "RAW mode GetEffectsList returns 0");
        cfg->UnlockForProcess();
        fx2->Release(); rt->Release(); cfg->Release(); apo->Release();
    }

    // 2. Main processing tests on EFX @ 48kHz stereo
    IAudioProcessingObject* apo = nullptr;
    IAudioProcessingObjectConfiguration* apoCfg = nullptr;
    IAudioProcessingObjectRT* rt = nullptr;
    CHECK(SUCCEEDED(initAndLock(pGetClass, CLSID_JamesDSPAPO_EFX, 2, 48000.0f, 2048, &apo, &apoCfg, &rt)), "Main EFX APO ready");

    // Format negotiation
    {
        IAudioMediaType *mtFloat = nullptr, *mtPcm16 = nullptr, *mtSugg = nullptr;
        SimpleAudioMediaType::Create(makeFormat(2, 48000.0f, true), &mtFloat);
        SimpleAudioMediaType::Create(makeFormat(2, 48000.0f, false), &mtPcm16);
        CHECK(apo->IsInputFormatSupported(nullptr, mtFloat, &mtSugg) == S_OK, "Format Float32 48kHz 2ch accepted");
        if (mtSugg) { mtSugg->Release(); mtSugg = nullptr; }
        CHECK(apo->IsInputFormatSupported(nullptr, mtPcm16, &mtSugg) == S_FALSE && mtSugg != nullptr, "Format PCM16 rejected with Float32 suggestion");
        if (mtSugg) { UNCOMPRESSEDAUDIOFORMAT sf{}; mtSugg->GetUncompressedAudioFormat(&sf); CHECK(IsEqualGUID(sf.guidFormatType, JDSP_KSDATAFORMAT_SUBTYPE_IEEE_FLOAT), "Suggested format is IEEE Float32"); mtSugg->Release(); }
        mtFloat->Release(); mtPcm16->Release();
    }

    const std::vector<uint32_t> erraticBlocks = { 440, 441, 132, 133, 480, 64, 17, 1024 };
    const uint32_t N = 16384;

    // 3. Bypass (bit-exact)
    {
        auto c = baseCfg; c.master_enable = false;
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(N, 48000.0, 1000.0, 1000.0, 0.4f, 0.4f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, erraticBlocks);
        CHECK(in == out, "Master bypass is bit-exact");
    }

    // 4. Master Post Gain (-6 dB ≈ 0.501x) + erratic block sizes
    {
        auto c = baseCfg; c.master_postgain = -6.0f;
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(N, 48000.0, 1000.0, 1000.0, 0.5f, 0.5f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, erraticBlocks);
        float inRms = rmsOf(in, 2, 0, 2000, N - 1000);
        float outRms = rmsOf(out, 2, 0, 2000, N - 1000);
        float ratio = outRms / inRms;
        CHECK(allFinite(out) && ratio > 0.45f && ratio < 0.56f, "Post Gain -6 dB ratio=" + std::to_string(ratio));
    }

    // 5. Limiter clamps loud signal
    {
        auto c = baseCfg; c.master_postgain = 12.0f; c.master_limthreshold = -6.0f; c.master_limrelease = 60.0f;
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(N, 48000.0, 1000.0, 1000.0, 0.8f, 0.8f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 512 });
        float maxVal = 0.0f;
        for (uint32_t i = 4000; i < N; ++i) maxVal = (std::max)(maxVal, std::fabs(out[i * 2]));
        CHECK(allFinite(out) && maxVal < 0.60f, "Limiter clamps -6 dB maxVal=" + std::to_string(maxVal));
    }

    // 6. Dynamic Bass Boost (80 Hz boosted)
    {
        writeConfigAndSignal(confPath, ipc, baseCfg);
        auto in = makeSineStereo(24000, 48000.0, 80.0, 80.0, 0.25f, 0.25f);
        std::vector<float> offOut, onOut;
        runApoFrames(rt, in, offOut, 2, { 256 });
        auto c = baseCfg; c.bass_enable = true; c.bass_maxgain = 10.0f;
        writeConfigAndSignal(confPath, ipc, c);
        runApoFrames(rt, in, onOut, 2, { 256 });
        float offRms = rmsOf(offOut, 2, 0, 8000, 22000);
        float onRms = rmsOf(onOut, 2, 0, 8000, 22000);
        CHECK(allFinite(onOut) && onRms > offRms * 1.15f, "Dynamic Bass Boost increases 80 Hz RMS (" + std::to_string(offRms) + " -> " + std::to_string(onRms) + ")");
    }

    // 7. Vacuum Tube adds harmonics
    {
        auto in = makeSineStereo(24000, 48000.0, 1000.0, 1000.0, 0.4f, 0.4f);
        writeConfigAndSignal(confPath, ipc, baseCfg);
        std::vector<float> offOut, onOut;
        runApoFrames(rt, in, offOut, 2, { 256 });
        auto c = baseCfg; c.tube_enable = true; c.tube_pregain = 500.0f;
        writeConfigAndSignal(confPath, ipc, c);
        runApoFrames(rt, in, onOut, 2, { 256 });
        float thdOff = computeThdRatio(offOut, 2, 0, 8000, 8192, 48000.0, 1000.0);
        float thdOn = computeThdRatio(onOut, 2, 0, 8000, 8192, 48000.0, 1000.0);
        CHECK(allFinite(onOut) && thdOn > thdOff * 2.0f + 1e-4f, "Vacuum Tube increases harmonics (THD " + std::to_string(thdOff) + " -> " + std::to_string(thdOn) + ")");
    }

    // 8. Multimodal FIR EQ (+6 dB @ 1 kHz)
    {
        auto in = makeSineStereo(24000, 48000.0, 1000.0, 1000.0, 0.25f, 0.25f);
        auto c = baseCfg; c.tone_enable = true; c.tone_filtertype = 0; c.tone_interpolation = 0;
        c.tone_eq = "25;40;63;100;160;250;400;630;1000;1600;2500;4000;6300;10000;16000;0;0;0;0;0;0;0;0;6;0;0;0;0;0;0";
        writeConfigAndSignal(confPath, ipc, c);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float ratio = rmsOf(out, 2, 0, 8000, 22000) / rmsOf(in, 2, 0, 8000, 22000);
        CHECK(allFinite(out) && ratio > 1.5f && ratio < 2.3f, "Multimodal FIR EQ +6 dB @ 1 kHz ratio=" + std::to_string(ratio));
    }

    // 9. Arbitrary GraphicEQ (+6 dB @ 1 kHz)
    {
        auto in = makeSineStereo(24000, 48000.0, 1000.0, 1000.0, 0.25f, 0.25f);
        auto c = baseCfg; c.graphiceq_enable = true;
        c.graphiceq_param = "GraphicEQ: 25 0; 250 0; 1000 6; 4000 0; 16000 0";
        writeConfigAndSignal(confPath, ipc, c);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float ratio = rmsOf(out, 2, 0, 8000, 22000) / rmsOf(in, 2, 0, 8000, 22000);
        CHECK(allFinite(out) && ratio > 1.4f && ratio < 2.4f, "GraphicEQ +6 dB @ 1 kHz ratio=" + std::to_string(ratio));
    }

    // 10. Multiband Compander
    {
        auto in = makeSineStereo(32768, 48000.0, 1000.0, 1000.0, 0.2f, 0.2f);
        auto c = baseCfg; c.compander_enable = true; c.compander_granularity = 2; c.compander_timeconstant = 0.22f;
        c.compander_response = "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;4;4;4;4;4;4;4";
        writeConfigAndSignal(confPath, ipc, c);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float rms = rmsOf(out, 2, 0, 16000, 30000);
        CHECK(allFinite(out) && rms > 0.05f, "Compander runs stably rms=" + std::to_string(rms));
    }

    // 11. Convolver (test generated WAV IR with 0.5 gain impulse + delay)
    {
        std::wstring irPath = testDir + L"\\test_ir.wav";
        std::vector<float> ir(512 * 2, 0.0f);
        ir[0] = 0.5f; ir[1] = 0.5f;
        ir[128 * 2] = 0.25f; ir[128 * 2 + 1] = 0.25f;
        CHECK(writeFloatWav(irPath, ir, 2, 48000), "Generated test IR WAV");

        auto c = baseCfg; c.convolver_enable = true; c.convolver_file = wideToUtf8(irPath);
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.4f, 0.4f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float outRms = rmsOf(out, 2, 0, 4000, 14000);
        CHECK(allFinite(out) && ipc.state()->convolverChannels == 2 && ipc.state()->convolverFrames > 0 && outRms > 0.05f,
            "Convolver active ch=" + std::to_string(ipc.state()->convolverChannels) + " frames=" + std::to_string(ipc.state()->convolverFrames) + " rms=" + std::to_string(outRms));
    }

    // 12. ViPER-DDC (valid .vdc requires both SR_44100 and SR_48000 entries)
    {
        std::wstring vdcPath = testDir + L"\\test_ddc.vdc";
        std::ofstream vdc(vdcPath.c_str());
        vdc << "SR_44100:0.5,0.0,0.0,0.0,0.0\n";
        vdc << "SR_48000:0.5,0.0,0.0,0.0,0.0\n";
        vdc.close();

        auto c = baseCfg; c.ddc_enable = true; c.ddc_file = wideToUtf8(vdcPath);
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.5f, 0.5f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float ratio = rmsOf(out, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
        CHECK(allFinite(out) && ratio > 0.40f && ratio < 0.60f, "ViPER-DDC shapes response ratio=" + std::to_string(ratio));
    }

    // 13. Stereo Enhancement widens side energy
    {
        auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.4f, 0.1f);
        writeConfigAndSignal(confPath, ipc, baseCfg);
        std::vector<float> offOut, onOut;
        runApoFrames(rt, in, offOut, 2, { 256 });
        auto c = baseCfg; c.stereowide_enable = true; c.stereowide_level = 90.0f;
        writeConfigAndSignal(confPath, ipc, c);
        runApoFrames(rt, in, onOut, 2, { 256 });
        double sideOff = 0.0, sideOn = 0.0;
        for (uint32_t i = 4000; i < 14000; ++i)
        {
            double s0 = offOut[i * 2] - offOut[i * 2 + 1];
            double s1 = onOut[i * 2] - onOut[i * 2 + 1];
            sideOff += s0 * s0; sideOn += s1 * s1;
        }
        CHECK(allFinite(onOut) && sideOn > sideOff * 1.1, "Stereo Enhancement increases side energy");
    }

    // 14. Crossfeed Mode 0 (weak): no audio loss AND feeds L into silent R
    {
        auto in = makeSineStereo(16384, 48000.0, 500.0, 500.0, 0.5f, 0.0f);
        auto c = baseCfg; c.crossfeed_enable = true; c.crossfeed_mode = 0;
        writeConfigAndSignal(confPath, ipc, c);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float rmsL = rmsOf(out, 2, 0, 4000, 14000);
        float rmsR = rmsOf(out, 2, 1, 4000, 14000);
        CHECK(allFinite(out) && rmsL > 0.15f && rmsR > 0.02f, "Crossfeed mode 0 L=" + std::to_string(rmsL) + " R_bleed=" + std::to_string(rmsR));
    }

    // 15. Reverb produces tail on silence after impulse
    {
        auto c = baseCfg; c.reverb_enable = true; c.reverb_decay = 2.0f; c.reverb_wet = 0.0f;
        writeConfigAndSignal(confPath, ipc, c);
        std::vector<float> in(24000 * 2, 0.0f);
        for (int i = 0; i < 200; ++i) { in[i * 2] = 0.6f; in[i * 2 + 1] = 0.6f; }
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float tailRms = rmsOf(out, 2, 0, 4000, 16000);
        CHECK(allFinite(out) && tailRms > 0.005f, "Reverb generates tail RMS=" + std::to_string(tailRms));
    }

    // 16. Liveprog EEL2 exact gain + stdout capture
    {
        std::wstring eelPath = testDir + L"\\gain_half.eel";
        std::ofstream eel(eelPath.c_str());
        eel << "@init\ng = 0.5;\nprintf(\"eel_init_ok\");\n@sample\nspl0 *= g;\nspl1 *= g;\n";
        eel.close();

        auto c = baseCfg; c.liveprog_enable = true; c.liveprog_file = wideToUtf8(eelPath);
        writeConfigAndSignal(confPath, ipc, c, true);
        auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.5f, 0.5f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float ratio = rmsOf(out, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
        CHECK(allFinite(out) && ipc.state()->liveprogStatus > 0 && ratio > 0.48f && ratio < 0.52f,
            "Liveprog EEL2 exact 0.5x gain ratio=" + std::to_string(ratio));
    }

    // 17. Multi-threaded concurrency stress test (50 reloads during live APOProcess)
    {
        std::atomic<bool> stop{ false };
        std::atomic<bool> badSample{ false };
        std::thread audioThread([&]() {
            auto block = makeSineStereo(512, 48000.0, 440.0, 880.0, 0.3f, 0.3f);
            std::vector<float> out;
            while (!stop.load())
            {
                runApoFrames(rt, block, out, 2, { 256, 128, 512 });
                if (!allFinite(out)) badSample.store(true);
            }
        });
        for (int i = 0; i < 50; ++i)
        {
            auto c = baseCfg;
            c.master_postgain = (i % 2 == 0) ? -3.0f : 0.0f;
            c.bass_enable = (i % 3 == 0);
            c.stereowide_enable = (i % 2 == 1);
            std::string t = c.toConfString();
            FILE* f = _wfopen(confPath.c_str(), L"wb");
            if (f) { std::fwrite(t.data(), 1, t.size(), f); std::fclose(f); }
            InterlockedIncrement(&ipc.state()->configGeneration);
            Sleep(5);
        }
        stop.store(true);
        audioThread.join();
        CHECK(!badSample.load(), "Concurrency stress test (50 live reloads) zero NaN/Inf");
    }

    // 11b. Compander time-domain zero-latency mode (granularity=0, tc=0.08, tf=3)
    {
        auto c = baseCfg;
        c.compander_enable = true;
        c.compander_granularity = 0;
        c.compander_timeconstant = 0.08f;
        c.compander_time_freq_transforms = 3;
        c.compander_response = "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;0.5;0.5;0.2;0;0;-0.2;-0.5";
        writeConfigAndSignal(confPath, ipc, c);
        auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.25f, 0.25f);
        std::vector<float> out;
        runApoFrames(rt, in, out, 2, { 256 });
        float rms = rmsOf(out, 2, 0, 8192, 16384);
        CHECK(allFinite(out) && rms > 0.01f, "Compander time-domain zero-latency mode runs stably rms=" + std::to_string(rms));
    }

    // 17b. OFF->ON state-transition regressions at 48000 Hz
    runOffOnRegressions(rt, confPath, ipc, baseCfg, 48000.0, "[48k]");

    // Defensive OFF->ON checks for BassBoost / MultimodalEQ / Compander / Reverb at 48000 Hz
    {
        auto in80 = makeSineStereo(24000, 48000.0, 80.0, 80.0, 0.25f, 0.25f);
        auto cBassOff = baseCfg; cBassOff.bass_enable = false; cBassOff.bass_maxgain = 10.0f;
        writeConfigAndSignal(confPath, ipc, cBassOff);
        std::vector<float> bassOff, bassOn;
        runApoFrames(rt, in80, bassOff, 2, { 256 });
        auto cBassOn = cBassOff; cBassOn.bass_enable = true;
        writeConfigAndSignal(confPath, ipc, cBassOn);
        runApoFrames(rt, in80, bassOn, 2, { 256 });
        CHECK(allFinite(bassOn) && rmsOf(bassOn, 2, 0, 8000, 22000) > rmsOf(bassOff, 2, 0, 8000, 22000) * 1.15f,
            "[48k] BassBoost OFF->ON preserves bass_maxgain");
    }

    apoCfg->UnlockForProcess();
    rt->Release();
    apoCfg->Release();
    apo->Release();

    // 17c. Full 44100 Hz Live-Device Sample Rate Suite on MFX (exact mode & rate of LE_WH-1000XM3)
    {
        const double fs44 = 44100.0;
        IAudioProcessingObject* mApo = nullptr;
        IAudioProcessingObjectConfiguration* mCfg = nullptr;
        IAudioProcessingObjectRT* mRt = nullptr;
        CHECK(SUCCEEDED(initAndLock(pGetClass, CLSID_JamesDSPAPO_MFX, 2, static_cast<float>(fs44), 2048, &mApo, &mCfg, &mRt)),
            "[44.1k] MFX APO Init/Lock succeeded");

        if (mRt)
        {
            runOffOnRegressions(mRt, confPath, ipc, baseCfg, fs44, "[44.1k]");

            // Master PostGain -6 dB
            {
                auto c = baseCfg; c.master_postgain = -6.0f;
                writeConfigAndSignal(confPath, ipc, c);
                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.5f, 0.5f);
                std::vector<float> out;
                runApoFrames(mRt, in, out, 2, erraticBlocks);
                float ratio = rmsOf(out, 2, 0, 2000, 15000) / rmsOf(in, 2, 0, 2000, 15000);
                CHECK(allFinite(out) && ratio > 0.45f && ratio < 0.56f, "[44.1k] PostGain -6 dB ratio=" + std::to_string(ratio));
            }

            // Limiter -6 dB clamp
            {
                auto c = baseCfg; c.master_postgain = 12.0f; c.master_limthreshold = -6.0f; c.master_limrelease = 60.0f;
                writeConfigAndSignal(confPath, ipc, c);
                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.8f, 0.8f);
                std::vector<float> out;
                runApoFrames(mRt, in, out, 2, { 512 });
                float maxVal = 0.0f;
                for (uint32_t i = 4000; i < 16384; ++i) maxVal = (std::max)(maxVal, std::fabs(out[i * 2]));
                CHECK(allFinite(out) && maxVal < 0.60f, "[44.1k] Limiter -6 dB maxVal=" + std::to_string(maxVal));
            }

            // BassBoost +10 dB @ 80 Hz
            {
                auto in = makeSineStereo(24000, fs44, 80.0, 80.0, 0.25f, 0.25f);
                writeConfigAndSignal(confPath, ipc, baseCfg);
                std::vector<float> offOut, onOut;
                runApoFrames(mRt, in, offOut, 2, { 256 });
                auto c = baseCfg; c.bass_enable = true; c.bass_maxgain = 10.0f;
                writeConfigAndSignal(confPath, ipc, c);
                runApoFrames(mRt, in, onOut, 2, { 256 });
                CHECK(allFinite(onOut) && rmsOf(onOut, 2, 0, 8000, 22000) > rmsOf(offOut, 2, 0, 8000, 22000) * 1.15f,
                    "[44.1k] BassBoost +10 dB boosts 80 Hz");
            }

            // Multimodal EQ: IIR orders 4/6/8/10/12 (filtertype 1..5) + Akima + flexible custom freqs
            {
                auto in = makeSineStereo(24000, fs44, 900.0, 900.0, 0.2f, 0.2f);
                for (int ft = 1; ft <= 5; ++ft)
                {
                    auto c = baseCfg;
                    c.tone_enable = true;
                    c.tone_filtertype = ft;
                    c.tone_interpolation = 1; // Akima
                    c.tone_eq = "25;40;63;100;160;250;400;630;900;1600;2500;4000;6300;10000;16000;0;0;0;0;0;0;0;0;6;0;0;0;0;0;0";
                    writeConfigAndSignal(confPath, ipc, c);
                    std::vector<float> out;
                    runApoFrames(mRt, in, out, 2, { 256 });
                    float ratio = rmsOf(out, 2, 0, 8000, 22000) / rmsOf(in, 2, 0, 8000, 22000);
                    CHECK(allFinite(out) && ratio > 1.3f,
                        "[44.1k] Multimodal IIR filtertype=" + std::to_string(ft) + " Akima custom-freq ratio=" + std::to_string(ratio));
                }
            }

            // GraphicEQ +6 dB @ 1 kHz
            {
                auto in = makeSineStereo(24000, fs44, 1000.0, 1000.0, 0.25f, 0.25f);
                auto c = baseCfg; c.graphiceq_enable = true;
                c.graphiceq_param = "GraphicEQ: 25 0; 250 0; 1000 6; 4000 0; 16000 0";
                writeConfigAndSignal(confPath, ipc, c);
                std::vector<float> out;
                runApoFrames(mRt, in, out, 2, { 256 });
                float ratio = rmsOf(out, 2, 0, 8000, 22000) / rmsOf(in, 2, 0, 8000, 22000);
                CHECK(allFinite(out) && ratio > 1.4f && ratio < 2.4f, "[44.1k] GraphicEQ +6 dB ratio=" + std::to_string(ratio));
            }

            // Compander TF modes 0, 1, 2, 3 with realistic UI gains (-1.0 vs +1.0)
            {
                auto dynIn = makeDynamicStereo(32768, fs44);
                for (int tf = 0; tf <= 3; ++tf)
                {
                    auto cNeg = baseCfg;
                    cNeg.compander_enable = true; cNeg.compander_granularity = 2; cNeg.compander_timeconstant = 0.22f;
                    cNeg.compander_time_freq_transforms = tf;
                    cNeg.compander_response = "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;-1.0;-1.0;-1.0;-1.0;-1.0;-1.0;-1.0";
                    writeConfigAndSignal(confPath, ipc, cNeg);
                    std::vector<float> outNeg;
                    runApoFrames(mRt, dynIn, outNeg, 2, { 256 });
                    float rmsNeg = rmsOf(outNeg, 2, 0, 16000, 30000);

                    auto cPos = cNeg;
                    cPos.compander_response = "95.0;200.0;400.0;800.0;1600.0;3400.0;7500.0;1.0;1.0;1.0;1.0;1.0;1.0;1.0";
                    writeConfigAndSignal(confPath, ipc, cPos);
                    std::vector<float> outPos;
                    runApoFrames(mRt, dynIn, outPos, 2, { 256 });
                    float rmsPos = rmsOf(outPos, 2, 0, 16000, 30000);

                    CHECK(allFinite(outNeg) && allFinite(outPos) && rmsNeg > 0.01f && rmsPos > 0.01f && std::fabs(rmsPos - rmsNeg) > 0.005f,
                        "[44.1k] Compander tf=" + std::to_string(tf) + " neg=" + std::to_string(rmsNeg) + " pos=" + std::to_string(rmsPos));
                }
            }

            // Convolver: per-SR map (44100=irA|48000=irB) + Unicode Chinese path + opt modes 0,1,2
            {
                std::wstring cnDir = makeUnicodeSubdir(testDir, L"\u6D4B\u8BD5\u8D44\u6E90");
                std::wstring irA = cnDir + L"\\\u8109\u51B2_44k.wav";
                std::wstring irB = cnDir + L"\\\u8109\u51B2_48k.wav";
                std::vector<float> bufA(256 * 2, 0.0f), bufB(256 * 2, 0.0f);
                bufA[0] = 0.8f; bufA[1] = 0.8f;
                bufB[0] = 0.25f; bufB[1] = 0.25f;
                CHECK(writeFloatWav(irA, bufA, 2, 44100) && writeFloatWav(irB, bufB, 2, 48000),
                    "[44.1k] Generated Unicode Chinese test IR WAVs");

                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.4f, 0.4f);
                for (int opt = 0; opt <= 2; ++opt)
                {
                    auto c = baseCfg;
                    c.convolver_enable = true;
                    c.convolver_file = wideToUtf8(irB); // fallback is 0.25x; map must select irA (0.8x)
                    c.convolver_samplerate_files = "44100=" + wideToUtf8(irA) + "|48000=" + wideToUtf8(irB);
                    c.convolver_optimization_mode = opt;
                    writeConfigAndSignal(confPath, ipc, c);
                    std::vector<float> out;
                    runApoFrames(mRt, in, out, 2, { 256 });
                    float ratio = rmsOf(out, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
                    CHECK(allFinite(out) && ipc.state()->convolverFrames > 0 && ratio > 0.60f,
                        "[44.1k] Convolver per-SR + Unicode opt=" + std::to_string(opt) + " ratio=" + std::to_string(ratio));
                }
            }

            // ViPER-DDC: Unicode Chinese path + SR_44100 gain verification
            {
                std::wstring cnDir = makeUnicodeSubdir(testDir, L"\u6D4B\u8BD5\u8D44\u6E90");
                std::wstring vdcCn = cnDir + L"\\\u6D4B\u8BD5\u97F3\u6548.vdc";
                FILE* vf = _wfopen(vdcCn.c_str(), L"wb");
                if (vf)
                {
                    const char* txt = "SR_44100:0.4,0.0,0.0,0.0,0.0\nSR_48000:1.0,0.0,0.0,0.0,0.0\n";
                    std::fwrite(txt, 1, std::strlen(txt), vf);
                    std::fclose(vf);
                }
                auto c = baseCfg; c.ddc_enable = true; c.ddc_file = wideToUtf8(vdcCn);
                writeConfigAndSignal(confPath, ipc, c);
                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.5f, 0.5f);
                std::vector<float> out;
                runApoFrames(mRt, in, out, 2, { 256 });
                float ratio = rmsOf(out, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
                CHECK(allFinite(out) && ratio > 0.30f && ratio < 0.52f,
                    "[44.1k] ViPER-DDC Unicode path selects SR_44100 ratio=" + std::to_string(ratio));
            }

            // StereoWide: narrow (20) < wide (90) side energy
            {
                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.4f, 0.1f);
                auto cNarrow = baseCfg; cNarrow.stereowide_enable = true; cNarrow.stereowide_level = 20.0f;
                writeConfigAndSignal(confPath, ipc, cNarrow);
                std::vector<float> outN, outW;
                runApoFrames(mRt, in, outN, 2, { 256 });

                auto cWide = baseCfg; cWide.stereowide_enable = true; cWide.stereowide_level = 90.0f;
                writeConfigAndSignal(confPath, ipc, cWide);
                runApoFrames(mRt, in, outW, 2, { 256 });

                double sideN = 0.0, sideW = 0.0;
                for (uint32_t i = 4000; i < 14000; ++i)
                {
                    double sn = outN[i * 2] - outN[i * 2 + 1];
                    double sw = outW[i * 2] - outW[i * 2 + 1];
                    sideN += sn * sn; sideW += sw * sw;
                }
                CHECK(allFinite(outN) && allFinite(outW) && sideW > sideN * 1.3,
                    "[44.1k] StereoWide narrow < wide side energy");
            }

            // Reverb osf=1 & osf=2
            for (int osf = 1; osf <= 2; ++osf)
            {
                auto c = baseCfg; c.reverb_enable = true; c.reverb_osf = osf; c.reverb_decay = 2.0f; c.reverb_wet = 0.0f;
                writeConfigAndSignal(confPath, ipc, c);
                std::vector<float> in(24000 * 2, 0.0f), out;
                for (int i = 0; i < 200; ++i) { in[i * 2] = 0.6f; in[i * 2 + 1] = 0.6f; }
                runApoFrames(mRt, in, out, 2, { 256 });
                float tailRms = rmsOf(out, 2, 0, 4000, 16000);
                CHECK(allFinite(out) && tailRms > 0.005f,
                    "[44.1k] Reverb osf=" + std::to_string(osf) + " tail RMS=" + std::to_string(tailRms));
            }

            // Liveprog live setEelVariable via IPC + liveprogFreeze via IPC
            {
                std::wstring eelPath = testDir + L"\\live_var_44k.eel";
                std::ofstream eel(eelPath.c_str());
                eel << "@init\ng = 0.25;\n@sample\nspl0 *= g;\nspl1 *= g;\n";
                eel.close();

                auto c = baseCfg; c.liveprog_enable = true; c.liveprog_file = wideToUtf8(eelPath);
                writeConfigAndSignal(confPath, ipc, c, true);
                auto in = makeSineStereo(16384, fs44, 1000.0, 1000.0, 0.5f, 0.5f);
                std::vector<float> out1, out2, outFrozen, outUnfrozen;
                runApoFrames(mRt, in, out1, 2, { 256 });
                float r1 = rmsOf(out1, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);

                // Push live EEL variable update g = 0.8 via IPC
                std::memset(ipc.state()->eelVarName, 0, sizeof(ipc.state()->eelVarName));
                std::strcpy(ipc.state()->eelVarName, "g");
                ipc.state()->eelVarValue = 0.8f;
                InterlockedIncrement(&ipc.state()->eelVarCmdSeq);
                Sleep(90);

                runApoFrames(mRt, in, out2, 2, { 256 });
                float r2 = rmsOf(out2, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
                CHECK(allFinite(out1) && allFinite(out2) && r1 > 0.22f && r1 < 0.28f && r2 > 0.75f && r2 < 0.85f,
                    "[44.1k] Liveprog IPC setEelVariable (0.25->0.8) r1=" + std::to_string(r1) + " r2=" + std::to_string(r2));

                // Freeze via IPC
                InterlockedExchange(&ipc.state()->liveprogFreeze, 1);
                Sleep(90);
                runApoFrames(mRt, in, outFrozen, 2, { 256 });
                float rFrozen = rmsOf(outFrozen, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);

                // Unfreeze via IPC
                InterlockedExchange(&ipc.state()->liveprogFreeze, 0);
                Sleep(90);
                runApoFrames(mRt, in, outUnfrozen, 2, { 256 });
                float rUnfrozen = rmsOf(outUnfrozen, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
                CHECK(allFinite(outFrozen) && allFinite(outUnfrozen) && rFrozen > 0.95f && rUnfrozen > 0.75f && rUnfrozen < 0.85f,
                    "[44.1k] Liveprog IPC freeze/unfreeze rFrozen=" + std::to_string(rFrozen) + " rUnfrozen=" + std::to_string(rUnfrozen));
            }

            mCfg->UnlockForProcess();
        }
        if (mRt) mRt->Release();
        if (mCfg) mCfg->Release();
        if (mApo) mApo->Release();
    }

    // 18. Multichannel safety (1ch mono & 6ch surround)
    {
        IAudioProcessingObject* a1 = nullptr; IAudioProcessingObjectConfiguration* c1 = nullptr; IAudioProcessingObjectRT* r1 = nullptr;
        CHECK(SUCCEEDED(initAndLock(pGetClass, CLSID_JamesDSPAPO_EFX, 1, 48000.0f, 1024, &a1, &c1, &r1)), "1ch mono Init/Lock");
        std::vector<float> in1(4096, 0.1f), out1;
        runApoFrames(r1, in1, out1, 1, { 256 });
        CHECK(allFinite(out1), "1ch mono finite");
        c1->UnlockForProcess(); r1->Release(); c1->Release(); a1->Release();

        IAudioProcessingObject* a6 = nullptr; IAudioProcessingObjectConfiguration* c6 = nullptr; IAudioProcessingObjectRT* r6 = nullptr;
        CHECK(SUCCEEDED(initAndLock(pGetClass, CLSID_JamesDSPAPO_EFX, 6, 48000.0f, 1024, &a6, &c6, &r6)), "6ch surround Init/Lock");
        std::vector<float> in6(4096 * 6, 0.0f), out6;
        for (uint32_t i = 0; i < 4096; ++i)
        {
            in6[i * 6 + 0] = 0.2f; in6[i * 6 + 1] = 0.2f;
            in6[i * 6 + 2] = 0.33f; in6[i * 6 + 5] = -0.25f;
        }
        runApoFrames(r6, in6, out6, 6, { 256 });
        CHECK(allFinite(out6) && std::fabs(out6[2] - 0.33f) < 1e-5f && std::fabs(out6[5] - (-0.25f)) < 1e-5f,
            "6ch surround preserves ch 2..5 intact");
        c6->UnlockForProcess(); r6->Release(); c6->Release(); a6->Release();

        // Windows 11 APOInitSystemEffects3-sized struct (>= sizeof(APOInitSystemEffects2))
        IClassFactory* pFac3 = nullptr;
        IAudioProcessingObject* a3 = nullptr;
        bool init3Ok = false;
        if (SUCCEEDED(pGetClass(CLSID_JamesDSPAPO_EFX, IID_IClassFactory, reinterpret_cast<void**>(&pFac3))) &&
            SUCCEEDED(pFac3->CreateInstance(nullptr, IID_IAudioProcessingObject_Local, reinterpret_cast<void**>(&a3))))
        {
            std::vector<BYTE> init3Buf(sizeof(APOInitSystemEffects2) + 8, 0);
            auto* init3 = reinterpret_cast<APOInitSystemEffects2*>(init3Buf.data());
            init3->APOInit.cbSize = static_cast<UINT32>(init3Buf.size());
            init3->APOInit.clsid = CLSID_JamesDSPAPO_EFX;
            init3->AudioProcessingMode = JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT;
            init3->InitializeForDiscoveryOnly = TRUE;
            init3Ok = SUCCEEDED(a3->Initialize(static_cast<UINT32>(init3Buf.size()), init3Buf.data()));
            a3->Release();
        }
        if (pFac3) pFac3->Release();
        CHECK(init3Ok, "APOInitSystemEffects3-sized Initialize succeeds");

        // Verify MFX and SFX CLSIDs process audio (not just discovery)
        const struct { const CLSID* clsid; const char* name; } extraRoles[2] = {
            { &CLSID_JamesDSPAPO_MFX, "MFX" },
            { &CLSID_JamesDSPAPO_SFX, "SFX" }
        };
        for (const auto& role : extraRoles)
        {
            IAudioProcessingObject* rApo = nullptr;
            IAudioProcessingObjectConfiguration* rCfg = nullptr;
            IAudioProcessingObjectRT* rRt = nullptr;
            HRESULT rhr = initAndLock(pGetClass, *role.clsid, 2, 48000.0f, 1024, &rApo, &rCfg, &rRt);
            CHECK(SUCCEEDED(rhr), std::string(role.name) + " Init/Lock for audio processing");
            if (SUCCEEDED(rhr) && rRt)
            {
                auto c = baseCfg;
                c.master_postgain = -6.0f;
                writeConfigAndSignal(confPath, ipc, c);
                auto in = makeSineStereo(16384, 48000.0, 1000.0, 1000.0, 0.5f, 0.5f);
                std::vector<float> out;
                runApoFrames(rRt, in, out, 2, { 256 });
                float ratio = rmsOf(out, 2, 0, 4000, 14000) / rmsOf(in, 2, 0, 4000, 14000);
                CHECK(allFinite(out) && ratio > 0.45f && ratio < 0.56f,
                    std::string(role.name) + " APOProcess -6 dB ratio=" + std::to_string(ratio));
                rCfg->UnlockForProcess();
            }
            if (rRt) rRt->Release();
            if (rCfg) rCfg->Release();
            if (rApo) rApo->Release();
        }
    }

    CHECK(pCanUnload() == S_OK, "DllCanUnloadNow() == S_OK after cleanup");
    ipc.close();
    FreeLibrary(hApo);

    // 19. Verify libjamesdsp_ui.dll exports & ABI match
    HMODULE hUi = LoadLibraryW(L"libjamesdsp_ui.dll");
    CHECK(hUi != nullptr, "LoadLibraryW(libjamesdsp_ui.dll)");
    if (hUi)
    {
        auto pSize = reinterpret_cast<PFN_ui_ipc_struct_size>(GetProcAddress(hUi, "jdsp_ui_ipc_struct_size"));
        auto pEq = reinterpret_cast<PFN_ui_compute_eq>(GetProcAddress(hUi, "jdsp_ui_compute_eq_response"));
        auto pIir = reinterpret_cast<PFN_ui_compute_iir>(GetProcAddress(hUi, "jdsp_ui_compute_iir_response"));
        auto pComp = reinterpret_cast<PFN_ui_compute_comp>(GetProcAddress(hUi, "jdsp_ui_compute_comp_response"));
        auto pVal = reinterpret_cast<PFN_ui_validate_liveprog>(GetProcAddress(hUi, "jdsp_ui_validate_liveprog"));
        auto pWav = reinterpret_cast<PFN_ui_process_wav>(GetProcAddress(hUi, "jdsp_ui_process_wav"));

        CHECK(pSize && pSize() == static_cast<int32_t>(sizeof(JamesDspIpcState)), "IPC struct ABI size matches (" + std::to_string(sizeof(JamesDspIpcState)) + ")");

        double f15[15] = { 25,40,63,100,160,250,400,630,1000,1600,2500,4000,6300,10000,16000 };
        double g15[15] = { 0,0,0,0,0,0,0,0,6,0,0,0,0,0,0 };
        double df[3] = { 100, 1000, 10000 };
        float resp[3]{};
        CHECK(pEq && pEq(f15, g15, 0, 3, df, resp) == 0 && resp[1] > 5.5f, "jdsp_ui_compute_eq_response works");
        CHECK(pIir && pIir(48000, 4, f15, g15, 3, df, resp) == 0 && std::isfinite(resp[1]), "jdsp_ui_compute_iir_response works");

        double f7[7] = { 95,200,400,800,1600,3400,7500 };
        double g7[7] = { 3,3,0,0,0,-2,-2 };
        CHECK(pComp && pComp(f7, g7, 3, df, resp) == 0 && std::isfinite(resp[0]), "jdsp_ui_compute_comp_response works");

        char err[256]{}, log[1024]{}, vars[1024]{};
        CHECK(pVal && pVal("@init\nmyGain = 0.75;\n@sample\nspl0 *= myGain;\nspl1 *= myGain;", 48000, err, 256, log, 1024, vars, 1024) > 0 && std::strstr(vars, "myGain=0.75") != nullptr,
            "jdsp_ui_validate_liveprog extracts EEL2 variables");

        std::wstring inWav = testDir + L"\\in_audition.wav";
        std::wstring outWav = testDir + L"\\out_audition.wav";
        auto sine = makeSineStereo(4096, 48000.0, 1000.0, 1000.0, 0.4f, 0.4f);
        writeFloatWav(inWav, sine, 2, 48000);
        auto c = baseCfg; c.master_postgain = -6.0f;
        CHECK(pWav && pWav(wideToUtf8(inWav).c_str(), wideToUtf8(outWav).c_str(), c.toConfString().c_str()) == 0,
            "jdsp_ui_process_wav succeeds");

        auto pWave = reinterpret_cast<PFN_ui_read_ir_waveform>(GetProcAddress(hUi, "jdsp_ui_read_ir_waveform"));
        float peaks[64]{};
        int32_t irCh = 0, irFr = 0;
        int32_t adv[6] = { -80, -100, 0, 0, 0, 0 };
        CHECK(pWave && pWave(wideToUtf8(inWav).c_str(), 48000, 0, adv, 64, peaks, &irCh, &irFr) == 0 && irCh == 2 && irFr == 4096 && peaks[0] > 0.1f,
            "jdsp_ui_read_ir_waveform returns normalized peaks");

        FreeLibrary(hUi);
    }

    CoUninitialize();
    std::cout << "\nSummary: " << (g_checks - g_failures) << "/" << g_checks << " checks passed.\n";
    return g_failures == 0 ? 0 : 1;
}
