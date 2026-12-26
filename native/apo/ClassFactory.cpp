#include "ClassFactory.h"
#include "JamesDSPAPO.h"

volatile LONG ClassFactory::s_lockCount = 0;

ClassFactory::ClassFactory(const CLSID& clsid)
    : m_clsid(clsid)
{
}

HRESULT STDMETHODCALLTYPE ClassFactory::QueryInterface(REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
    {
        *ppv = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    *ppv = nullptr;
    return E_NOINTERFACE;
}

ULONG STDMETHODCALLTYPE ClassFactory::AddRef()
{
    return static_cast<ULONG>(InterlockedIncrement(&m_refCount));
}

ULONG STDMETHODCALLTYPE ClassFactory::Release()
{
    LONG c = InterlockedDecrement(&m_refCount);
    if (c == 0)
    {
        delete this;
        return 0;
    }
    return static_cast<ULONG>(c);
}

HRESULT STDMETHODCALLTYPE ClassFactory::CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;

    if (pUnkOuter != nullptr && !IsEqualIID(riid, IID_IUnknown))
        return CLASS_E_NOAGGREGATION;

    auto* apo = new (std::nothrow) JamesDSPAPO(pUnkOuter, m_clsid);
    if (!apo) return E_OUTOFMEMORY;

    HRESULT hr = apo->NonDelegatingQueryInterface(riid, ppv);
    apo->NonDelegatingRelease();
    return hr;
}

HRESULT STDMETHODCALLTYPE ClassFactory::LockServer(BOOL bLock)
{
    if (bLock) InterlockedIncrement(&s_lockCount);
    else InterlockedDecrement(&s_lockCount);
    return S_OK;
}
