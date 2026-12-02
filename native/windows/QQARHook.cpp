#include <windows.h>
#include <tlhelp32.h>

#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>

namespace
{
constexpr UINT kRecallTipMessage = WM_APP + 0x51A;
constexpr uintptr_t kMaxPeerBytes = 768;
constexpr size_t kMaxThreadStacks = 512;
constexpr char kTipJson[] =
    "{\"align\":\"center\",\"items\":[{\"txt\":\"已拦截此次消息撤回\","
    "\"type\":\"nor\",\"col\":\"1\"}]}";
constexpr char kTipAbstract[] = "已拦截此次消息撤回";

#pragma pack(push, 8)
struct LibCppString
{
    uint64_t storageAndFlag;
    uint64_t size;
    const char* data;
};

struct Contact
{
    uint32_t chatType;
    uint32_t padding;
    LibCppString peer;
    LibCppString guild;
};

struct JsonGrayMsgInfo
{
    uint64_t msgId;
    uint64_t msgSeq;
    uint64_t cliSeq;
    uint64_t msgTime;
    uint64_t msgRandom;
};

struct JsonGrayElement
{
    uint64_t busiId;
    LibCppString json;
    LibCppString abstract;
    uint8_t reserved38;
    uint8_t padding[0x47];
};
#pragma pack(pop)

static_assert(sizeof(LibCppString) == 0x18);
static_assert(sizeof(Contact) == 0x38);
static_assert(sizeof(JsonGrayMsgInfo) == 0x28);
static_assert(sizeof(JsonGrayElement) == 0x80);

struct PendingRecall
{
    uint64_t recallService;
    uint64_t service;
    uint64_t msgId;
    uint64_t msgSeq;
    uint64_t cliSeq;
    uint64_t msgTime;
    uint64_t msgRandom;
    uint32_t chatType;
    uint32_t peerLength;
    char peer[kMaxPeerBytes];
};

volatile LONG g_eventState = 0;
PendingRecall g_pending = {};
HWND g_qqWindow = nullptr;
WNDPROC g_previousWindowProc = nullptr;
volatile LONG g_windowInstallLock = 0;
volatile uint64_t g_kernelService = 0;

void Log(const char* format, ...);

struct StackRange
{
    uintptr_t limit;
    uintptr_t base;
};

struct ThreadBasicInformation
{
    LONG exitStatus;
    void* tebBaseAddress;
    struct
    {
        void* uniqueProcess;
        void* uniqueThread;
    } clientId;
    uintptr_t affinityMask;
    LONG priority;
    LONG basePriority;
};

struct ThreadInformationBlock
{
    void* exceptionList;
    uintptr_t stackBase;
    uintptr_t stackLimit;
};

bool IsReadable(const void* address, size_t size)
{
    if (address == nullptr || size == 0)
    {
        return false;
    }

    MEMORY_BASIC_INFORMATION information = {};
    if (VirtualQuery(address, &information, sizeof(information)) == 0 ||
        information.State != MEM_COMMIT ||
        (information.Protect & (PAGE_NOACCESS | PAGE_GUARD)) != 0)
    {
        return false;
    }

    const uintptr_t start = reinterpret_cast<uintptr_t>(address);
    const uintptr_t regionEnd =
        reinterpret_cast<uintptr_t>(information.BaseAddress) + information.RegionSize;
    return start <= regionEnd && size <= regionEnd - start;
}

bool IsWritableProtection(DWORD protection)
{
    if ((protection & PAGE_GUARD) != 0)
    {
        return false;
    }

    switch (protection & 0xff)
    {
    case PAGE_READWRITE:
    case PAGE_WRITECOPY:
    case PAGE_EXECUTE_READWRITE:
    case PAGE_EXECUTE_WRITECOPY:
        return true;
    default:
        return false;
    }
}

size_t CollectThreadStacks(StackRange* ranges, size_t capacity)
{
    if (ranges == nullptr || capacity == 0)
    {
        return 0;
    }

    HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
    if (ntdll == nullptr)
    {
        return 0;
    }

    using NtQueryInformationThreadFn =
        LONG(NTAPI*)(HANDLE, ULONG, void*, ULONG, ULONG*);
    const auto queryThread = reinterpret_cast<NtQueryInformationThreadFn>(
        GetProcAddress(ntdll, "NtQueryInformationThread"));
    if (queryThread == nullptr)
    {
        return 0;
    }

    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if (snapshot == INVALID_HANDLE_VALUE)
    {
        return 0;
    }

    size_t count = 0;
    const DWORD currentProcess = GetCurrentProcessId();
    THREADENTRY32 entry = {};
    entry.dwSize = sizeof(entry);
    if (Thread32First(snapshot, &entry))
    {
        do
        {
            if (entry.th32OwnerProcessID != currentProcess)
            {
                continue;
            }

            HANDLE thread = OpenThread(
                THREAD_QUERY_INFORMATION,
                FALSE,
                entry.th32ThreadID);
            if (thread == nullptr)
            {
                continue;
            }

            ThreadBasicInformation information = {};
            LONG status = queryThread(
                thread,
                0,
                &information,
                sizeof(information),
                nullptr);
            CloseHandle(thread);
            if (status < 0 ||
                !IsReadable(
                    information.tebBaseAddress,
                    sizeof(ThreadInformationBlock)))
            {
                continue;
            }

            const auto* tib = static_cast<const ThreadInformationBlock*>(
                information.tebBaseAddress);
            if (tib->stackLimit == 0 ||
                tib->stackBase <= tib->stackLimit ||
                count >= capacity)
            {
                continue;
            }

            ranges[count++] = {tib->stackLimit, tib->stackBase};
        } while (Thread32Next(snapshot, &entry));
    }
    CloseHandle(snapshot);
    return count;
}

bool IsInThreadStack(
    uintptr_t address,
    const StackRange* ranges,
    size_t count)
{
    for (size_t index = 0; index < count; index++)
    {
        if (address >= ranges[index].limit && address < ranges[index].base)
        {
            return true;
        }
    }
    return false;
}

uint64_t FindKernelService()
{
    HMODULE wrapper = GetModuleHandleW(L"wrapper.node");
    if (wrapper == nullptr)
    {
        Log("KernelMsgService lookup failed: wrapper.node is not loaded");
        return 0;
    }

    const uint64_t extensionMethod =
        reinterpret_cast<uint64_t>(wrapper) + 0x33c120;
    const uint64_t candidateVtable =
        reinterpret_cast<uint64_t>(wrapper) + 0x4130f48;
    uint64_t vtable = 0;
    if (IsReadable(reinterpret_cast<const void*>(candidateVtable + 0x240), sizeof(uint64_t)) &&
        *reinterpret_cast<uint64_t*>(candidateVtable + 0x240) == extensionMethod)
    {
        vtable = candidateVtable;
    }

    const uint64_t cached = g_kernelService;
    if (vtable != 0 &&
        cached != 0 &&
        IsReadable(reinterpret_cast<const void*>(cached), sizeof(uint64_t)) &&
        *reinterpret_cast<uint64_t*>(cached) == vtable)
    {
        return cached;
    }

    if (vtable == 0)
    {
        Log(
            "KernelMsgService vtable mismatch base=0x%llx expected=0x%llx",
            static_cast<unsigned long long>(
                reinterpret_cast<uintptr_t>(wrapper)),
            static_cast<unsigned long long>(candidateVtable));
        return 0;
    }

    StackRange stacks[kMaxThreadStacks] = {};
    const size_t stackCount =
        CollectThreadStacks(stacks, kMaxThreadStacks);
    Log("KernelMsgService scan started vtable=0x%llx stacks=%zu",
        static_cast<unsigned long long>(vtable),
        stackCount);

    SYSTEM_INFO systemInfo = {};
    GetSystemInfo(&systemInfo);
    const uintptr_t minimum =
        reinterpret_cast<uintptr_t>(systemInfo.lpMinimumApplicationAddress);
    const uintptr_t maximum =
        reinterpret_cast<uintptr_t>(systemInfo.lpMaximumApplicationAddress);

    for (uintptr_t address = minimum; address < maximum;)
    {
        MEMORY_BASIC_INFORMATION information = {};
        if (VirtualQuery(
                reinterpret_cast<const void*>(address),
                &information,
                sizeof(information)) == 0)
        {
            break;
        }

        const uintptr_t base =
            reinterpret_cast<uintptr_t>(information.BaseAddress);
        const uintptr_t end = base + information.RegionSize;
        if (information.State == MEM_COMMIT &&
            IsWritableProtection(information.Protect) &&
            information.RegionSize >= 0x10000 &&
            end > address)
        {
            uintptr_t scan = (address + 7) & ~static_cast<uintptr_t>(7);
            for (; scan + sizeof(uint64_t) <= end; scan += sizeof(uint64_t))
            {
                uint64_t value = 0;
                __try
                {
                    value = *reinterpret_cast<uint64_t*>(scan);
                }
                __except (EXCEPTION_EXECUTE_HANDLER)
                {
                    continue;
                }

                if (value != vtable ||
                    IsInThreadStack(scan, stacks, stackCount))
                {
                    continue;
                }

                bool valid = false;
                __try
                {
                    using Validator = bool (*)(void*, int);
                    const auto validator = reinterpret_cast<Validator>(
                        *reinterpret_cast<uint64_t*>(vtable + 0x248));
                    valid = IsReadable(
                                reinterpret_cast<const void*>(validator),
                                sizeof(uint8_t)) &&
                        validator(reinterpret_cast<void*>(scan), 2022);
                }
                __except (EXCEPTION_EXECUTE_HANDLER)
                {
                    valid = false;
                }
                if (valid)
                {
                    g_kernelService = scan;
                    Log("KernelMsgService object=0x%llx vtable=0x%llx "
                        "region=0x%llx+0x%llx",
                        static_cast<unsigned long long>(scan),
                        static_cast<unsigned long long>(vtable),
                        static_cast<unsigned long long>(base),
                        static_cast<unsigned long long>(information.RegionSize));
                    return scan;
                }
            }
        }

        address = end > address ? end : address + 0x1000;
    }

    Log("KernelMsgService vtable=0x%llx found no object",
        static_cast<unsigned long long>(vtable));
    return 0;
}

void CopyString(LibCppString* destination, const char* value, size_t length)
{
    *destination = {};
    if (value == nullptr || length == 0)
    {
        return;
    }

    destination->storageAndFlag = static_cast<uint64_t>(length) * 2 + 1;
    destination->size = length;
    destination->data = value;
}

bool ReadLibCppString(
    const void* source,
    char* destination,
    size_t destinationSize,
    uint32_t* copiedLength)
{
    if (!IsReadable(source, sizeof(LibCppString)) ||
        destination == nullptr ||
        destinationSize == 0 ||
        copiedLength == nullptr)
    {
        return false;
    }

    const auto* value = static_cast<const LibCppString*>(source);
    const uint8_t flag = static_cast<uint8_t>(value->storageAndFlag);
    const char* data = nullptr;
    uint64_t length = 0;
    if ((flag & 1) == 0)
    {
        length = flag >> 1;
        data = reinterpret_cast<const char*>(value) + 1;
    }
    else
    {
        length = value->size;
        data = value->data;
    }

    if (length == 0)
    {
        destination[0] = '\0';
        *copiedLength = 0;
        return true;
    }

    if (length >= destinationSize || !IsReadable(data, static_cast<size_t>(length)))
    {
        return false;
    }

    std::memcpy(destination, data, static_cast<size_t>(length));
    destination[length] = '\0';
    *copiedLength = static_cast<uint32_t>(length);
    return true;
}

template <typename T>
T CallMessageGetter(void* message, size_t vtableOffset)
{
    void** vtable = *static_cast<void***>(message);
    using Getter = T (*)(void*);
    const auto getter = reinterpret_cast<Getter>(vtable[vtableOffset / sizeof(void*)]);
    return getter(message);
}

uint64_t GetMessageU64(void* message, size_t vtableOffset)
{
    return CallMessageGetter<uint64_t>(message, vtableOffset);
}

void* FindOriginalMessage(
    void* messageList,
    uint64_t recallSeq,
    uint64_t recallRandom,
    uint64_t* msgId,
    uint64_t* cliSeq,
    uint64_t* msgTime)
{
    if (!IsReadable(messageList, 0x10))
    {
        return nullptr;
    }

    void* node = *reinterpret_cast<void**>(static_cast<char*>(messageList) + 8);
    for (uint32_t index = 0; index < 512; index++)
    {
        if (node == nullptr || node == messageList || !IsReadable(node, 0x20))
        {
            break;
        }

        void* message = *reinterpret_cast<void**>(static_cast<char*>(node) + 0x10);
        if (IsReadable(message, sizeof(void*)))
        {
            __try
            {
                const uint64_t messageSeq = GetMessageU64(message, 0x18);
                const uint64_t messageRandom = GetMessageU64(message, 0x30);
                if (messageSeq == recallSeq && messageRandom == recallRandom)
                {
                    *msgId = GetMessageU64(message, 0x00);
                    *cliSeq = GetMessageU64(message, 0x20);
                    *msgTime = GetMessageU64(message, 0x38);
                    return message;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
            }
        }

        node = *reinterpret_cast<void**>(static_cast<char*>(node) + 8);
    }

    return nullptr;
}

void CallAddLocalGrayTip(PendingRecall* recall)
{
    if (!IsReadable(reinterpret_cast<const void*>(recall->service), sizeof(void*)))
    {
        Log("skip service=0x%llx unreadable",
            static_cast<unsigned long long>(recall->service));
        return;
    }

    void** service = reinterpret_cast<void**>(recall->service);
    void** vtable = static_cast<void**>(*service);
    if (!IsReadable(vtable, 0x248))
    {
        Log("skip vtable=0x%llx unreadable",
            reinterpret_cast<unsigned long long>(vtable));
        return;
    }

    using AddLocalJsonGrayTip = void (*)(
        void*,
        Contact*,
        JsonGrayMsgInfo*,
        JsonGrayElement*,
        bool,
        bool,
        void*);

    const auto addTip = reinterpret_cast<AddLocalJsonGrayTip>(
        vtable[0x240 / sizeof(void*)]);
    if (!IsReadable(reinterpret_cast<const void*>(addTip), 1))
    {
        Log("skip method=0x%llx unreadable",
            reinterpret_cast<unsigned long long>(addTip));
        return;
    }

    Contact contact = {};
    contact.chatType = recall->chatType;
    CopyString(&contact.peer, recall->peer, recall->peerLength);

    JsonGrayMsgInfo msgInfo = {};
    msgInfo.msgId = recall->msgId == 0 ? 0 : recall->msgId + 1;
    msgInfo.msgSeq = recall->msgSeq;
    msgInfo.cliSeq = recall->cliSeq;
    msgInfo.msgTime = recall->msgTime;
    msgInfo.msgRandom =
        recall->msgRandom == 0 ? 0 : recall->msgRandom + 1;

    JsonGrayElement element = {};
    element.busiId = recall->chatType == 2 ? 2022 : 2021;
    CopyString(&element.json, kTipJson, sizeof(kTipJson) - 1);
    CopyString(&element.abstract, kTipAbstract, sizeof(kTipAbstract) - 1);

    uint64_t callback[2] = {};
    __try
    {
        addTip(
            reinterpret_cast<void*>(recall->service),
            &contact,
            &msgInfo,
            &element,
            true,
            true,
            callback);
        Log("native call returned chatType=%u peer=\"%s\" seq=%llu "
            "msgId=%llu random=%llu",
            recall->chatType,
            recall->peer,
            static_cast<unsigned long long>(recall->msgSeq),
            static_cast<unsigned long long>(recall->msgId),
            static_cast<unsigned long long>(recall->msgRandom));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("native call exception code=0x%lx", GetExceptionCode());
    }
}

LRESULT CALLBACK RecallTipWindowProc(
    HWND window,
    UINT message,
    WPARAM wParam,
    LPARAM lParam)
{
    if (message == kRecallTipMessage)
    {
        if (InterlockedCompareExchange(&g_eventState, 3, 2) == 2)
        {
            PendingRecall recall = g_pending;
            Log("window callback thread=%lu peer=\"%s\" seq=%llu",
                GetCurrentThreadId(),
                recall.peer,
                static_cast<unsigned long long>(recall.msgSeq));
            recall.service = FindKernelService();
            if (recall.service == 0)
            {
                Log("KernelMsgService was not found for recall=0x%llx",
                    static_cast<unsigned long long>(recall.recallService));
                InterlockedExchange(&g_eventState, 0);
                return 0;
            }
            CallAddLocalGrayTip(&recall);
            InterlockedExchange(&g_eventState, 0);
        }
        return 0;
    }

    if (g_previousWindowProc != nullptr)
    {
        return CallWindowProcW(
            g_previousWindowProc,
            window,
            message,
            wParam,
            lParam);
    }

    return DefWindowProcW(window, message, wParam, lParam);
}

bool InstallWindowCallback(HWND window)
{
    if (window == nullptr)
    {
        return false;
    }

    const auto current = reinterpret_cast<WNDPROC>(
        GetWindowLongPtrW(window, GWLP_WNDPROC));
    if (current == RecallTipWindowProc)
    {
        g_qqWindow = window;
        return true;
    }

    SetLastError(ERROR_SUCCESS);
    const auto previous = reinterpret_cast<WNDPROC>(
        SetWindowLongPtrW(
            window,
            GWLP_WNDPROC,
            reinterpret_cast<LONG_PTR>(RecallTipWindowProc)));
    if (previous == nullptr && GetLastError() != ERROR_SUCCESS)
    {
        Log("SetWindowLongPtrW failed error=%lu", GetLastError());
        return false;
    }

    g_previousWindowProc = previous;
    g_qqWindow = window;
    Log("window callback installed hwnd=0x%llx previous=0x%llx",
        reinterpret_cast<unsigned long long>(window),
        reinterpret_cast<unsigned long long>(previous));
    return true;
}

bool EnsureWindowCallbackAndPost()
{
    if (InterlockedCompareExchange(&g_windowInstallLock, 1, 0) == 0)
    {
        __try
        {
            HWND window = FindWindowW(nullptr, L"QQ");
            if (window != nullptr &&
                (window != g_qqWindow || !IsWindow(g_qqWindow)))
            {
                InstallWindowCallback(window);
            }
        }
        __finally
        {
            InterlockedExchange(&g_windowInstallLock, 0);
        }
    }

    HWND window = g_qqWindow;
    if (window == nullptr || !IsWindow(window))
    {
        Log("QQ window is not available");
        return false;
    }

    if (PostMessageW(window, kRecallTipMessage, 0, 0) == FALSE)
    {
        Log("PostMessageW failed error=%lu", GetLastError());
        return false;
    }

    return true;
}

void Log(const char* format, ...)
{
    wchar_t temporaryPath[MAX_PATH] = {};
    if (GetTempPathW(MAX_PATH, temporaryPath) == 0)
    {
        return;
    }

    wchar_t logPath[MAX_PATH] = {};
    lstrcpynW(logPath, temporaryPath, MAX_PATH);
    lstrcatW(logPath, L"QQARHook.log");

    HANDLE file = CreateFileW(
        logPath,
        FILE_APPEND_DATA,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr,
        OPEN_ALWAYS,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        return;
    }

    char message[2048] = {};
    va_list arguments;
    va_start(arguments, format);
    std::vsnprintf(message, sizeof(message), format, arguments);
    va_end(arguments);

    SYSTEMTIME time = {};
    GetLocalTime(&time);
    char line[2304] = {};
    std::snprintf(
        line,
        sizeof(line),
        "[%04u-%02u-%02u %02u:%02u:%02u.%03u tid=%lu] %s\r\n",
        time.wYear,
        time.wMonth,
        time.wDay,
        time.wHour,
        time.wMinute,
        time.wSecond,
        time.wMilliseconds,
        GetCurrentThreadId(),
        message);

    DWORD written = 0;
    WriteFile(
        file,
        line,
        static_cast<DWORD>(lstrlenA(line)),
        &written,
        nullptr);
    CloseHandle(file);
}
} // namespace

extern "C" __declspec(dllexport) uint64_t __cdecl
QQARFindKernelServiceForDiagnostics()
{
    __try
    {
        return FindKernelService();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("QQARFindKernelService exception code=0x%lx",
            GetExceptionCode());
        return 0;
    }
}

extern "C" __declspec(dllexport) void __cdecl QQARHandleRecall(
    void* service,
    void* messageList,
    void* recallRecord)
{
    __try
    {
        if (!IsReadable(recallRecord, 0xA0))
        {
            Log("recall record unreadable=0x%llx",
                reinterpret_cast<unsigned long long>(recallRecord));
            return;
        }

        const uint8_t chatType =
            *reinterpret_cast<uint8_t*>(static_cast<char*>(recallRecord) + 0x18);
        if (chatType != 1 && chatType != 2)
        {
            return;
        }

        if (InterlockedCompareExchange(&g_eventState, 1, 0) != 0)
        {
            Log("pending recall dropped because another event is active");
            return;
        }

        PendingRecall pending = {};
        pending.recallService =
            reinterpret_cast<uint64_t>(service);
        pending.chatType = chatType;
        pending.msgSeq =
            *reinterpret_cast<uint64_t*>(static_cast<char*>(recallRecord) + 0x20);
        pending.msgRandom =
            *reinterpret_cast<uint64_t*>(static_cast<char*>(recallRecord) + 0x30);
        pending.msgTime =
            *reinterpret_cast<uint64_t*>(static_cast<char*>(recallRecord) + 0x40);

        uint64_t recordMsgId =
            *reinterpret_cast<uint64_t*>(static_cast<char*>(recallRecord) + 0x28);
        uint64_t recordCliSeq =
            *reinterpret_cast<uint64_t*>(static_cast<char*>(recallRecord) + 0x98);
        uint64_t originalMsgId = 0;
        uint64_t originalCliSeq = 0;
        uint64_t originalMsgTime = 0;
        void* original = FindOriginalMessage(
            messageList,
            pending.msgSeq,
            pending.msgRandom,
            &originalMsgId,
            &originalCliSeq,
            &originalMsgTime);

        pending.msgId = originalMsgId != 0 ? originalMsgId : recordMsgId;
        pending.cliSeq = originalCliSeq != 0 ? originalCliSeq : recordCliSeq;
        if (originalMsgTime != 0)
        {
            pending.msgTime = originalMsgTime;
        }

        if (!ReadLibCppString(
                static_cast<char*>(recallRecord) + 0x60,
                pending.peer,
                kMaxPeerBytes,
                &pending.peerLength))
        {
            Log("peer string unreadable");
            InterlockedExchange(&g_eventState, 0);
            return;
        }

        Log("recall thread=%lu entry=0x%llx list=0x%llx record=0x%llx "
            "original=0x%llx peer=\"%s\" seq=%llu random=%llu msgId=%llu",
            GetCurrentThreadId(),
            reinterpret_cast<unsigned long long>(service),
            reinterpret_cast<unsigned long long>(messageList),
            reinterpret_cast<unsigned long long>(recallRecord),
            reinterpret_cast<unsigned long long>(original),
            pending.peer,
            static_cast<unsigned long long>(pending.msgSeq),
            static_cast<unsigned long long>(pending.msgRandom),
            static_cast<unsigned long long>(pending.msgId));

        if (original == nullptr && pending.msgId == 0)
        {
            Log("original message not found and recall has no msgId");
            InterlockedExchange(&g_eventState, 0);
            return;
        }

        g_pending = pending;
        MemoryBarrier();
        InterlockedExchange(&g_eventState, 2);
        if (!EnsureWindowCallbackAndPost())
        {
            InterlockedExchange(&g_eventState, 0);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("QQARHandleRecall exception code=0x%lx", GetExceptionCode());
        InterlockedExchange(&g_eventState, 0);
    }
}

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(module);
        Log("QQARHook loaded module=0x%llx",
            reinterpret_cast<unsigned long long>(module));
    }
    return TRUE;
}
