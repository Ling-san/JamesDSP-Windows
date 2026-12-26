#pragma once

#include "../common/WinApoInterfaces.h"
#include "../common/IpcSharedState.h"
#include "../common/DspEngineWrapper.h"
#include <string>

void jdspApoTrace(const char* fmt, ...);

class INonDelegatingUnknown
{
public:
    virtual HRESULT STDMETHODCALLTYPE NonDelegatingQueryInterface(REFIID riid, void** ppv) = 0;
    virtual ULONG STDMETHODCALLTYPE NonDelegatingAddRef() = 0;
    virtual ULONG STDMETHODCALLTYPE NonDelegatingRelease() = 0;
};

class JamesDSPAPO final :
    public IAudioProcessingObject,
    public IAudioProcessingObjectConfiguration,
    public IAudioProcessingObjectRT,
    public IAudioSystemEffects2,
    public INonDelegatingUnknown
{
public:
    JamesDSPAPO(IUnknown* pUnkOuter, const CLSID& clsid);
    ~JamesDSPAPO();

    // IUnknown (delegating for COM aggregation)
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override;
    ULONG STDMETHODCALLTYPE AddRef() override;
    ULONG STDMETHODCALLTYPE Release() override;

    // INonDelegatingUnknown
    HRESULT STDMETHODCALLTYPE NonDelegatingQueryInterface(REFIID riid, void** ppv) override;
    ULONG STDMETHODCALLTYPE NonDelegatingAddRef() override;
    ULONG STDMETHODCALLTYPE NonDelegatingRelease() override;

    // IAudioProcessingObject
    HRESULT STDMETHODCALLTYPE Reset() override;
    HRESULT STDMETHODCALLTYPE GetLatency(HNSTIME* pTime) override;
    HRESULT STDMETHODCALLTYPE GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps) override;
    HRESULT STDMETHODCALLTYPE Initialize(UINT32 cbDataSize, BYTE* pbyData) override;
    HRESULT STDMETHODCALLTYPE IsInputFormatSupported(
        IAudioMediaType* pOppositeFormat,
        IAudioMediaType* pRequestedInputFormat,
        IAudioMediaType** ppSupportedInputFormat) override;
    HRESULT STDMETHODCALLTYPE IsOutputFormatSupported(
        IAudioMediaType* pOppositeFormat,
        IAudioMediaType* pRequestedOutputFormat,
        IAudioMediaType** ppSupportedOutputFormat) override;
    HRESULT STDMETHODCALLTYPE GetInputChannelCount(UINT32* pu32ChannelCount) override;

    // IAudioProcessingObjectConfiguration
    HRESULT STDMETHODCALLTYPE LockForProcess(
        UINT32 u32NumInputConnections,
        APO_CONNECTION_DESCRIPTOR** ppInputConnections,
        UINT32 u32NumOutputConnections,
        APO_CONNECTION_DESCRIPTOR** ppOutputConnections) override;
    HRESULT STDMETHODCALLTYPE UnlockForProcess() override;

    // IAudioProcessingObjectRT
    void STDMETHODCALLTYPE APOProcess(
        UINT32 u32NumInputConnections,
        APO_CONNECTION_PROPERTY** ppInputConnections,
        UINT32 u32NumOutputConnections,
        APO_CONNECTION_PROPERTY** ppOutputConnections) override;
    UINT32 STDMETHODCALLTYPE CalcInputFrames(UINT32 u32OutputFrameCount) override;
    UINT32 STDMETHODCALLTYPE CalcOutputFrames(UINT32 u32InputFrameCount) override;

    // IAudioSystemEffects2 (inherits IAudioSystemEffects)
    HRESULT STDMETHODCALLTYPE GetEffectsList(LPGUID* ppEffectsIds, UINT* pcEffects, HANDLE Event) override;

    static volatile LONG s_instanceCount;

private:
    static DWORD WINAPI ConfigWatcherProc(LPVOID param);
    void watcherLoop();
    void startWatcher();
    void stopWatcher();
    void resetChild();
    bool tryLoadChildApo(const std::wstring& endpointGuid, UINT32 cbDataSize, BYTE* pbyData);
    bool isSupportedFormat(const UNCOMPRESSEDAUDIOFORMAT& fmt) const;
    HRESULT suggestFormat(const UNCOMPRESSEDAUDIOFORMAT& requested, IAudioMediaType** ppSupported) const;

    volatile LONG m_refCount = 1;
    IUnknown* m_pUnkOuter = nullptr;
    CLSID m_clsid{};
    GUID m_processingMode{};
    bool m_isRawMode = false;
    bool m_isDiscoveryOnly = false;
    bool m_initialized = false;
    bool m_locked = false;

    uint32_t m_sampleRate = 48000;
    uint32_t m_channels = 2;
    uint32_t m_maxFrames = 1024;
    std::string m_endpointGuidUtf8;

    jdsp::DspEngineWrapper m_engine;
    jdsp::IpcSharedMemory m_ipc;

    // Optional ChildAPO chaining (for direct-efx / direct-mfx fallback mode)
    IAudioProcessingObject* m_childApo = nullptr;
    IAudioProcessingObjectConfiguration* m_childCfg = nullptr;
    IAudioProcessingObjectRT* m_childRt = nullptr;

    // Background config watcher
    HANDLE m_watcherStopEvent = nullptr;
    HANDLE m_watcherThread = nullptr;
    LONG m_lastConfigGen = -1;
    LONG m_lastReloadSeq = 0;
    LONG m_lastFreeze = 0;
    LONG m_lastEelVarSeq = 0;

    // High-res timer
    LARGE_INTEGER m_qpcFreq{};
    bool m_hasTail = false;
    bool m_loggedFirstAudio = false;
};
