#include "JamesDSPAPO.h"
#include "../common/DspConfig.h"
#include <algorithm>
#include <cstdarg>
#include <cstring>
#include <cstdio>
#include <vector>

volatile LONG JamesDSPAPO::s_instanceCount = 0;

static SRWLOCK g_traceLock = SRWLOCK_INIT;

void jdspApoTrace(const char* fmt, ...)
{
    if (!fmt) return;
    char msg[512]{};
    va_list ap;
    va_start(ap, fmt);
    std::vsnprintf(msg, sizeof(msg), fmt, ap);
    va_end(ap);

    SYSTEMTIME st{};
    GetLocalTime(&st);
    char line[640]{};
    int len = std::snprintf(line, sizeof(line), "%04u-%02u-%02u %02u:%02u:%02u.%03u [pid=%lu] %s\r\n",
        st.wYear, st.wMonth, st.wDay, st.wHour, st.wMinute, st.wSecond, st.wMilliseconds,
        static_cast<unsigned long>(GetCurrentProcessId()), msg);
    if (len <= 0) return;
    if (len >= static_cast<int>(sizeof(line))) len = static_cast<int>(sizeof(line)) - 1;

    AcquireSRWLockExclusive(&g_traceLock);
    std::wstring path = jdsp::getDataDirectory() + L"\\apo_trace.log";
    HANDLE h = CreateFileW(
        path.c_str(),
        FILE_APPEND_DATA | FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
        nullptr,
        OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (h != INVALID_HANDLE_VALUE)
    {
        LARGE_INTEGER sz{};
        if (GetFileSizeEx(h, &sz) && sz.QuadPart > 65536)
        {
            CloseHandle(h);
            h = CreateFileW(
                path.c_str(),
                GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                nullptr,
                CREATE_ALWAYS,
                FILE_ATTRIBUTE_NORMAL,
                nullptr);
        }
        if (h != INVALID_HANDLE_VALUE)
        {
            DWORD written = 0;
            WriteFile(h, line, static_cast<DWORD>(len), &written, nullptr);
            CloseHandle(h);
        }
    }
    ReleaseSRWLockExclusive(&g_traceLock);
}

static std::string wideToUtf8(const wchar_t* ws)
{
    if (!ws || !*ws) return {};
    int n = WideCharToMultiByte(CP_UTF8, 0, ws, -1, nullptr, 0, nullptr, nullptr);
    if (n <= 1) return {};
    std::string out(static_cast<size_t>(n - 1), '\0');
    WideCharToMultiByte(CP_UTF8, 0, ws, -1, out.data(), n - 1, nullptr, nullptr);
    return out;
}

static bool readRegString(HKEY root, const std::wstring& subKey, const std::wstring& valueName, std::wstring& out)
{
    HKEY hk = nullptr;
    if (RegOpenKeyExW(root, subKey.c_str(), 0, KEY_QUERY_VALUE | KEY_WOW64_64KEY, &hk) != ERROR_SUCCESS)
        return false;
    DWORD type = 0;
    DWORD bytes = 0;
    LSTATUS st = RegQueryValueExW(hk, valueName.c_str(), nullptr, &type, nullptr, &bytes);
    if (st != ERROR_SUCCESS || type != REG_SZ || bytes < sizeof(wchar_t))
    {
        RegCloseKey(hk);
        return false;
    }
    std::wstring buf(bytes / sizeof(wchar_t) + 1, L'\0');
    st = RegQueryValueExW(hk, valueName.c_str(), nullptr, &type, reinterpret_cast<BYTE*>(buf.data()), &bytes);
    RegCloseKey(hk);
    if (st != ERROR_SUCCESS) return false;
    size_t nul = buf.find(L'\0');
    if (nul != std::wstring::npos) buf.resize(nul);
    out = std::move(buf);
    return !out.empty();
}

JamesDSPAPO::JamesDSPAPO(IUnknown* pUnkOuter, const CLSID& clsid)
    : m_clsid(clsid), m_processingMode(JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT)
{
    m_pUnkOuter = pUnkOuter ? pUnkOuter : reinterpret_cast<IUnknown*>(static_cast<INonDelegatingUnknown*>(this));
    QueryPerformanceFrequency(&m_qpcFreq);
    InterlockedIncrement(&s_instanceCount);
}

JamesDSPAPO::~JamesDSPAPO()
{
    stopWatcher();
    resetChild();
    if (m_ipc.isOpen() && m_ipc.state() && !m_isDiscoveryOnly)
    {
        InterlockedDecrement(&m_ipc.state()->activeInstances);
    }
    m_ipc.close();
    m_engine.destroy();
    InterlockedDecrement(&s_instanceCount);
}

// IUnknown (delegating)
HRESULT STDMETHODCALLTYPE JamesDSPAPO::QueryInterface(REFIID riid, void** ppv)
{
    return m_pUnkOuter->QueryInterface(riid, ppv);
}

ULONG STDMETHODCALLTYPE JamesDSPAPO::AddRef()
{
    return m_pUnkOuter->AddRef();
}

ULONG STDMETHODCALLTYPE JamesDSPAPO::Release()
{
    return m_pUnkOuter->Release();
}

// INonDelegatingUnknown
HRESULT STDMETHODCALLTYPE JamesDSPAPO::NonDelegatingQueryInterface(REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    if (IsEqualIID(riid, IID_IUnknown))
        *ppv = static_cast<INonDelegatingUnknown*>(this);
    else if (IsEqualIID(riid, IID_IAudioProcessingObject_Local))
        *ppv = static_cast<IAudioProcessingObject*>(this);
    else if (IsEqualIID(riid, IID_IAudioProcessingObjectConfiguration_Local))
        *ppv = static_cast<IAudioProcessingObjectConfiguration*>(this);
    else if (IsEqualIID(riid, IID_IAudioProcessingObjectRT_Local))
        *ppv = static_cast<IAudioProcessingObjectRT*>(this);
    else if (IsEqualIID(riid, IID_IAudioSystemEffects_Local))
        *ppv = static_cast<IAudioSystemEffects*>(this);
    else if (IsEqualIID(riid, IID_IAudioSystemEffects2_Local))
        *ppv = static_cast<IAudioSystemEffects2*>(this);
    else
    {
        *ppv = nullptr;
        return E_NOINTERFACE;
    }
    reinterpret_cast<IUnknown*>(*ppv)->AddRef();
    return S_OK;
}

ULONG STDMETHODCALLTYPE JamesDSPAPO::NonDelegatingAddRef()
{
    return static_cast<ULONG>(InterlockedIncrement(&m_refCount));
}

ULONG STDMETHODCALLTYPE JamesDSPAPO::NonDelegatingRelease()
{
    LONG c = InterlockedDecrement(&m_refCount);
    if (c == 0)
    {
        delete this;
        return 0;
    }
    return static_cast<ULONG>(c);
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::Reset()
{
    if (m_childApo)
        m_childApo->Reset();
    m_engine.reset();
    m_hasTail = false;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::GetLatency(HNSTIME* pTime)
{
    if (!pTime) return E_POINTER;
    if (!m_locked) return APOERR_ALREADY_UNLOCKED;

    HNSTIME childLat = 0;
    if (m_childApo)
        m_childApo->GetLatency(&childLat);

    if (m_isRawMode || m_isDiscoveryOnly)
    {
        *pTime = childLat;
        return S_OK;
    }

    double fs = (m_sampleRate > 0) ? static_cast<double>(m_sampleRate) : 48000.0;
    HNSTIME ourLat = static_cast<HNSTIME>((static_cast<double>(m_engine.getLatencyFrames()) * 10000000.0) / fs + 0.5);
    *pTime = childLat + ourLat;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::GetRegistrationProperties(APO_REG_PROPERTIES** ppRegProps)
{
    if (!ppRegProps) return E_POINTER;
    *ppRegProps = nullptr;

    APO_REG_PROPERTIES* props = static_cast<APO_REG_PROPERTIES*>(CoTaskMemAlloc(sizeof(APO_REG_PROPERTIES)));
    if (!props) return E_OUTOFMEMORY;
    std::memset(props, 0, sizeof(APO_REG_PROPERTIES));

    props->clsid = m_clsid;
    props->Flags = static_cast<APO_FLAG>(
        APO_FLAG_INPLACE |
        APO_FLAG_FRAMESPERSECOND_MUST_MATCH |
        APO_FLAG_BITSPERSAMPLE_MUST_MATCH);

    const wchar_t* friendly = L"JamesDSP for Windows EFX";
    if (IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_MFX))
        friendly = L"JamesDSP for Windows MFX";
    else if (IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_SFX))
        friendly = L"JamesDSP for Windows SFX";

    wcsncpy_s(props->szFriendlyName, 256, friendly, _TRUNCATE);
    wcsncpy_s(props->szCopyrightInfo, 256, L"JamesDSP for Windows (GPLv2)", _TRUNCATE);
    props->u32MajorVersion = 1;
    props->u32MinorVersion = 0;
    props->u32MinInputConnections = 1;
    props->u32MaxInputConnections = 1;
    props->u32MinOutputConnections = 1;
    props->u32MaxOutputConnections = 1;
    props->u32MaxInstances = 0xFFFFFFFFu;
    props->u32NumAPOInterfaces = 1;
    props->iidAPOInterfaceList[0] = IID_IAudioProcessingObject_Local;

    *ppRegProps = props;
    return S_OK;
}

void JamesDSPAPO::resetChild()
{
    if (m_childRt) { m_childRt->Release(); m_childRt = nullptr; }
    if (m_childCfg) { m_childCfg->Release(); m_childCfg = nullptr; }
    if (m_childApo) { m_childApo->Release(); m_childApo = nullptr; }
}

bool JamesDSPAPO::tryLoadChildApo(const std::wstring& endpointGuid, UINT32 cbDataSize, BYTE* pbyData)
{
    if (endpointGuid.empty()) return false;
    const wchar_t* valueName = L"EFXChild";
    if (IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_MFX)) valueName = L"MFXChild";
    else if (IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_SFX)) valueName = L"SFXChild";

    std::wstring childStr;
    if (!readRegString(HKEY_LOCAL_MACHINE, L"SOFTWARE\\JamesDSP\\ChildAPOs\\" + endpointGuid, valueName, childStr))
        return false;

    const std::string childUtf8 = wideToUtf8(childStr.c_str());
    if (!pbyData || cbDataSize < sizeof(APOInitBaseStruct))
    {
        jdspApoTrace("tryLoadChildApo invalid init buffer child=%s cb=%u", childUtf8.c_str(), cbDataSize);
        return false;
    }

    CLSID childClsid{};
    HRESULT hr = CLSIDFromString(childStr.c_str(), &childClsid);
    if (FAILED(hr))
    {
        jdspApoTrace("tryLoadChildApo CLSIDFromString failed child=%s hr=0x%08lX",
            childUtf8.c_str(), static_cast<unsigned long>(hr));
        return false;
    }

    // Guard against accidental self-recursion
    if (IsEqualCLSID(childClsid, CLSID_JamesDSPAPO_EFX) ||
        IsEqualCLSID(childClsid, CLSID_JamesDSPAPO_MFX) ||
        IsEqualCLSID(childClsid, CLSID_JamesDSPAPO_SFX))
    {
        jdspApoTrace("tryLoadChildApo blocked self-recursion child=%s", childUtf8.c_str());
        return false;
    }

    hr = CoCreateInstance(childClsid, nullptr, CLSCTX_INPROC_SERVER, IID_IAudioProcessingObject_Local, reinterpret_cast<void**>(&m_childApo));
    if (FAILED(hr))
    {
        jdspApoTrace("tryLoadChildApo CoCreateInstance failed child=%s hr=0x%08lX",
            childUtf8.c_str(), static_cast<unsigned long>(hr));
        resetChild();
        return false;
    }

    HRESULT hrCfg = m_childApo->QueryInterface(IID_IAudioProcessingObjectConfiguration_Local, reinterpret_cast<void**>(&m_childCfg));
    HRESULT hrRt = m_childApo->QueryInterface(IID_IAudioProcessingObjectRT_Local, reinterpret_cast<void**>(&m_childRt));
    if (FAILED(hrCfg) || FAILED(hrRt))
    {
        jdspApoTrace("tryLoadChildApo QueryInterface failed child=%s hrCfg=0x%08lX hrRt=0x%08lX",
            childUtf8.c_str(), static_cast<unsigned long>(hrCfg), static_cast<unsigned long>(hrRt));
        resetChild();
        return false;
    }

    std::vector<BYTE> childData(pbyData, pbyData + cbDataSize);
    reinterpret_cast<APOInitBaseStruct*>(childData.data())->clsid = childClsid;

    hr = m_childApo->Initialize(cbDataSize, childData.data());
    if (FAILED(hr))
    {
        jdspApoTrace("tryLoadChildApo Initialize failed child=%s hr=0x%08lX",
            childUtf8.c_str(), static_cast<unsigned long>(hr));
        resetChild();
        return false;
    }

    jdspApoTrace("tryLoadChildApo succeeded child=%s cb=%u", childUtf8.c_str(), cbDataSize);
    return true;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::Initialize(UINT32 cbDataSize, BYTE* pbyData)
{
    if (m_initialized) return APOERR_ALREADY_INITIALIZED;
    if (!pbyData || cbDataSize == 0) return E_POINTER;

    IPropertyStore* pEndpointProps = nullptr;
    if (cbDataSize >= sizeof(APOInitSystemEffects2))
    {
        auto* init2 = reinterpret_cast<APOInitSystemEffects2*>(pbyData);
        if (!IsEqualCLSID(init2->APOInit.clsid, m_clsid))
        {
            jdspApoTrace("Initialize CLSID mismatch (cb=%u)", cbDataSize);
            return APOERR_INVALID_APO_CLSID;
        }
        pEndpointProps = init2->pAPOEndpointProperties;
        m_processingMode = init2->AudioProcessingMode;
        m_isDiscoveryOnly = (init2->InitializeForDiscoveryOnly != FALSE);
    }
    else if (cbDataSize >= sizeof(APOInitSystemEffects))
    {
        auto* init = reinterpret_cast<APOInitSystemEffects*>(pbyData);
        if (!IsEqualCLSID(init->APOInit.clsid, m_clsid))
        {
            jdspApoTrace("Initialize CLSID mismatch (legacy cb=%u)", cbDataSize);
            return APOERR_INVALID_APO_CLSID;
        }
        pEndpointProps = init->pAPOEndpointProperties;
        m_processingMode = JDSP_AUDIO_SIGNALPROCESSINGMODE_DEFAULT;
        m_isDiscoveryOnly = false;
    }
    else
    {
        jdspApoTrace("Initialize E_INVALIDARG (cb=%u)", cbDataSize);
        return E_INVALIDARG;
    }

    m_isRawMode = (IsEqualGUID(m_processingMode, JDSP_AUDIO_SIGNALPROCESSINGMODE_RAW) != 0);

    std::wstring endpointGuid;
    if (pEndpointProps)
    {
        PROPVARIANT var;
        PropVariantInit(&var);
        if (SUCCEEDED(pEndpointProps->GetValue(JDSP_PKEY_AudioEndpoint_GUID, &var)) &&
            var.vt == VT_LPWSTR && var.pwszVal)
        {
            endpointGuid = var.pwszVal;
            m_endpointGuidUtf8 = wideToUtf8(var.pwszVal);
        }
        PropVariantClear(&var);
    }

    bool ipcOk = false;
    DWORD ipcErr = 0;
    if (!m_isDiscoveryOnly && !m_isRawMode)
    {
        tryLoadChildApo(endpointGuid, cbDataSize, pbyData);
        if (m_ipc.openOrCreate() && m_ipc.state())
        {
            ipcOk = true;
            InterlockedIncrement(&m_ipc.state()->activeInstances);
            if (!m_endpointGuidUtf8.empty())
            {
                std::strncpy(m_ipc.state()->activeEndpointGuid, m_endpointGuidUtf8.c_str(), sizeof(m_ipc.state()->activeEndpointGuid) - 1);
                m_ipc.state()->activeEndpointGuid[sizeof(m_ipc.state()->activeEndpointGuid) - 1] = '\0';
            }
        }
        else
        {
            ipcErr = GetLastError();
        }
    }

    const char* role = IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_MFX) ? "MFX" :
                       (IsEqualCLSID(m_clsid, CLSID_JamesDSPAPO_SFX) ? "SFX" : "EFX");
    jdspApoTrace("Initialize role=%s cb=%u discovery=%d raw=%d ep=%s ipcOk=%d ipcErr=%lu",
        role, cbDataSize, m_isDiscoveryOnly ? 1 : 0, m_isRawMode ? 1 : 0,
        m_endpointGuidUtf8.c_str(), ipcOk ? 1 : 0, static_cast<unsigned long>(ipcErr));

    m_initialized = true;
    return S_OK;
}

bool JamesDSPAPO::isSupportedFormat(const UNCOMPRESSEDAUDIOFORMAT& fmt) const
{
    if (!IsEqualGUID(fmt.guidFormatType, JDSP_KSDATAFORMAT_SUBTYPE_IEEE_FLOAT))
        return false;
    if (fmt.dwBytesPerSampleContainer != 4 || fmt.dwValidBitsPerSample != 32)
        return false;
    if (fmt.dwSamplesPerFrame < 1 || fmt.dwSamplesPerFrame > 32)
        return false;
    if (fmt.fFramesPerSecond < 8000.0f || fmt.fFramesPerSecond > 384000.0f)
        return false;
    return true;
}

HRESULT JamesDSPAPO::suggestFormat(const UNCOMPRESSEDAUDIOFORMAT& requested, IAudioMediaType** ppSupported) const
{
    if (!ppSupported) return E_POINTER;
    UNCOMPRESSEDAUDIOFORMAT sugg = requested;
    sugg.guidFormatType = JDSP_KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
    sugg.dwBytesPerSampleContainer = 4;
    sugg.dwValidBitsPerSample = 32;
    if (sugg.dwSamplesPerFrame < 1) sugg.dwSamplesPerFrame = 2;
    if (sugg.dwSamplesPerFrame > 32) sugg.dwSamplesPerFrame = 2;
    if (sugg.fFramesPerSecond < 8000.0f || sugg.fFramesPerSecond > 384000.0f)
        sugg.fFramesPerSecond = 48000.0f;
    return SimpleAudioMediaType::Create(sugg, ppSupported);
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::IsInputFormatSupported(
    IAudioMediaType* pOppositeFormat,
    IAudioMediaType* pRequestedInputFormat,
    IAudioMediaType** ppSupportedInputFormat)
{
    if (!pRequestedInputFormat || !ppSupportedInputFormat) return E_POINTER;
    *ppSupportedInputFormat = nullptr;

    UNCOMPRESSEDAUDIOFORMAT req{};
    HRESULT hr = pRequestedInputFormat->GetUncompressedAudioFormat(&req);
    if (FAILED(hr)) return hr;

    if (m_childApo)
    {
        HRESULT chr = m_childApo->IsInputFormatSupported(pOppositeFormat, pRequestedInputFormat, ppSupportedInputFormat);
        if (FAILED(chr)) resetChild();
        else return chr;
    }

    if (pOppositeFormat)
    {
        UNCOMPRESSEDAUDIOFORMAT opp{};
        if (SUCCEEDED(pOppositeFormat->GetUncompressedAudioFormat(&opp)))
        {
            if (isSupportedFormat(req) &&
                opp.dwSamplesPerFrame == req.dwSamplesPerFrame &&
                opp.fFramesPerSecond == req.fFramesPerSecond &&
                opp.dwBytesPerSampleContainer == req.dwBytesPerSampleContainer)
            {
                pRequestedInputFormat->AddRef();
                *ppSupportedInputFormat = pRequestedInputFormat;
                return S_OK;
            }
            if (isSupportedFormat(opp))
            {
                return SimpleAudioMediaType::Create(opp, ppSupportedInputFormat) == S_OK ? S_FALSE : E_OUTOFMEMORY;
            }
        }
    }

    if (isSupportedFormat(req))
    {
        pRequestedInputFormat->AddRef();
        *ppSupportedInputFormat = pRequestedInputFormat;
        return S_OK;
    }

    jdspApoTrace("IsInputFormatSupported suggest (sr=%.0f ch=%u container=%u bits=%u)",
        req.fFramesPerSecond, req.dwSamplesPerFrame, req.dwBytesPerSampleContainer, req.dwValidBitsPerSample);
    return SUCCEEDED(suggestFormat(req, ppSupportedInputFormat)) ? S_FALSE : E_OUTOFMEMORY;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::IsOutputFormatSupported(
    IAudioMediaType* pOppositeFormat,
    IAudioMediaType* pRequestedOutputFormat,
    IAudioMediaType** ppSupportedOutputFormat)
{
    if (!pRequestedOutputFormat || !ppSupportedOutputFormat) return E_POINTER;
    *ppSupportedOutputFormat = nullptr;

    UNCOMPRESSEDAUDIOFORMAT req{};
    HRESULT hr = pRequestedOutputFormat->GetUncompressedAudioFormat(&req);
    if (FAILED(hr)) return hr;

    if (m_childApo)
    {
        HRESULT chr = m_childApo->IsOutputFormatSupported(pOppositeFormat, pRequestedOutputFormat, ppSupportedOutputFormat);
        if (FAILED(chr)) resetChild();
        else return chr;
    }

    if (pOppositeFormat)
    {
        UNCOMPRESSEDAUDIOFORMAT opp{};
        if (SUCCEEDED(pOppositeFormat->GetUncompressedAudioFormat(&opp)))
        {
            if (isSupportedFormat(req) &&
                opp.dwSamplesPerFrame == req.dwSamplesPerFrame &&
                opp.fFramesPerSecond == req.fFramesPerSecond &&
                opp.dwBytesPerSampleContainer == req.dwBytesPerSampleContainer)
            {
                pRequestedOutputFormat->AddRef();
                *ppSupportedOutputFormat = pRequestedOutputFormat;
                return S_OK;
            }
            if (isSupportedFormat(opp))
            {
                return SimpleAudioMediaType::Create(opp, ppSupportedOutputFormat) == S_OK ? S_FALSE : E_OUTOFMEMORY;
            }
        }
    }

    if (isSupportedFormat(req))
    {
        pRequestedOutputFormat->AddRef();
        *ppSupportedOutputFormat = pRequestedOutputFormat;
        return S_OK;
    }

    jdspApoTrace("IsOutputFormatSupported suggest (sr=%.0f ch=%u container=%u bits=%u)",
        req.fFramesPerSecond, req.dwSamplesPerFrame, req.dwBytesPerSampleContainer, req.dwValidBitsPerSample);
    return SUCCEEDED(suggestFormat(req, ppSupportedOutputFormat)) ? S_FALSE : E_OUTOFMEMORY;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::GetInputChannelCount(UINT32* pu32ChannelCount)
{
    if (!pu32ChannelCount) return E_POINTER;
    if (!m_locked) return APOERR_ALREADY_UNLOCKED;
    *pu32ChannelCount = m_channels;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::LockForProcess(
    UINT32 u32NumInputConnections,
    APO_CONNECTION_DESCRIPTOR** ppInputConnections,
    UINT32 u32NumOutputConnections,
    APO_CONNECTION_DESCRIPTOR** ppOutputConnections)
{
    if (!m_initialized) return APOERR_NOT_INITIALIZED;
    if (m_locked) return APOERR_APO_LOCKED;
    if (u32NumInputConnections != 1 || u32NumOutputConnections != 1)
        return APOERR_NUM_CONNECTIONS_INVALID;
    if (!ppInputConnections || !ppOutputConnections || !ppInputConnections[0] || !ppOutputConnections[0])
        return E_POINTER;
    if (!ppInputConnections[0]->pFormat || !ppOutputConnections[0]->pFormat)
        return APOERR_INVALID_CONNECTION_FORMAT;

    UNCOMPRESSEDAUDIOFORMAT inFmt{};
    UNCOMPRESSEDAUDIOFORMAT outFmt{};
    HRESULT hr = ppInputConnections[0]->pFormat->GetUncompressedAudioFormat(&inFmt);
    if (FAILED(hr)) return hr;
    hr = ppOutputConnections[0]->pFormat->GetUncompressedAudioFormat(&outFmt);
    if (FAILED(hr)) return hr;

    if (!isSupportedFormat(inFmt) || !isSupportedFormat(outFmt))
        return APOERR_FORMAT_NOT_SUPPORTED;
    if (inFmt.dwSamplesPerFrame != outFmt.dwSamplesPerFrame ||
        inFmt.fFramesPerSecond != outFmt.fFramesPerSecond)
        return APOERR_INVALID_CONNECTION_FORMAT;

    if (m_childCfg)
    {
        HRESULT chr = m_childCfg->LockForProcess(u32NumInputConnections, ppInputConnections, u32NumOutputConnections, ppOutputConnections);
        if (FAILED(chr)) resetChild();
    }

    m_sampleRate = static_cast<uint32_t>(outFmt.fFramesPerSecond + 0.5f);
    m_channels = outFmt.dwSamplesPerFrame;
    m_maxFrames = (std::max)(ppInputConnections[0]->u32MaxFrameCount, ppOutputConnections[0]->u32MaxFrameCount);
    m_hasTail = false;
    m_loggedFirstAudio = false;
    jdspApoTrace("LockForProcess sr=%u ch=%u maxFrames=%u raw=%d discovery=%d ep=%s",
        m_sampleRate, m_channels, m_maxFrames, m_isRawMode ? 1 : 0, m_isDiscoveryOnly ? 1 : 0,
        m_endpointGuidUtf8.c_str());

    if (!m_isRawMode && !m_isDiscoveryOnly)
    {
        m_engine.setLogCallback([this](const char* msg) {
            if (m_ipc.isOpen()) m_ipc.appendLog(msg);
        });
        m_engine.initialize(static_cast<float>(m_sampleRate));

        jdsp::DspConfig initialCfg = jdsp::DspConfig::loadFromFile(jdsp::getAudioConfPath());
        m_engine.applyConfig(initialCfg, true, true);

        if (m_ipc.openOrCreate() && m_ipc.state())
        {
            JamesDspIpcState* s = m_ipc.state();
            s->sampleRate = m_sampleRate;
            s->channelCount = m_channels;
            s->blockSize = jdsp::DspEngineWrapper::kFixedBlockSize;
            s->masterEnabled = m_engine.isMasterEnabled() ? 1u : 0u;
            s->convolverChannels = m_engine.getConvolverChannels();
            s->convolverFrames = m_engine.getConvolverFrames();
            s->liveprogStatus = m_engine.getLiveprogStatus();
            std::string lpErr = m_engine.getLiveprogError();
            std::strncpy(s->liveprogError, lpErr.c_str(), sizeof(s->liveprogError) - 1);
            s->liveprogError[sizeof(s->liveprogError) - 1] = '\0';

            m_lastConfigGen = InterlockedCompareExchange(&s->configGeneration, 0, 0);
            m_lastReloadSeq = InterlockedCompareExchange(&s->reloadLiveprogSeq, 0, 0);
            m_lastFreeze = InterlockedCompareExchange(&s->liveprogFreeze, 0, 0);
            m_lastEelVarSeq = InterlockedCompareExchange(&s->eelVarCmdSeq, 0, 0);
        }

        startWatcher();
    }

    m_locked = true;
    return S_OK;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::UnlockForProcess()
{
    if (!m_locked) return APOERR_ALREADY_UNLOCKED;
    jdspApoTrace("UnlockForProcess ep=%s", m_endpointGuidUtf8.c_str());
    stopWatcher();
    if (m_childCfg)
        m_childCfg->UnlockForProcess();
    m_locked = false;
    return S_OK;
}

void JamesDSPAPO::startWatcher()
{
    stopWatcher();
    m_watcherStopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!m_watcherStopEvent) return;
    m_watcherThread = CreateThread(nullptr, 0, &JamesDSPAPO::ConfigWatcherProc, this, 0, nullptr);
}

void JamesDSPAPO::stopWatcher()
{
    if (m_watcherStopEvent)
    {
        SetEvent(m_watcherStopEvent);
    }
    if (m_watcherThread)
    {
        WaitForSingleObject(m_watcherThread, 3000);
        CloseHandle(m_watcherThread);
        m_watcherThread = nullptr;
    }
    if (m_watcherStopEvent)
    {
        CloseHandle(m_watcherStopEvent);
        m_watcherStopEvent = nullptr;
    }
}

DWORD WINAPI JamesDSPAPO::ConfigWatcherProc(LPVOID param)
{
    static_cast<JamesDSPAPO*>(param)->watcherLoop();
    return 0;
}

void JamesDSPAPO::watcherLoop()
{
    while (WaitForSingleObject(m_watcherStopEvent, 20) == WAIT_TIMEOUT)
    {
        if (!m_ipc.isOpen())
        {
            m_ipc.openOrCreate();
            continue;
        }
        JamesDspIpcState* s = m_ipc.state();
        if (!s) continue;

        LONG gen = InterlockedCompareExchange(&s->configGeneration, 0, 0);
        LONG reloadSeq = InterlockedCompareExchange(&s->reloadLiveprogSeq, 0, 0);
        LONG freezeVal = InterlockedCompareExchange(&s->liveprogFreeze, 0, 0);
        LONG eelSeq = InterlockedCompareExchange(&s->eelVarCmdSeq, 0, 0);

        if (gen != m_lastConfigGen || reloadSeq != m_lastReloadSeq)
        {
            bool forceReload = (reloadSeq != m_lastReloadSeq);
            m_lastConfigGen = gen;
            m_lastReloadSeq = reloadSeq;

            jdsp::DspConfig cfg = jdsp::DspConfig::loadFromFile(jdsp::getAudioConfPath());
            m_engine.applyConfig(cfg, false, forceReload);

            s->masterEnabled = m_engine.isMasterEnabled() ? 1u : 0u;
            s->convolverChannels = m_engine.getConvolverChannels();
            s->convolverFrames = m_engine.getConvolverFrames();
            s->liveprogStatus = m_engine.getLiveprogStatus();
            std::string lpErr = m_engine.getLiveprogError();
            std::strncpy(s->liveprogError, lpErr.c_str(), sizeof(s->liveprogError) - 1);
            s->liveprogError[sizeof(s->liveprogError) - 1] = '\0';
        }

        if (freezeVal != m_lastFreeze)
        {
            m_lastFreeze = freezeVal;
            m_engine.setLiveprogFreeze(freezeVal != 0);
        }

        if (eelSeq != m_lastEelVarSeq)
        {
            m_lastEelVarSeq = eelSeq;
            char nameCopy[64]{};
            std::memcpy(nameCopy, s->eelVarName, sizeof(nameCopy) - 1);
            nameCopy[sizeof(nameCopy) - 1] = '\0';
            float valCopy = s->eelVarValue;
            if (nameCopy[0] != '\0')
            {
                m_engine.setEelVariable(nameCopy, valCopy);
            }
        }
    }
}

void STDMETHODCALLTYPE JamesDSPAPO::APOProcess(
    UINT32 u32NumInputConnections,
    APO_CONNECTION_PROPERTY** ppInputConnections,
    UINT32 u32NumOutputConnections,
    APO_CONNECTION_PROPERTY** ppOutputConnections)
{
    if (!m_locked || u32NumInputConnections == 0 || u32NumOutputConnections == 0)
        return;
    if (!ppInputConnections || !ppOutputConnections || !ppInputConnections[0] || !ppOutputConnections[0])
        return;

    APO_CONNECTION_PROPERTY* inConn = ppInputConnections[0];
    APO_CONNECTION_PROPERTY* outConn = ppOutputConnections[0];
    const UINT32 frames = inConn->u32ValidFrameCount;

    if (inConn->u32BufferFlags == BUFFER_INVALID)
    {
        outConn->u32BufferFlags = BUFFER_INVALID;
        outConn->u32ValidFrameCount = 0;
        return;
    }

    float* inBuf = reinterpret_cast<float*>(inConn->pBuffer);
    float* outBuf = reinterpret_cast<float*>(outConn->pBuffer);
    if (!inBuf || !outBuf)
        return;

    if (inConn->u32BufferFlags == BUFFER_SILENT)
    {
        std::memset(inBuf, 0, static_cast<size_t>(frames) * m_channels * sizeof(float));
    }

    float* processSrc = inBuf;
    if (m_childRt)
    {
        m_childRt->APOProcess(u32NumInputConnections, ppInputConnections, u32NumOutputConnections, ppOutputConnections);
        processSrc = outBuf;
    }

    if (m_isRawMode || m_isDiscoveryOnly || frames == 0)
    {
        if (outBuf != processSrc && frames > 0)
            std::memcpy(outBuf, processSrc, static_cast<size_t>(frames) * m_channels * sizeof(float));
        outConn->u32ValidFrameCount = frames;
        outConn->u32BufferFlags = inConn->u32BufferFlags;
        return;
    }

    // If input is silent AND there is no audible tail remaining, fast-path silent flag
    if (inConn->u32BufferFlags == BUFFER_SILENT && !m_hasTail)
    {
        if (outBuf != processSrc)
            std::memset(outBuf, 0, static_cast<size_t>(frames) * m_channels * sizeof(float));
        outConn->u32ValidFrameCount = frames;
        outConn->u32BufferFlags = BUFFER_SILENT;
        if (m_ipc.state())
        {
            JamesDspIpcState* s = m_ipc.state();
            s->inputPeakL = s->inputPeakR = 0.0f;
            s->outputPeakL = s->outputPeakR = 0.0f;
            s->inputRmsL = s->inputRmsR = 0.0f;
            s->outputRmsL = s->outputRmsR = 0.0f;
            s->lastAudioTickMs = static_cast<int64_t>(GetTickCount64());
            InterlockedIncrement(&s->heartbeat);
        }
        return;
    }

    LARGE_INTEGER t0{}, t1{};
    QueryPerformanceCounter(&t0);

    jdsp::ProcessMeters meters{};
    m_engine.processInterleaved(processSrc, outBuf, frames, m_channels, &meters);

    QueryPerformanceCounter(&t1);
    uint32_t procUs = 0;
    if (m_qpcFreq.QuadPart > 0)
    {
        procUs = static_cast<uint32_t>(((t1.QuadPart - t0.QuadPart) * 1000000LL) / m_qpcFreq.QuadPart);
    }

    m_hasTail = !meters.outputSilent;
    outConn->u32ValidFrameCount = frames;
    outConn->u32BufferFlags = (inConn->u32BufferFlags == BUFFER_SILENT && !m_hasTail) ? BUFFER_SILENT : BUFFER_VALID;

    if (!m_loggedFirstAudio && frames > 0 && inConn->u32BufferFlags == BUFFER_VALID)
    {
        m_loggedFirstAudio = true;
        jdspApoTrace("APOProcess first valid frame: frames=%u inPeakL=%.4f outPeakL=%.4f procUs=%u",
            frames, meters.inputPeakL, meters.outputPeakL, procUs);
    }

    if (m_ipc.state())
    {
        JamesDspIpcState* s = m_ipc.state();
        s->inputPeakL = meters.inputPeakL;
        s->inputPeakR = meters.inputPeakR;
        s->outputPeakL = meters.outputPeakL;
        s->outputPeakR = meters.outputPeakR;
        s->inputRmsL = meters.inputRmsL;
        s->inputRmsR = meters.inputRmsR;
        s->outputRmsL = meters.outputRmsL;
        s->outputRmsR = meters.outputRmsR;
        s->lastProcessUs = procUs;
        s->lastAudioTickMs = static_cast<int64_t>(GetTickCount64());
        InterlockedIncrement(&s->heartbeat);
    }
}

UINT32 STDMETHODCALLTYPE JamesDSPAPO::CalcInputFrames(UINT32 u32OutputFrameCount)
{
    return u32OutputFrameCount;
}

UINT32 STDMETHODCALLTYPE JamesDSPAPO::CalcOutputFrames(UINT32 u32InputFrameCount)
{
    return u32InputFrameCount;
}

HRESULT STDMETHODCALLTYPE JamesDSPAPO::GetEffectsList(LPGUID* ppEffectsIds, UINT* pcEffects, HANDLE /*Event*/)
{
    if (!ppEffectsIds || !pcEffects) return E_POINTER;
    *ppEffectsIds = nullptr;
    *pcEffects = 0;

    if (m_isRawMode)
        return S_OK;

    GUID* ids = static_cast<GUID*>(CoTaskMemAlloc(sizeof(GUID)));
    if (!ids) return E_OUTOFMEMORY;
    ids[0] = JDSP_AUDIO_EFFECT_TYPE_OTHER;
    *ppEffectsIds = ids;
    *pcEffects = 1;
    return S_OK;
}
