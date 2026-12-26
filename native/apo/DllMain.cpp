#include "../common/WinApoInterfaces.h"
#include "ClassFactory.h"
#include "JamesDSPAPO.h"
#include <olectl.h>
#include <string>
#include <cstdio>

static HMODULE g_hModule = nullptr;

static std::wstring guidToString(const GUID& g)
{
    wchar_t buf[64]{};
    StringFromGUID2(g, buf, 64);
    return std::wstring(buf);
}

static bool writeRegSz(HKEY root, const std::wstring& subKey, const std::wstring& name, const std::wstring& value)
{
    HKEY hk = nullptr;
    if (RegCreateKeyExW(root, subKey.c_str(), 0, nullptr, 0, KEY_SET_VALUE | KEY_WOW64_64KEY, nullptr, &hk, nullptr) != ERROR_SUCCESS)
        return false;
    LSTATUS st = RegSetValueExW(hk, name.c_str(), 0, REG_SZ,
        reinterpret_cast<const BYTE*>(value.c_str()),
        static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(hk);
    return st == ERROR_SUCCESS;
}

static bool writeRegDword(HKEY root, const std::wstring& subKey, const std::wstring& name, DWORD value)
{
    HKEY hk = nullptr;
    if (RegCreateKeyExW(root, subKey.c_str(), 0, nullptr, 0, KEY_SET_VALUE | KEY_WOW64_64KEY, nullptr, &hk, nullptr) != ERROR_SUCCESS)
        return false;
    LSTATUS st = RegSetValueExW(hk, name.c_str(), 0, REG_DWORD,
        reinterpret_cast<const BYTE*>(&value), sizeof(DWORD));
    RegCloseKey(hk);
    return st == ERROR_SUCCESS;
}

static bool registerOneApo(const CLSID& clsid, const wchar_t* friendlyName, const wchar_t* dllPath)
{
    const std::wstring clsidStr = guidToString(clsid);
    const std::wstring ifaceStr = guidToString(IID_IAudioProcessingObject_Local);

    const std::wstring clsidKey = L"SOFTWARE\\Classes\\CLSID\\" + clsidStr;
    if (!writeRegSz(HKEY_LOCAL_MACHINE, clsidKey, L"", friendlyName)) return false;
    if (!writeRegSz(HKEY_LOCAL_MACHINE, clsidKey + L"\\InprocServer32", L"", dllPath)) return false;
    if (!writeRegSz(HKEY_LOCAL_MACHINE, clsidKey + L"\\InprocServer32", L"ThreadingModel", L"Both")) return false;

    const std::wstring apoKey = L"SOFTWARE\\Classes\\AudioEngine\\AudioProcessingObjects\\" + clsidStr;
    const DWORD flags = APO_FLAG_INPLACE |
                        APO_FLAG_FRAMESPERSECOND_MUST_MATCH |
                        APO_FLAG_BITSPERSAMPLE_MUST_MATCH;

    bool ok = true;
    ok &= writeRegSz(HKEY_LOCAL_MACHINE, apoKey, L"FriendlyName", friendlyName);
    ok &= writeRegSz(HKEY_LOCAL_MACHINE, apoKey, L"Copyright", L"JamesDSP for Windows (GPLv2)");
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MajorVersion", 1);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MinorVersion", 0);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"Flags", flags);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MinInputConnections", 1);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MaxInputConnections", 1);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MinOutputConnections", 1);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MaxOutputConnections", 1);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"MaxInstances", 0xFFFFFFFFu);
    ok &= writeRegDword(HKEY_LOCAL_MACHINE, apoKey, L"NumAPOInterfaces", 1);
    ok &= writeRegSz(HKEY_LOCAL_MACHINE, apoKey, L"APOInterface0", ifaceStr);
    return ok;
}

static void unregisterOneApo(const CLSID& clsid)
{
    const std::wstring clsidStr = guidToString(clsid);
    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, (L"SOFTWARE\\Classes\\CLSID\\" + clsidStr + L"\\InprocServer32").c_str(), KEY_WOW64_64KEY, 0);
    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, (L"SOFTWARE\\Classes\\CLSID\\" + clsidStr).c_str(), KEY_WOW64_64KEY, 0);
    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, (L"SOFTWARE\\Classes\\AudioEngine\\AudioProcessingObjects\\" + clsidStr).c_str(), KEY_WOW64_64KEY, 0);
}

BOOL WINAPI DllMain(HINSTANCE hInst, DWORD reason, LPVOID /*reserved*/)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_hModule = hInst;
        DisableThreadLibraryCalls(hInst);
    }
    return TRUE;
}

extern "C" STDAPI DllCanUnloadNow(void)
{
    return (JamesDSPAPO::s_instanceCount == 0 && ClassFactory::s_lockCount == 0) ? S_OK : S_FALSE;
}

extern "C" STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;

    if (!IsEqualCLSID(rclsid, CLSID_JamesDSPAPO_EFX) &&
        !IsEqualCLSID(rclsid, CLSID_JamesDSPAPO_MFX) &&
        !IsEqualCLSID(rclsid, CLSID_JamesDSPAPO_SFX))
    {
        return CLASS_E_CLASSNOTAVAILABLE;
    }

    const char* role = IsEqualCLSID(rclsid, CLSID_JamesDSPAPO_MFX) ? "MFX" :
                       (IsEqualCLSID(rclsid, CLSID_JamesDSPAPO_SFX) ? "SFX" : "EFX");
    jdspApoTrace("DllGetClassObject role=%s", role);

    auto* factory = new (std::nothrow) ClassFactory(rclsid);
    if (!factory) return E_OUTOFMEMORY;

    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

extern "C" STDAPI DllRegisterServer(void)
{
    wchar_t path[MAX_PATH * 2]{};
    DWORD len = GetModuleFileNameW(g_hModule, path, MAX_PATH * 2);
    if (len == 0 || len >= MAX_PATH * 2) return E_FAIL;

    bool ok = true;
    ok &= registerOneApo(CLSID_JamesDSPAPO_EFX, L"JamesDSP for Windows EFX", path);
    ok &= registerOneApo(CLSID_JamesDSPAPO_MFX, L"JamesDSP for Windows MFX", path);
    ok &= registerOneApo(CLSID_JamesDSPAPO_SFX, L"JamesDSP for Windows SFX", path);
    if (!ok)
    {
        unregisterOneApo(CLSID_JamesDSPAPO_EFX);
        unregisterOneApo(CLSID_JamesDSPAPO_MFX);
        unregisterOneApo(CLSID_JamesDSPAPO_SFX);
        return SELFREG_E_CLASS;
    }
    return S_OK;
}

extern "C" STDAPI DllUnregisterServer(void)
{
    unregisterOneApo(CLSID_JamesDSPAPO_EFX);
    unregisterOneApo(CLSID_JamesDSPAPO_MFX);
    unregisterOneApo(CLSID_JamesDSPAPO_SFX);
    return S_OK;
}
