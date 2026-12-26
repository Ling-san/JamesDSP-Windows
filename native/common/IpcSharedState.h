#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdint>
#include <string>

static constexpr uint32_t JDSP_IPC_MAGIC   = 0x4A445350u; // 'JDSP'
static constexpr uint32_t JDSP_IPC_VERSION = 1u;
static constexpr uint32_t JDSP_LOG_RING_SIZE = 4096u;

#pragma pack(push, 8)
struct JamesDspIpcState
{
    // Header & commands (GUI -> APO)
    uint32_t magic;
    uint32_t version;
    volatile LONG configGeneration;
    volatile LONG reloadLiveprogSeq;
    volatile LONG liveprogFreeze;
    volatile LONG eelVarCmdSeq;
    char eelVarName[64];
    float eelVarValue;
    uint32_t _pad0;

    // Telemetry (APO -> GUI)
    volatile LONG heartbeat;
    uint32_t _pad1;
    int64_t lastAudioTickMs;
    volatile LONG activeInstances;
    uint32_t sampleRate;
    uint32_t channelCount;
    uint32_t blockSize;
    uint32_t masterEnabled;
    float inputPeakL;
    float inputPeakR;
    float outputPeakL;
    float outputPeakR;
    float inputRmsL;
    float inputRmsR;
    float outputRmsL;
    float outputRmsR;
    uint32_t lastProcessUs;
    int32_t convolverChannels;
    int32_t convolverFrames;
    int32_t liveprogStatus;
    char liveprogError[256];
    char activeEndpointGuid[64];
    volatile LONG logWriteSeq;
    char logRing[JDSP_LOG_RING_SIZE];
};
#pragma pack(pop)

// Ensure deterministic binary ABI across C++ and C#
static_assert(sizeof(JamesDspIpcState) == 4600, "JamesDspIpcState size mismatch");

namespace jdsp
{
    std::wstring getDataDirectory();
    std::wstring getAudioConfPath();
    std::wstring getIpcFilePath();
    std::wstring getPresetsDirectory();
    std::wstring getAssetsDirectory();

    class IpcSharedMemory
    {
    public:
        IpcSharedMemory() = default;
        ~IpcSharedMemory();

        IpcSharedMemory(const IpcSharedMemory&) = delete;
        IpcSharedMemory& operator=(const IpcSharedMemory&) = delete;

        bool openOrCreate();
        void close();
        bool isOpen() const { return m_state != nullptr; }
        JamesDspIpcState* state() { return m_state; }
        const JamesDspIpcState* state() const { return m_state; }

        void appendLog(const char* text);

    private:
        HANDLE m_file = INVALID_HANDLE_VALUE;
        HANDLE m_mapping = nullptr;
        JamesDspIpcState* m_state = nullptr;
    };
}
