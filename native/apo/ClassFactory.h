#pragma once

#include "../common/WinApoInterfaces.h"

class ClassFactory final : public IClassFactory
{
public:
    explicit ClassFactory(const CLSID& clsid);

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override;
    ULONG STDMETHODCALLTYPE AddRef() override;
    ULONG STDMETHODCALLTYPE Release() override;

    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override;
    HRESULT STDMETHODCALLTYPE LockServer(BOOL bLock) override;

    static volatile LONG s_lockCount;

private:
    ~ClassFactory() = default;
    volatile LONG m_refCount = 1;
    CLSID m_clsid{};
};
