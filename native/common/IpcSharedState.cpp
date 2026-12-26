#include "IpcSharedState.h"
#include <shlobj.h>
#include <cstring>
#include <algorithm>

namespace jdsp
{
    static void ensureDirectoryRecursive(const std::wstring& path)
    {
        if (path.empty()) return;
        DWORD attrs = GetFileAttributesW(path.c_str());
        if (attrs != INVALID_FILE_ATTRIBUTES && (attrs & FILE_ATTRIBUTE_DIRECTORY))
            return;
        size_t slash = path.find_last_of(L"\\/");
        if (slash != std::wstring::npos && slash > 2)
        {
            ensureDirectoryRecursive(path.substr(0, slash));
        }
        CreateDirectoryW(path.c_str(), nullptr);
    }

    std::wstring getDataDirectory()
    {
        wchar_t envBuf[MAX_PATH * 2]{};
        DWORD n = GetEnvironmentVariableW(L"JAMESDSP_DATA_DIR", envBuf, MAX_PATH * 2);
        if (n > 0 && n < MAX_PATH * 2)
        {
            std::wstring dir(envBuf, n);
            while (!dir.empty() && (dir.back() == L'\\' || dir.back() == L'/'))
                dir.pop_back();
            return dir;
        }
        wchar_t progData[MAX_PATH * 2]{};
        if (GetEnvironmentVariableW(L"ProgramData", progData, MAX_PATH * 2) > 0)
        {
            return std::wstring(progData) + L"\\JamesDSP";
        }
        return L"C:\\ProgramData\\JamesDSP";
    }

    std::wstring getAudioConfPath()
    {
        return getDataDirectory() + L"\\audio.conf";
    }

    std::wstring getIpcFilePath()
    {
        return getDataDirectory() + L"\\ipc_state.bin";
    }

    std::wstring getPresetsDirectory()
    {
        return getDataDirectory() + L"\\presets";
    }

    std::wstring getAssetsDirectory()
    {
        return getDataDirectory() + L"\\assets";
    }

    IpcSharedMemory::~IpcSharedMemory()
    {
        close();
    }

    bool IpcSharedMemory::openOrCreate()
    {
        if (m_state) return true;

        std::wstring dir = getDataDirectory();
        ensureDirectoryRecursive(dir);
        std::wstring path = getIpcFilePath();

        // Allow concurrent read/write sharing across Session 0 (audiodg.exe) and Session 1 (GUI)
        m_file = CreateFileW(
            path.c_str(),
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr,
            OPEN_ALWAYS,
            FILE_ATTRIBUTE_NORMAL,
            nullptr);

        if (m_file == INVALID_HANDLE_VALUE)
        {
            return false;
        }

        LARGE_INTEGER fileSize{};
        if (!GetFileSizeEx(m_file, &fileSize) || fileSize.QuadPart < static_cast<LONGLONG>(sizeof(JamesDspIpcState)))
        {
            LARGE_INTEGER targetSize{};
            targetSize.QuadPart = sizeof(JamesDspIpcState);
            if (!SetFilePointerEx(m_file, targetSize, nullptr, FILE_BEGIN) || !SetEndOfFile(m_file))
            {
                close();
                return false;
            }
        }

        // Unnamed file-backed mapping: Session 0 and Session 1 share pages through the filesystem cache
        // without requiring SeCreateGlobalPrivilege.
        m_mapping = CreateFileMappingW(
            m_file,
            nullptr,
            PAGE_READWRITE,
            0,
            static_cast<DWORD>(sizeof(JamesDspIpcState)),
            nullptr);

        if (!m_mapping)
        {
            close();
            return false;
        }

        void* view = MapViewOfFile(m_mapping, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(JamesDspIpcState));
        if (!view)
        {
            close();
            return false;
        }

        m_state = static_cast<JamesDspIpcState*>(view);
        if (m_state->magic != JDSP_IPC_MAGIC || m_state->version != JDSP_IPC_VERSION)
        {
            std::memset(m_state, 0, sizeof(JamesDspIpcState));
            m_state->magic = JDSP_IPC_MAGIC;
            m_state->version = JDSP_IPC_VERSION;
            m_state->masterEnabled = 1;
            m_state->convolverChannels = -1;
            m_state->convolverFrames = -1;
        }
        return true;
    }

    void IpcSharedMemory::close()
    {
        if (m_state)
        {
            UnmapViewOfFile(m_state);
            m_state = nullptr;
        }
        if (m_mapping)
        {
            CloseHandle(m_mapping);
            m_mapping = nullptr;
        }
        if (m_file != INVALID_HANDLE_VALUE)
        {
            CloseHandle(m_file);
            m_file = INVALID_HANDLE_VALUE;
        }
    }

    void IpcSharedMemory::appendLog(const char* text)
    {
        if (!m_state || !text || !*text) return;
        size_t len = std::strlen(text);
        if (len >= JDSP_LOG_RING_SIZE) len = JDSP_LOG_RING_SIZE - 1;

        LONG writePos = InterlockedExchangeAdd(&m_state->logWriteSeq, static_cast<LONG>(len + 1));
        for (size_t i = 0; i < len; ++i)
        {
            uint32_t idx = static_cast<uint32_t>(writePos + static_cast<LONG>(i)) % JDSP_LOG_RING_SIZE;
            m_state->logRing[idx] = text[i];
        }
        uint32_t endIdx = static_cast<uint32_t>(writePos + static_cast<LONG>(len)) % JDSP_LOG_RING_SIZE;
        m_state->logRing[endIdx] = '\n';
    }
}
