#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "DspConfig.h"
#include <cstdint>
#include <string>
#include <vector>
#include <functional>

namespace jdsp
{
    struct ProcessMeters
    {
        float inputPeakL = 0.0f;
        float inputPeakR = 0.0f;
        float outputPeakL = 0.0f;
        float outputPeakR = 0.0f;
        float inputRmsL = 0.0f;
        float inputRmsR = 0.0f;
        float outputRmsL = 0.0f;
        float outputRmsR = 0.0f;
        bool outputSilent = true;
    };

    struct EelVarInfo
    {
        std::string name;
        float value = 0.0f;
    };

    class DspEngineWrapper
    {
    public:
        static constexpr uint32_t kFixedBlockSize = 256u;

        DspEngineWrapper();
        ~DspEngineWrapper();

        DspEngineWrapper(const DspEngineWrapper&) = delete;
        DspEngineWrapper& operator=(const DspEngineWrapper&) = delete;

        void initialize(float sampleRate);
        void reset();
        void destroy();

        void setLogCallback(std::function<void(const char*)> cb);

        bool applyConfig(const DspConfig& cfg, bool forceAll = false, bool forceLiveprogReload = false);
        void setLiveprogFreeze(bool freeze);
        bool setEelVariable(const char* name, float value);
        std::vector<EelVarInfo> enumEelVariables();

        // Returns true if processed via libjamesdsp, false if passed through (lock busy or bypassed).
        bool processInterleaved(const float* in, float* out, uint32_t frames, uint32_t channels, ProcessMeters* meters = nullptr);

        uint32_t getLatencyFrames() const { return kFixedBlockSize; }
        float getSampleRate() const { return m_sampleRate; }
        bool isMasterEnabled() const { return m_masterEnabled; }

        int32_t getConvolverChannels() const { return m_convolverChannels; }
        int32_t getConvolverFrames() const { return m_convolverFrames; }
        int32_t getLiveprogStatus() const { return m_liveprogStatus; }
        std::string getLiveprogError() const;

        // Exposed for offline validation helpers
        static void ensureGlobalInit();

    private:
        static void onStdOut(const char* buf, void* userData);

        void applyLimiter(const DspConfig& cfg);
        void applyFirEq(const DspConfig& cfg);
        void applyGraphicEq(const DspConfig& cfg);
        void applyCompander(const DspConfig& cfg);
        void applyConvolver(const DspConfig& cfg);
        void applyVdc(const DspConfig& cfg);
        void applyStereoWide(const DspConfig& cfg);
        void applyCrossfeed(const DspConfig& cfg);
        void applyReverb(const DspConfig& cfg);
        void applyLiveprog(const DspConfig& cfg);

        void resetRingBuffersLocked();
        void processFixedBlockLocked();

        CRITICAL_SECTION m_dspLock;
        CRITICAL_SECTION m_metaLock;
        void* m_jdsp = nullptr; // JamesDSPLib* (kept opaque to avoid header pollution)
        bool m_initialized = false;
        float m_sampleRate = 48000.0f;
        volatile LONG m_masterEnabled = 1;
        volatile LONG m_liveprogFrozen = 0;

        // Fixed-block stereo ring buffer (invariant: inCount + outCount == kFixedBlockSize)
        float m_inRingL[kFixedBlockSize]{};
        float m_inRingR[kFixedBlockSize]{};
        float m_outRingL[kFixedBlockSize]{};
        float m_outRingR[kFixedBlockSize]{};
        uint32_t m_inCount = 0;
        uint32_t m_outReadPos = 0;
        uint32_t m_outCount = 0;

        DspConfig m_cache;
        bool m_hasCache = false;

        int32_t m_convolverChannels = -1;
        int32_t m_convolverFrames = -1;
        int32_t m_liveprogStatus = 0;
        std::string m_liveprogError;
        std::function<void(const char*)> m_logCallback;
    };
}
