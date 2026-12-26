#include "DspEngineWrapper.h"
#include <algorithm>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <sstream>
#include <vector>

extern "C" {
#include <jdsp_header.h>
#include <JdspImpResToolbox.h>
#include <EELStdOutExtension.h>
#include <Effects/eel2/ns-eel-int.h>
}

namespace jdsp
{
    static INIT_ONCE g_globalInitOnce = INIT_ONCE_STATIC_INIT;

    static BOOL CALLBACK doGlobalInit(PINIT_ONCE, PVOID, PVOID*)
    {
        JamesDSPGlobalMemoryAllocation();
        return TRUE;
    }

    void DspEngineWrapper::ensureGlobalInit()
    {
        InitOnceExecuteOnce(&g_globalInitOnce, doGlobalInit, nullptr, nullptr);
    }

    static std::wstring utf8ToWide(const std::string& utf8)
    {
        if (utf8.empty()) return {};
        int n = MultiByteToWideChar(CP_UTF8, 0, utf8.c_str(), static_cast<int>(utf8.size()), nullptr, 0);
        if (n <= 0) return {};
        std::wstring out(static_cast<size_t>(n), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, utf8.c_str(), static_cast<int>(utf8.size()), out.data(), n);
        return out;
    }

    static std::string readTextFileUtf8(const std::string& utf8Path, bool* outOk)
    {
        if (outOk) *outOk = false;
        std::wstring wpath = utf8ToWide(utf8Path);
        if (wpath.empty()) return {};
        HANDLE h = CreateFileW(wpath.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (h == INVALID_HANDLE_VALUE) return {};
        LARGE_INTEGER sz{};
        if (!GetFileSizeEx(h, &sz) || sz.QuadPart <= 0 || sz.QuadPart > 8 * 1024 * 1024)
        {
            CloseHandle(h);
            return {};
        }
        std::string text(static_cast<size_t>(sz.QuadPart), '\0');
        DWORD readBytes = 0;
        BOOL ok = ReadFile(h, text.data(), static_cast<DWORD>(text.size()), &readBytes, nullptr);
        CloseHandle(h);
        if (!ok) return {};
        text.resize(readBytes);
        if (outOk) *outOk = true;
        return text;
    }

    static std::vector<double> parseSemicolonDoubles(const std::string& s)
    {
        std::vector<double> out;
        std::istringstream iss(s);
        std::string tok;
        while (std::getline(iss, tok, ';'))
        {
            char* end = nullptr;
            double v = std::strtod(tok.c_str(), &end);
            if (end != tok.c_str())
                out.push_back(v);
        }
        return out;
    }

    static std::vector<int> parseSemicolonInts(const std::string& s)
    {
        std::vector<int> out;
        std::istringstream iss(s);
        std::string tok;
        while (std::getline(iss, tok, ';'))
        {
            char* end = nullptr;
            long v = std::strtol(tok.c_str(), &end, 10);
            if (end != tok.c_str())
                out.push_back(static_cast<int>(v));
        }
        return out;
    }

    static inline float sanitizeSample(float x)
    {
        if (!std::isfinite(x)) return 0.0f;
        if (x > 8.0f) return 8.0f;
        if (x < -8.0f) return -8.0f;
        return x;
    }

    static inline JamesDSPLib* asLib(void* p)
    {
        return static_cast<JamesDSPLib*>(p);
    }

    DspEngineWrapper::DspEngineWrapper()
    {
        InitializeCriticalSectionAndSpinCount(&m_dspLock, 2000);
        InitializeCriticalSectionAndSpinCount(&m_metaLock, 500);
        ensureGlobalInit();
        m_jdsp = std::calloc(1, sizeof(JamesDSPLib));
    }

    DspEngineWrapper::~DspEngineWrapper()
    {
        destroy();
        if (m_jdsp)
        {
            std::free(m_jdsp);
            m_jdsp = nullptr;
        }
        DeleteCriticalSection(&m_metaLock);
        DeleteCriticalSection(&m_dspLock);
    }

    void DspEngineWrapper::setLogCallback(std::function<void(const char*)> cb)
    {
        EnterCriticalSection(&m_metaLock);
        m_logCallback = std::move(cb);
        LeaveCriticalSection(&m_metaLock);
    }

    void DspEngineWrapper::onStdOut(const char* buf, void* userData)
    {
        if (!buf || !userData) return;
        auto* self = static_cast<DspEngineWrapper*>(userData);
        std::function<void(const char*)> cb;
        EnterCriticalSection(&self->m_metaLock);
        cb = self->m_logCallback;
        LeaveCriticalSection(&self->m_metaLock);
        if (cb) cb(buf);
    }

    void DspEngineWrapper::initialize(float sampleRate)
    {
        if (sampleRate < 8000.0f) sampleRate = 48000.0f;
        if (sampleRate > 384000.0f) sampleRate = 384000.0f;

        EnterCriticalSection(&m_dspLock);
        bool sampleRateChanged = false;
        if (m_initialized)
        {
            if (std::fabs(m_sampleRate - sampleRate) > 0.5f)
            {
                m_sampleRate = sampleRate;
                JamesDSPSetSampleRate(asLib(m_jdsp), sampleRate, 1);
                sampleRateChanged = true;
            }
            resetRingBuffersLocked();
            LeaveCriticalSection(&m_dspLock);
            if (sampleRateChanged && m_hasCache && m_cache.convolver_enable)
                applyConvolver(m_cache);
            return;
        }
        m_sampleRate = sampleRate;
        JamesDSPInit(asLib(m_jdsp), static_cast<int>(kFixedBlockSize), sampleRate);
        asLib(m_jdsp)->blockSize = kFixedBlockSize;
        resetRingBuffersLocked();
        m_initialized = true;
        LeaveCriticalSection(&m_dspLock);

        applyConfig(m_hasCache ? m_cache : DspConfig{}, true, true);
    }

    void DspEngineWrapper::reset()
    {
        EnterCriticalSection(&m_dspLock);
        resetRingBuffersLocked();
        if (m_initialized)
        {
            JLimiterInit(asLib(m_jdsp));
            StereoEnhancementRefresh(asLib(m_jdsp));
        }
        LeaveCriticalSection(&m_dspLock);
    }

    void DspEngineWrapper::destroy()
    {
        EnterCriticalSection(&m_dspLock);
        if (m_initialized && m_jdsp)
        {
            setStdOutHandler(nullptr, nullptr);
            JamesDSPFree(asLib(m_jdsp));
            std::memset(m_jdsp, 0, sizeof(JamesDSPLib));
            m_initialized = false;
        }
        LeaveCriticalSection(&m_dspLock);
    }

    void DspEngineWrapper::resetRingBuffersLocked()
    {
        std::memset(m_inRingL, 0, sizeof(m_inRingL));
        std::memset(m_inRingR, 0, sizeof(m_inRingR));
        std::memset(m_outRingL, 0, sizeof(m_outRingL));
        std::memset(m_outRingR, 0, sizeof(m_outRingR));
        // Prefill one full block of silence so invariant (inCount + outCount == kFixedBlockSize) holds strictly
        m_inCount = 0;
        m_outReadPos = 0;
        m_outCount = kFixedBlockSize;
    }

    std::string DspEngineWrapper::getLiveprogError() const
    {
        EnterCriticalSection(const_cast<CRITICAL_SECTION*>(&m_metaLock));
        std::string copy = m_liveprogError;
        LeaveCriticalSection(const_cast<CRITICAL_SECTION*>(&m_metaLock));
        return copy;
    }

    void DspEngineWrapper::setLiveprogFreeze(bool freeze)
    {
        InterlockedExchange(&m_liveprogFrozen, freeze ? 1 : 0);
        if (!m_initialized) return;
        EnterCriticalSection(&m_dspLock);
        asLib(m_jdsp)->eel.active = freeze ? 0 : 1;
        LeaveCriticalSection(&m_dspLock);
    }

    bool DspEngineWrapper::setEelVariable(const char* name, float value)
    {
        if (!m_initialized || !name || !*name) return false;
        bool updated = false;
        EnterCriticalSection(&m_dspLock);
        compileContext* ctx = reinterpret_cast<compileContext*>(asLib(m_jdsp)->eel.vm);
        if (ctx)
        {
            for (int i = 0; i < ctx->varTable_numBlocks && !updated; ++i)
            {
                for (int j = 0; j < NSEEL_VARS_PER_BLOCK; ++j)
                {
                    if (ctx->varTable_Names[i][j] && std::strcmp(ctx->varTable_Names[i][j], name) == 0)
                    {
                        ctx->varTable_Values[i][j] = value;
                        updated = true;
                        break;
                    }
                }
            }
        }
        LeaveCriticalSection(&m_dspLock);
        return updated;
    }

    std::vector<EelVarInfo> DspEngineWrapper::enumEelVariables()
    {
        std::vector<EelVarInfo> vars;
        if (!m_initialized) return vars;
        EnterCriticalSection(&m_dspLock);
        compileContext* ctx = reinterpret_cast<compileContext*>(asLib(m_jdsp)->eel.vm);
        if (ctx)
        {
            for (int i = 0; i < ctx->varTable_numBlocks; ++i)
            {
                for (int j = 0; j < NSEEL_VARS_PER_BLOCK; ++j)
                {
                    if (ctx->varTable_Names[i][j])
                    {
                        EelVarInfo info;
                        info.name = ctx->varTable_Names[i][j];
                        info.value = static_cast<float>(ctx->varTable_Values[i][j]);
                        vars.push_back(std::move(info));
                    }
                }
            }
        }
        LeaveCriticalSection(&m_dspLock);
        return vars;
    }

    void DspEngineWrapper::applyLimiter(const DspConfig& cfg)
    {
        double threshold = cfg.master_limthreshold;
        double release = cfg.master_limrelease;
        if (threshold > -0.09) threshold = -0.09;
        if (threshold < -60.0) threshold = -60.0;
        if (release < 1.5) release = 1.5;
        JLimiterSetCoefficients(asLib(m_jdsp), threshold, release);
    }

    void DspEngineWrapper::applyFirEq(const DspConfig& cfg)
    {
        auto vals = parseSemicolonDoubles(cfg.tone_eq);
        if (vals.size() != 30) return;
        double param[30];
        for (int i = 0; i < 30; ++i) param[i] = vals[i];
        MultimodalEqualizerAxisInterpolation(asLib(m_jdsp), cfg.tone_interpolation, cfg.tone_filtertype, param, param + 15);
    }

    void DspEngineWrapper::applyGraphicEq(const DspConfig& cfg)
    {
        if (cfg.graphiceq_enable && !cfg.graphiceq_param.empty())
        {
            std::string mutableParam = cfg.graphiceq_param;
            ArbitraryResponseEqualizerStringParser(asLib(m_jdsp), mutableParam.data());
            ArbitraryResponseEqualizerEnable(asLib(m_jdsp), 1);
        }
        else
        {
            ArbitraryResponseEqualizerDisable(asLib(m_jdsp));
        }
    }

    void DspEngineWrapper::applyCompander(const DspConfig& cfg)
    {
        auto vals = parseSemicolonDoubles(cfg.compander_response);
        if (vals.size() != 14) return;
        double param[14];
        for (int i = 0; i < 14; ++i) param[i] = vals[i];
        int granularity = std::clamp(cfg.compander_granularity, 0, 4);
        float tc = std::clamp(cfg.compander_timeconstant, 0.06f, 0.30f);
        int tf = std::clamp(cfg.compander_time_freq_transforms, 0, 3);
        CompressorSetParam(asLib(m_jdsp), tc, granularity, tf, 0);
        CompressorSetGain(asLib(m_jdsp), param, param + 7, 1);
    }

    static std::string resolveConvolverFileForRate(const DspConfig& cfg, int targetSr)
    {
        if (!cfg.convolver_samplerate_files.empty())
        {
            std::istringstream iss(cfg.convolver_samplerate_files);
            std::string entry;
            while (std::getline(iss, entry, '|'))
            {
                size_t eq = entry.find('=');
                if (eq == std::string::npos) continue;
                int rate = std::atoi(entry.substr(0, eq).c_str());
                std::string path = entry.substr(eq + 1);
                if (rate == targetSr && !path.empty())
                {
                    std::wstring wpath = utf8ToWide(path);
                    if (!wpath.empty())
                    {
                        DWORD attrs = GetFileAttributesW(wpath.c_str());
                        if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_DIRECTORY) == 0)
                            return path;
                    }
                }
            }
        }
        return cfg.convolver_file;
    }

    void DspEngineWrapper::applyConvolver(const DspConfig& cfg)
    {
        // Load and resample IR file OUTSIDE the DSP lock so audio never stalls on disk I/O
        const int targetSr = static_cast<int>(m_sampleRate + 0.5f);
        const std::string resolvedFile = resolveConvolverFileForRate(cfg, targetSr);
        if (!cfg.convolver_enable || resolvedFile.empty())
        {
            EnterCriticalSection(&m_dspLock);
            Convolver1DDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            m_convolverChannels = -1;
            m_convolverFrames = -1;
            return;
        }

        auto adv = parseSemicolonInts(cfg.convolver_waveform_edit);
        int param[6] = { -80, -100, 0, 0, 0, 0 };
        if (adv.size() == 6)
        {
            for (int i = 0; i < 6; ++i) param[i] = adv[i];
        }

        int impInfo[2] = { -1, -1 };
        float* impulse = ReadImpulseResponseToFloat(
            resolvedFile.c_str(),
            targetSr,
            impInfo,
            cfg.convolver_optimization_mode,
            param);

        if (!impulse || impInfo[0] <= 0 || impInfo[1] <= 0)
        {
            std::free(impulse);
            EnterCriticalSection(&m_dspLock);
            Convolver1DDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            m_convolverChannels = -1;
            m_convolverFrames = -1;
            return;
        }

        m_convolverChannels = impInfo[0];
        m_convolverFrames = impInfo[1];

        EnterCriticalSection(&m_dspLock);
        Convolver1DDisable(asLib(m_jdsp));
        int ok = Convolver1DLoadImpulseResponse(asLib(m_jdsp), impulse, static_cast<unsigned int>(impInfo[0]), static_cast<size_t>(impInfo[1]), 1);
        if (ok > 0)
        {
            Convolver1DEnable(asLib(m_jdsp));
        }
        else
        {
            Convolver1DDisable(asLib(m_jdsp));
            m_convolverChannels = -1;
            m_convolverFrames = -1;
        }
        LeaveCriticalSection(&m_dspLock);

        std::free(impulse);
    }

    void DspEngineWrapper::applyVdc(const DspConfig& cfg)
    {
        if (!cfg.ddc_enable || cfg.ddc_file.empty())
        {
            EnterCriticalSection(&m_dspLock);
            DDCDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            return;
        }
        bool ok = false;
        std::string content = readTextFileUtf8(cfg.ddc_file, &ok);
        if (!ok || content.empty())
        {
            EnterCriticalSection(&m_dspLock);
            DDCDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            return;
        }

        // Note: if ddc_file path is unchanged and DDCDisable was called previously, DDCStringParser returns 0 while preserving oldFile/sosPointer.
        EnterCriticalSection(&m_dspLock);
        DDCStringParser(asLib(m_jdsp), content.data());
        int ret = DDCEnable(asLib(m_jdsp), 1);
        if (ret <= 0)
        {
            DDCDisable(asLib(m_jdsp));
        }
        LeaveCriticalSection(&m_dspLock);
    }

    void DspEngineWrapper::applyStereoWide(const DspConfig& cfg)
    {
        if (cfg.stereowide_enable)
            StereoEnhancementEnable(asLib(m_jdsp));
        else
            StereoEnhancementDisable(asLib(m_jdsp));
        StereoEnhancementSetParam(asLib(m_jdsp), cfg.stereowide_level / 100.0f);
    }

    void DspEngineWrapper::applyCrossfeed(const DspConfig& cfg)
    {
        // Match JDSP4Linux fix: mode 0 (weak) and 99 (custom) initialize BS2B directly to avoid audio loss bug
        int mode = cfg.crossfeed_mode;
        if (mode == 99 || mode == 0)
        {
            int fcut = (mode == 0) ? 700 : cfg.crossfeed_bs2b_fcut;
            int feed = (mode == 0) ? 65 : cfg.crossfeed_bs2b_feed;
            if (fcut < 300) fcut = 300;
            if (fcut > 2000) fcut = 2000;
            if (feed < 10) feed = 10;
            if (feed > 150) feed = 150;
            std::memset(&asLib(m_jdsp)->advXF.bs2b, 0, sizeof(asLib(m_jdsp)->advXF.bs2b));
            BS2BInit(&asLib(m_jdsp)->advXF.bs2b[1],
                static_cast<unsigned int>(m_sampleRate + 0.5f),
                static_cast<unsigned int>(fcut) | (static_cast<unsigned int>(feed) << 16));
            asLib(m_jdsp)->advXF.mode = 1;
        }
        else
        {
            CrossfeedChangeMode(asLib(m_jdsp), mode);
        }
    }

    void DspEngineWrapper::applyReverb(const DspConfig& cfg)
    {
        int osf = std::clamp(cfg.reverb_osf, 1, 2);
        sf_advancereverb(
            &asLib(m_jdsp)->reverb,
            asLib(m_jdsp)->fs,
            osf,
            cfg.reverb_reflection_amount,
            cfg.reverb_finalwet,
            cfg.reverb_finaldry,
            cfg.reverb_reflection_factor,
            cfg.reverb_reflection_width,
            cfg.reverb_width,
            cfg.reverb_wet,
            cfg.reverb_lfo_wander,
            cfg.reverb_bassboost,
            cfg.reverb_lfo_spin,
            cfg.reverb_lpf_input,
            cfg.reverb_lpf_bass,
            cfg.reverb_lpf_damp,
            cfg.reverb_lpf_output,
            cfg.reverb_decay,
            cfg.reverb_delay / 1000.0f);
    }

    void DspEngineWrapper::applyLiveprog(const DspConfig& cfg)
    {
        if (!cfg.liveprog_enable || cfg.liveprog_file.empty())
        {
            EnterCriticalSection(&m_dspLock);
            LiveProgDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            m_liveprogStatus = 0;
            EnterCriticalSection(&m_metaLock);
            m_liveprogError.clear();
            LeaveCriticalSection(&m_metaLock);
            return;
        }

        bool ok = false;
        std::string code = readTextFileUtf8(cfg.liveprog_file, &ok);
        if (!ok || code.empty())
        {
            EnterCriticalSection(&m_dspLock);
            LiveProgDisable(asLib(m_jdsp));
            LeaveCriticalSection(&m_dspLock);
            m_liveprogStatus = -10;
            EnterCriticalSection(&m_metaLock);
            m_liveprogError = "Unable to open Liveprog script file";
            LeaveCriticalSection(&m_metaLock);
            return;
        }

        EnterCriticalSection(&m_dspLock);
        setStdOutHandler(&DspEngineWrapper::onStdOut, this);
        LiveProgDisable(asLib(m_jdsp));
        int ret = LiveProgStringParser(asLib(m_jdsp), code.data());
        const char* vmErr = NSEEL_code_getcodeerror(asLib(m_jdsp)->eel.vm);
        std::string errMsg;
        if (vmErr && *vmErr)
            errMsg = vmErr;
        else if (ret <= 0)
            errMsg = checkErrorCode(ret);

        if (ret > 0)
        {
            asLib(m_jdsp)->eel.active = m_liveprogFrozen ? 0 : 1;
            LiveProgEnable(asLib(m_jdsp));
        }
        else
        {
            LiveProgDisable(asLib(m_jdsp));
        }
        LeaveCriticalSection(&m_dspLock);

        m_liveprogStatus = ret;
        EnterCriticalSection(&m_metaLock);
        m_liveprogError = std::move(errMsg);
        LeaveCriticalSection(&m_metaLock);
    }

    bool DspEngineWrapper::applyConfig(const DspConfig& cfg, bool forceAll, bool forceLiveprogReload)
    {
        InterlockedExchange(&m_masterEnabled, cfg.master_enable ? 1 : 0);

        if (!m_initialized)
        {
            m_cache = cfg;
            m_hasCache = true;
            return true;
        }

        const DspConfig prev = m_cache;
        const bool all = forceAll || !m_hasCache;

        bool needConvolver = all ||
            prev.convolver_enable != cfg.convolver_enable ||
            prev.convolver_file != cfg.convolver_file ||
            prev.convolver_samplerate_files != cfg.convolver_samplerate_files ||
            prev.convolver_optimization_mode != cfg.convolver_optimization_mode ||
            prev.convolver_waveform_edit != cfg.convolver_waveform_edit;

        bool needVdc = all ||
            prev.ddc_enable != cfg.ddc_enable ||
            prev.ddc_file != cfg.ddc_file;

        bool needLiveprog = all || forceLiveprogReload ||
            prev.liveprog_enable != cfg.liveprog_enable ||
            prev.liveprog_file != cfg.liveprog_file;

        bool needReverb = all ||
            (cfg.reverb_enable && !prev.reverb_enable) ||
            prev.reverb_bassboost != cfg.reverb_bassboost ||
            prev.reverb_decay != cfg.reverb_decay ||
            prev.reverb_delay != cfg.reverb_delay ||
            prev.reverb_finaldry != cfg.reverb_finaldry ||
            prev.reverb_finalwet != cfg.reverb_finalwet ||
            prev.reverb_lfo_spin != cfg.reverb_lfo_spin ||
            prev.reverb_lfo_wander != cfg.reverb_lfo_wander ||
            prev.reverb_lpf_bass != cfg.reverb_lpf_bass ||
            prev.reverb_lpf_damp != cfg.reverb_lpf_damp ||
            prev.reverb_lpf_input != cfg.reverb_lpf_input ||
            prev.reverb_lpf_output != cfg.reverb_lpf_output ||
            prev.reverb_osf != cfg.reverb_osf ||
            prev.reverb_reflection_amount != cfg.reverb_reflection_amount ||
            prev.reverb_reflection_factor != cfg.reverb_reflection_factor ||
            prev.reverb_reflection_width != cfg.reverb_reflection_width ||
            prev.reverb_wet != cfg.reverb_wet ||
            prev.reverb_width != cfg.reverb_width;

        bool needCrossfeed = all ||
            (cfg.crossfeed_enable && !prev.crossfeed_enable) ||
            prev.crossfeed_mode != cfg.crossfeed_mode ||
            prev.crossfeed_bs2b_fcut != cfg.crossfeed_bs2b_fcut ||
            prev.crossfeed_bs2b_feed != cfg.crossfeed_bs2b_feed;

        bool needCompander = all ||
            (cfg.compander_enable && !prev.compander_enable) ||
            prev.compander_granularity != cfg.compander_granularity ||
            prev.compander_timeconstant != cfg.compander_timeconstant ||
            prev.compander_time_freq_transforms != cfg.compander_time_freq_transforms ||
            prev.compander_response != cfg.compander_response;

        bool needFirEq = all ||
            (cfg.tone_enable && !prev.tone_enable) ||
            prev.tone_filtertype != cfg.tone_filtertype ||
            prev.tone_interpolation != cfg.tone_interpolation ||
            prev.tone_eq != cfg.tone_eq;

        bool needGraphicEq = all ||
            prev.graphiceq_enable != cfg.graphiceq_enable ||
            prev.graphiceq_param != cfg.graphiceq_param;

        bool needStereo = all ||
            prev.stereowide_enable != cfg.stereowide_enable ||
            prev.stereowide_level != cfg.stereowide_level;

        // Fast in-memory updates under lock
        EnterCriticalSection(&m_dspLock);

        if (all || prev.master_postgain != cfg.master_postgain)
            JamesDSPSetPostGain(asLib(m_jdsp), cfg.master_postgain);

        if (all || prev.master_limthreshold != cfg.master_limthreshold || prev.master_limrelease != cfg.master_limrelease)
            applyLimiter(cfg);

        if (all || prev.bass_enable != cfg.bass_enable)
        {
            if (cfg.bass_enable) BassBoostEnable(asLib(m_jdsp));
            else BassBoostDisable(asLib(m_jdsp));
        }
        if (all || prev.bass_maxgain != cfg.bass_maxgain || (cfg.bass_enable && !prev.bass_enable))
            BassBoostSetParam(asLib(m_jdsp), cfg.bass_maxgain);

        if (all || prev.tube_enable != cfg.tube_enable)
        {
            if (cfg.tube_enable) VacuumTubeEnable(asLib(m_jdsp));
            else VacuumTubeDisable(asLib(m_jdsp));
        }
        if (all || prev.tube_pregain != cfg.tube_pregain || (cfg.tube_enable && !prev.tube_enable))
            VacuumTubeSetGain(asLib(m_jdsp), cfg.tube_pregain / 100.0);

        if (all || prev.tone_enable != cfg.tone_enable)
        {
            if (cfg.tone_enable) MultimodalEqualizerEnable(asLib(m_jdsp), 1);
            else MultimodalEqualizerDisable(asLib(m_jdsp));
        }
        if (needFirEq) applyFirEq(cfg);

        if (needGraphicEq) applyGraphicEq(cfg);

        if (all || prev.compander_enable != cfg.compander_enable)
        {
            if (cfg.compander_enable) CompressorEnable(asLib(m_jdsp), 1);
            else CompressorDisable(asLib(m_jdsp));
        }
        if (needCompander) applyCompander(cfg);

        if (needStereo) applyStereoWide(cfg);

        if (all || prev.crossfeed_enable != cfg.crossfeed_enable)
        {
            if (cfg.crossfeed_enable) CrossfeedEnable(asLib(m_jdsp), 1);
            else CrossfeedDisable(asLib(m_jdsp));
        }
        if (needCrossfeed) applyCrossfeed(cfg);

        if (all || prev.reverb_enable != cfg.reverb_enable)
        {
            if (cfg.reverb_enable) ReverbEnable(asLib(m_jdsp));
            else ReverbDisable(asLib(m_jdsp));
        }
        if (needReverb) applyReverb(cfg);

        LeaveCriticalSection(&m_dspLock);

        // File I/O heavy updates (read outside lock internally)
        if (needConvolver) applyConvolver(cfg);
        if (needVdc) applyVdc(cfg);
        if (needLiveprog) applyLiveprog(cfg);

        m_cache = cfg;
        m_hasCache = true;
        return true;
    }

    void DspEngineWrapper::processFixedBlockLocked()
    {
        JamesDSPLib* lib = asLib(m_jdsp);
        std::memcpy(lib->tmpBuffer[0], m_inRingL, kFixedBlockSize * sizeof(float));
        std::memcpy(lib->tmpBuffer[1], m_inRingR, kFixedBlockSize * sizeof(float));

        lib->processInternal(lib, kFixedBlockSize);

        for (uint32_t i = 0; i < kFixedBlockSize; ++i)
        {
            m_outRingL[i] = sanitizeSample(lib->tmpBuffer[0][i]);
            m_outRingR[i] = sanitizeSample(lib->tmpBuffer[1][i]);
        }
        m_inCount = 0;
        m_outReadPos = 0;
        m_outCount = kFixedBlockSize;
    }

    bool DspEngineWrapper::processInterleaved(const float* in, float* out, uint32_t frames, uint32_t channels, ProcessMeters* meters)
    {
        if (!in || !out || frames == 0 || channels == 0)
            return false;

        float inPkL = 0.0f, inPkR = 0.0f, outPkL = 0.0f, outPkR = 0.0f;
        double inSqL = 0.0, inSqR = 0.0, outSqL = 0.0, outSqR = 0.0;

        for (uint32_t i = 0; i < frames; ++i)
        {
            float l = in[i * channels];
            float r = (channels >= 2) ? in[i * channels + 1] : l;
            float al = std::fabs(l);
            float ar = std::fabs(r);
            if (al > inPkL) inPkL = al;
            if (ar > inPkR) inPkR = ar;
            inSqL += static_cast<double>(l) * l;
            inSqR += static_cast<double>(r) * r;
        }

        const bool bypassed = (!m_initialized) || (InterlockedCompareExchange(&m_masterEnabled, 0, 0) == 0);
        bool locked = false;
        if (!bypassed)
        {
            locked = (TryEnterCriticalSection(&m_dspLock) != 0);
        }

        if (bypassed || !locked)
        {
            if (out != in)
            {
                std::memcpy(out, in, static_cast<size_t>(frames) * channels * sizeof(float));
            }
            if (meters)
            {
                float inv = 1.0f / static_cast<float>(frames);
                meters->inputPeakL = inPkL;
                meters->inputPeakR = inPkR;
                meters->outputPeakL = inPkL;
                meters->outputPeakR = inPkR;
                meters->inputRmsL = static_cast<float>(std::sqrt(inSqL * inv));
                meters->inputRmsR = static_cast<float>(std::sqrt(inSqR * inv));
                meters->outputRmsL = meters->inputRmsL;
                meters->outputRmsR = meters->inputRmsR;
                meters->outputSilent = (inPkL <= 1e-7f && inPkR <= 1e-7f);
            }
            return false;
        }

        // Fixed-block processing loop (invariant: m_inCount + m_outCount == kFixedBlockSize)
        for (uint32_t i = 0; i < frames; ++i)
        {
            float inL = in[i * channels];
            float inR = (channels >= 2) ? in[i * channels + 1] : inL;

            if (m_outCount == 0)
            {
                processFixedBlockLocked();
            }

            float outL = m_outRingL[m_outReadPos];
            float outR = m_outRingR[m_outReadPos];
            ++m_outReadPos;
            --m_outCount;

            m_inRingL[m_inCount] = sanitizeSample(inL);
            m_inRingR[m_inCount] = sanitizeSample(inR);
            ++m_inCount;

            if (m_inCount == kFixedBlockSize)
            {
                processFixedBlockLocked();
            }

            if (channels == 1)
            {
                float mono = 0.5f * (outL + outR);
                out[i] = mono;
                float am = std::fabs(mono);
                if (am > outPkL) outPkL = am;
                if (am > outPkR) outPkR = am;
                outSqL += static_cast<double>(mono) * mono;
                outSqR += static_cast<double>(mono) * mono;
            }
            else
            {
                // Preserve surround/extra channels (>2) intact
                if (out != in && channels > 2)
                {
                    for (uint32_t ch = 2; ch < channels; ++ch)
                        out[i * channels + ch] = in[i * channels + ch];
                }
                out[i * channels] = outL;
                out[i * channels + 1] = outR;
                float al = std::fabs(outL);
                float ar = std::fabs(outR);
                if (al > outPkL) outPkL = al;
                if (ar > outPkR) outPkR = ar;
                outSqL += static_cast<double>(outL) * outL;
                outSqR += static_cast<double>(outR) * outR;
            }
        }

        LeaveCriticalSection(&m_dspLock);

        if (meters)
        {
            float inv = 1.0f / static_cast<float>(frames);
            meters->inputPeakL = inPkL;
            meters->inputPeakR = inPkR;
            meters->outputPeakL = outPkL;
            meters->outputPeakR = outPkR;
            meters->inputRmsL = static_cast<float>(std::sqrt(inSqL * inv));
            meters->inputRmsR = static_cast<float>(std::sqrt(inSqR * inv));
            meters->outputRmsL = static_cast<float>(std::sqrt(outSqL * inv));
            meters->outputRmsR = static_cast<float>(std::sqrt(outSqR * inv));
            meters->outputSilent = (outPkL <= 1e-7f && outPkR <= 1e-7f);
        }
        return true;
    }
}
