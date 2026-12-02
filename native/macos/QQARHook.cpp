#include <dlfcn.h>
#include <errno.h>
#include <execinfo.h>
#include <limits.h>
#include <mach-o/dyld.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>

namespace {

using napi_env = struct napi_env__*;
using napi_value = struct napi_value__*;
using napi_ref = struct napi_ref__*;
using napi_callback_info = struct napi_callback_info__*;
using napi_threadsafe_function = struct napi_threadsafe_function__*;
using napi_callback = napi_value (*)(napi_env, napi_callback_info);
using napi_threadsafe_function_call_js =
    void (*)(napi_env, napi_value, void*, void*);

enum napi_status {
    napi_ok = 0,
    napi_generic_failure = 9,
};

enum napi_threadsafe_function_call_mode {
    napi_tsfn_nonblocking = 0,
    napi_tsfn_blocking = 1,
};

enum napi_valuetype {
    napi_undefined = 0,
    napi_null = 1,
    napi_boolean = 2,
    napi_number = 3,
    napi_string = 4,
    napi_symbol = 5,
    napi_object = 6,
    napi_function = 7,
    napi_external = 8,
    napi_bigint = 9,
};

enum napi_property_attributes : uint32_t {
    napi_default = 0,
};

struct napi_property_descriptor {
    const char* utf8name;
    napi_value name;
    napi_callback method;
    napi_callback getter;
    napi_callback setter;
    napi_value value;
    napi_property_attributes attributes;
    void* data;
};

constexpr size_t kNapiAutoLength = static_cast<size_t>(-1);
constexpr size_t kMaxPeerLength = 512;
constexpr int32_t kC2CGrayTipBusiId = 2021;
constexpr int32_t kGroupGrayTipBusiId = 2022;
constexpr uint64_t kDuplicateWindowMillis = 5000;
constexpr char kTipText[] = "已拦截此次消息撤回";

using napi_define_class_fn = napi_status (*)(
    napi_env,
    const char*,
    size_t,
    napi_callback,
    void*,
    size_t,
    const napi_property_descriptor*,
    napi_value*);
using napi_create_threadsafe_function_fn = napi_status (*)(
    napi_env,
    napi_value,
    napi_value,
    napi_value,
    size_t,
    size_t,
    void*,
    void*,
    void*,
    napi_threadsafe_function_call_js,
    napi_threadsafe_function*);
using napi_call_threadsafe_function_fn = napi_status (*)(
    napi_threadsafe_function,
    void*,
    napi_threadsafe_function_call_mode);
using napi_get_cb_info_fn = napi_status (*)(
    napi_env,
    napi_callback_info,
    size_t*,
    napi_value*,
    napi_value*,
    void**);
using napi_create_reference_fn = napi_status (*)(napi_env, napi_value, uint32_t, napi_ref*);
using napi_get_reference_value_fn = napi_status (*)(napi_env, napi_ref, napi_value*);
using napi_create_object_fn = napi_status (*)(napi_env, napi_value*);
using napi_create_int32_fn = napi_status (*)(napi_env, int32_t, napi_value*);
using napi_create_string_utf8_fn = napi_status (*)(napi_env, const char*, size_t, napi_value*);
using napi_set_named_property_fn =
    napi_status (*)(napi_env, napi_value, const char*, napi_value);
using napi_get_named_property_fn =
    napi_status (*)(napi_env, napi_value, const char*, napi_value*);
using napi_get_boolean_fn = napi_status (*)(napi_env, bool, napi_value*);
using napi_get_null_fn = napi_status (*)(napi_env, napi_value*);
using napi_typeof_fn = napi_status (*)(napi_env, napi_value, napi_valuetype*);
using napi_create_function_fn = napi_status (*)(
    napi_env,
    const char*,
    size_t,
    napi_callback,
    void*,
    napi_value*);
using napi_coerce_to_string_fn = napi_status (*)(napi_env, napi_value, napi_value*);
using napi_get_value_string_utf8_fn = napi_status (*)(
    napi_env,
    napi_value,
    char*,
    size_t,
    size_t*);
using napi_get_property_names_fn = napi_status (*)(napi_env, napi_value, napi_value*);
using napi_get_array_length_fn = napi_status (*)(napi_env, napi_value, uint32_t*);
using napi_get_element_fn = napi_status (*)(napi_env, napi_value, uint32_t, napi_value*);
using napi_is_array_fn = napi_status (*)(napi_env, napi_value, bool*);
using napi_call_function_fn = napi_status (*)(
    napi_env,
    napi_value,
    napi_value,
    size_t,
    const napi_value*,
    napi_value*);
using napi_create_array_fn = napi_status (*)(napi_env, napi_value*);
using napi_set_element_fn = napi_status (*)(
    napi_env,
    napi_value,
    uint32_t,
    napi_value);
using napi_is_exception_pending_fn = napi_status (*)(napi_env, bool*);
using napi_get_and_clear_last_exception_fn = napi_status (*)(napi_env, napi_value*);
using napi_get_prototype_fn = napi_status (*)(napi_env, napi_value, napi_value*);
using napi_get_global_fn = napi_status (*)(napi_env, napi_value*);
using napi_strict_equals_fn =
    napi_status (*)(napi_env, napi_value, napi_value, bool*);

using GroupLogFn = void (*)(
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t,
    uintptr_t);
using StdStringCopyFn = void (*)(void*, const void*);

pthread_mutex_t gLock = PTHREAD_MUTEX_INITIALIZER;

napi_define_class_fn gRealDefineClass = nullptr;
napi_create_threadsafe_function_fn gCreateThreadsafeFunction = nullptr;
napi_call_threadsafe_function_fn gCallThreadsafeFunction = nullptr;
napi_get_cb_info_fn gGetCbInfo = nullptr;
napi_create_reference_fn gCreateReference = nullptr;
napi_get_reference_value_fn gGetReferenceValue = nullptr;
napi_create_object_fn gCreateObject = nullptr;
napi_create_int32_fn gCreateInt32 = nullptr;
napi_create_string_utf8_fn gCreateStringUtf8 = nullptr;
napi_set_named_property_fn gSetNamedProperty = nullptr;
napi_get_named_property_fn gGetNamedProperty = nullptr;
napi_get_boolean_fn gGetBoolean = nullptr;
napi_get_null_fn gGetNull = nullptr;
napi_typeof_fn gTypeof = nullptr;
napi_create_function_fn gCreateFunction = nullptr;
napi_coerce_to_string_fn gCoerceToString = nullptr;
napi_get_value_string_utf8_fn gGetValueStringUtf8 = nullptr;
napi_get_property_names_fn gGetPropertyNames = nullptr;
napi_get_array_length_fn gGetArrayLength = nullptr;
napi_get_element_fn gGetElement = nullptr;
napi_is_array_fn gIsArray = nullptr;
napi_call_function_fn gCallFunction = nullptr;
napi_create_array_fn gCreateArray = nullptr;
napi_set_element_fn gSetElement = nullptr;
napi_is_exception_pending_fn gIsExceptionPending = nullptr;
napi_get_and_clear_last_exception_fn gGetAndClearLastException = nullptr;
napi_get_prototype_fn gGetPrototype = nullptr;
napi_get_global_fn gGetGlobal = nullptr;
napi_strict_equals_fn gStrictEquals = nullptr;
GroupLogFn gGroupLogOriginal = nullptr;
StdStringCopyFn gGroupElementOriginal = nullptr;
uintptr_t gWrapperBase = 0;

napi_callback gOriginalAddListener = nullptr;
napi_callback gOriginalAddRecentContactListener = nullptr;
napi_callback gOriginalGetMsgService = nullptr;
napi_threadsafe_function gThreadsafeFunction = nullptr;
napi_ref gMsgServiceReference = nullptr;
napi_ref gMsgListenerReference = nullptr;
napi_ref gMsgInfoAddReference = nullptr;
napi_ref gMsgInfoUpdateReference = nullptr;
napi_ref gEnterOrExitAioReference = nullptr;
napi_ref gRecentContactServiceReference = nullptr;
napi_ref gEnterOrExitMsgListReference = nullptr;
napi_ref gSessionReference = nullptr;
bool gPatchInstalled = false;
bool gLoggedFirstCbInfo = false;
bool gLoggedMsgServiceMethods = false;
bool gListenerEventsWrapped = false;
uint64_t gForceMsgListRefreshUntilMillis = 0;
thread_local bool gProbingCallback = false;
thread_local bool gProbingListener = false;

struct RecallEvent {
    int32_t chatType;
    uint64_t seq;
    char peer[kMaxPeerLength];
    bool hasAnchor;
    uint64_t msgId;
    uint64_t msgSeq;
    uint64_t cliSeq;
    uint64_t msgTime;
    uint64_t msgRandom;
    bool reloadOnly;
};

struct RecallAnchor {
    uint64_t msgId;
    uint64_t msgSeq;
    uint64_t cliSeq;
    uint64_t msgTime;
    uint64_t msgRandom;
};

struct RecentEvent {
    int32_t chatType;
    uint64_t seq;
    char peer[kMaxPeerLength];
    uint64_t atMillis;
};

struct RecentGroupRecall {
    uint64_t seq;
    char fromUid[kMaxPeerLength];
    char operatorUid[kMaxPeerLength];
    uint64_t atMillis;
};

struct PendingGroupTip {
    RecallAnchor anchor;
    uint64_t atMillis;
    uint32_t operatorType;
    char peer[kMaxPeerLength];
    char from[kMaxPeerLength];
    char operatorUid[kMaxPeerLength];
    bool consumed;
};

RecentEvent gRecentEvents[64] = {};
size_t gRecentEventIndex = 0;
RecentGroupRecall gRecentGroupRecalls[32] = {};
size_t gRecentGroupRecallIndex = 0;
PendingGroupTip gPendingGroupTips[16] = {};
size_t gPendingGroupTipIndex = 0;

uint64_t NowMillis() {
    struct timespec ts = {};
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return static_cast<uint64_t>(ts.tv_sec) * 1000ULL +
        static_cast<uint64_t>(ts.tv_nsec) / 1000000ULL;
}

void Log(const char* format, ...) {
    const char* temp = getenv("TMPDIR");
    char path[1024] = {};
    if (temp != nullptr && temp[0] != '\0') {
        snprintf(path, sizeof(path), "%s/QQAR-hook.log", temp);
    } else {
        snprintf(path, sizeof(path), "/tmp/QQAR-hook.log");
    }

    FILE* file = fopen(path, "a");
    if (file == nullptr) {
        return;
    }

    va_list args;
    va_start(args, format);
    vfprintf(file, format, args);
    va_end(args);
    fputc('\n', file);
    fclose(file);
}

bool EqualsName(const char* name, size_t length, const char* expected) {
    if (name == nullptr) {
        return false;
    }

    const size_t expectedLength = strlen(expected);
    if (length == kNapiAutoLength) {
        return strcmp(name, expected) == 0;
    }

    return length == expectedLength && memcmp(name, expected, expectedLength) == 0;
}

bool IsOwnImage(const void* address) {
    Dl_info addressInfo = {};
    Dl_info selfInfo = {};
    if (address == nullptr ||
        dladdr(address, &addressInfo) == 0 ||
        dladdr(static_cast<const void*>(&gLock), &selfInfo) == 0) {
        return false;
    }

    return addressInfo.dli_fbase == selfInfo.dli_fbase;
}

void* ResolveNapiSymbol(const char* name) {
    void* symbol = dlsym(RTLD_DEFAULT, name);
    if (symbol != nullptr && !IsOwnImage(symbol)) {
        return symbol;
    }

    const uint32_t imageCount = _dyld_image_count();
    for (uint32_t index = 0; index < imageCount; ++index) {
        const char* imageName = _dyld_get_image_name(index);
        if (imageName == nullptr ||
            strstr(imageName, "QQNT.framework") == nullptr ||
            strstr(imageName, "/QQNT") == nullptr) {
            continue;
        }

        void* handle = dlopen(imageName, RTLD_LAZY | RTLD_NOLOAD);
        if (handle == nullptr) {
            continue;
        }

        symbol = dlsym(handle, name);
        if (symbol != nullptr && !IsOwnImage(symbol)) {
            return symbol;
        }
    }

    static const char* const kFallbackPaths[] = {
        "/Applications/QQ.app/Contents/Frameworks/QQNT.framework/Versions/A/QQNT",
        "/Applications/QQ.app/Contents/Frameworks/QQNT.framework/QQNT",
    };
    for (const char* path : kFallbackPaths) {
        void* handle = dlopen(path, RTLD_LAZY | RTLD_NOLOAD);
        if (handle == nullptr) {
            continue;
        }

        symbol = dlsym(handle, name);
        if (symbol != nullptr && !IsOwnImage(symbol)) {
            return symbol;
        }
    }

    return nullptr;
}

template <typename T>
bool LoadNapiSymbol(const char* name, T* target) {
    void* symbol = ResolveNapiSymbol(name);
    if (symbol == nullptr) {
        Log("missing N-API symbol %s", name);
        return false;
    }

    *target = reinterpret_cast<T>(symbol);
    return true;
}

bool LoadNapiApi() {
    bool loaded = true;
    loaded &= LoadNapiSymbol("napi_define_class", &gRealDefineClass);
    loaded &= LoadNapiSymbol("napi_create_threadsafe_function", &gCreateThreadsafeFunction);
    loaded &= LoadNapiSymbol("napi_call_threadsafe_function", &gCallThreadsafeFunction);
    loaded &= LoadNapiSymbol("napi_get_cb_info", &gGetCbInfo);
    loaded &= LoadNapiSymbol("napi_create_reference", &gCreateReference);
    loaded &= LoadNapiSymbol("napi_get_reference_value", &gGetReferenceValue);
    loaded &= LoadNapiSymbol("napi_create_object", &gCreateObject);
    loaded &= LoadNapiSymbol("napi_create_int32", &gCreateInt32);
    loaded &= LoadNapiSymbol("napi_create_string_utf8", &gCreateStringUtf8);
    loaded &= LoadNapiSymbol("napi_set_named_property", &gSetNamedProperty);
    loaded &= LoadNapiSymbol("napi_get_named_property", &gGetNamedProperty);
    loaded &= LoadNapiSymbol("napi_get_boolean", &gGetBoolean);
    loaded &= LoadNapiSymbol("napi_get_null", &gGetNull);
    loaded &= LoadNapiSymbol("napi_typeof", &gTypeof);
    loaded &= LoadNapiSymbol("napi_create_function", &gCreateFunction);
    loaded &= LoadNapiSymbol("napi_coerce_to_string", &gCoerceToString);
    loaded &= LoadNapiSymbol("napi_get_value_string_utf8", &gGetValueStringUtf8);
    loaded &= LoadNapiSymbol("napi_get_property_names", &gGetPropertyNames);
    loaded &= LoadNapiSymbol("napi_get_array_length", &gGetArrayLength);
    loaded &= LoadNapiSymbol("napi_get_element", &gGetElement);
    loaded &= LoadNapiSymbol("napi_is_array", &gIsArray);
    loaded &= LoadNapiSymbol("napi_call_function", &gCallFunction);
    loaded &= LoadNapiSymbol("napi_create_array", &gCreateArray);
    loaded &= LoadNapiSymbol("napi_set_element", &gSetElement);
    loaded &= LoadNapiSymbol("napi_is_exception_pending", &gIsExceptionPending);
    loaded &= LoadNapiSymbol(
        "napi_get_and_clear_last_exception",
        &gGetAndClearLastException);
    loaded &= LoadNapiSymbol("napi_get_prototype", &gGetPrototype);
    loaded &= LoadNapiSymbol("napi_get_global", &gGetGlobal);
    loaded &= LoadNapiSymbol("napi_strict_equals", &gStrictEquals);
    return loaded;
}

napi_value CreateString(napi_env env, const char* value) {
    napi_value result = nullptr;
    if (gCreateStringUtf8 == nullptr || value == nullptr) {
        return result;
    }

    gCreateStringUtf8(env, value, strlen(value), &result);
    return result;
}

void Uint64Text(uint64_t value, char* output, size_t outputLength) {
    if (output == nullptr || outputLength == 0) {
        return;
    }

    snprintf(output, outputLength, "%llu", static_cast<unsigned long long>(value));
}

bool SetProperty(napi_env env, napi_value object, const char* name, napi_value value) {
    return object != nullptr &&
        value != nullptr &&
        gSetNamedProperty != nullptr &&
        gSetNamedProperty(env, object, name, value) == napi_ok;
}

void ThreadsafeCallback(napi_env env, napi_value, void*, void* rawData);

bool IsFunctionProperty(napi_env env, napi_value object, const char* name) {
    if (gGetNamedProperty == nullptr || gTypeof == nullptr) {
        return false;
    }

    napi_value property = nullptr;
    napi_valuetype type = napi_undefined;
    return gGetNamedProperty(env, object, name, &property) == napi_ok &&
        property != nullptr &&
        gTypeof(env, property, &type) == napi_ok &&
        type == napi_function;
}

void ClearPendingJsException(napi_env env, const char* where) {
    if (gIsExceptionPending == nullptr ||
        gGetAndClearLastException == nullptr) {
        return;
    }

    bool pending = false;
    if (gIsExceptionPending(env, &pending) != napi_ok || !pending) {
        return;
    }

    napi_value exception = nullptr;
    gGetAndClearLastException(env, &exception);
    Log("cleared a pending JS exception from %s", where);
}

bool ReadUint64Property(
    napi_env env,
    napi_value object,
    const char* name,
    uint64_t* output);

bool GetFunctionProperty(
    napi_env env,
    napi_value object,
    const char* name,
    napi_value* output);

void DumpFunctionSource(
    napi_env env,
    const char* label,
    napi_value function);

void LogLookupValueShape(
    napi_env env,
    const char* label,
    napi_value value,
    int depth);

thread_local bool gLoggingNapiEvent = false;

const char* NapiValueTypeName(napi_valuetype type) {
    switch (type) {
        case napi_undefined: return "undefined";
        case napi_null: return "null";
        case napi_boolean: return "boolean";
        case napi_number: return "number";
        case napi_string: return "string";
        case napi_symbol: return "symbol";
        case napi_object: return "object";
        case napi_function: return "function";
        case napi_external: return "external";
        case napi_bigint: return "bigint";
        default: return "unknown";
    }
}

void AppendFrameOffsets(char* output, size_t outputLength) {
    if (output == nullptr || outputLength == 0) {
        return;
    }

    output[0] = '\0';
    void* frames[14] = {};
    const int count = backtrace(frames, 14);
    size_t used = 0;
    for (int index = 1; index < count; ++index) {
        const uintptr_t address = reinterpret_cast<uintptr_t>(frames[index]);
        Dl_info info = {};
        char item[96] = {};
        if (gWrapperBase != 0 &&
            address >= gWrapperBase &&
            address - gWrapperBase < 0x10000000) {
            snprintf(
                item,
                sizeof(item),
                "%s0x%llx",
                index == 1 ? "" : ",",
                static_cast<unsigned long long>(address - gWrapperBase));
        } else if (dladdr(frames[index], &info) != 0 &&
                   info.dli_fbase != nullptr) {
            const char* name = info.dli_fname != nullptr ? info.dli_fname : "?";
            const char* base = strrchr(name, '/');
            snprintf(
                item,
                sizeof(item),
                "%s%s+0x%llx",
                index == 1 ? "" : ",",
                base != nullptr ? base + 1 : name,
                static_cast<unsigned long long>(address -
                    reinterpret_cast<uintptr_t>(info.dli_fbase)));
        } else {
            snprintf(
                item,
                sizeof(item),
                "%s0x%llx",
                index == 1 ? "" : ",",
                static_cast<unsigned long long>(address));
        }

        const size_t itemLength = strlen(item);
        if (used + itemLength + 1 >= outputLength) {
            break;
        }
        memcpy(output + used, item, itemLength);
        used += itemLength;
        output[used] = '\0';
    }
}

void LogNapiEventJson(
    napi_env env,
    const char* label,
    napi_value value,
    uint32_t limit) {
    if (env == nullptr ||
        value == nullptr ||
        gGetGlobal == nullptr ||
        gGetNamedProperty == nullptr ||
        gCallFunction == nullptr ||
        gCoerceToString == nullptr ||
        gGetValueStringUtf8 == nullptr) {
        Log("%s json=unavailable", label);
        return;
    }

    napi_value global = nullptr;
    napi_value json = nullptr;
    napi_value stringify = nullptr;
    napi_valuetype type = napi_undefined;
    if (gGetGlobal(env, &global) != napi_ok ||
        global == nullptr ||
        gGetNamedProperty(env, global, "JSON", &json) != napi_ok ||
        json == nullptr ||
        gGetNamedProperty(env, json, "stringify", &stringify) != napi_ok ||
        stringify == nullptr ||
        gTypeof(env, stringify, &type) != napi_ok ||
        type != napi_function) {
        Log("%s json stringify=unavailable", label);
        ClearPendingJsException(env, "JSON.stringify lookup");
        return;
    }

    napi_value arguments[1] = {value};
    napi_value result = nullptr;
    const napi_status status = gCallFunction(
        env,
        json,
        stringify,
        1,
        arguments,
        &result);
    if (status != napi_ok || result == nullptr) {
        Log("%s json stringify status=%d", label, static_cast<int>(status));
        ClearPendingJsException(env, "JSON.stringify call");
        return;
    }

    char stackBuffer[24576] = {};
    size_t length = 0;
    if (gGetValueStringUtf8(
            env,
            result,
            stackBuffer,
            sizeof(stackBuffer) - 1,
            &length) != napi_ok) {
        Log("%s json string conversion failed", label);
        ClearPendingJsException(env, "JSON.stringify conversion");
        return;
    }
    stackBuffer[length] = '\0';
    if (length > limit) {
        stackBuffer[limit] = '\0';
        length = limit;
    }
    Log("%s json length=%zu text=%s", label, length, stackBuffer);
}

void LogNapiEventArguments(
    napi_env env,
    const char* eventName,
    size_t argumentCount,
    const napi_value* arguments) {
    if (eventName == nullptr) {
        return;
    }

    char frames[1024] = {};
    AppendFrameOffsets(frames, sizeof(frames));
    Log(
        "NAPI_EVENT name=%s argc=%zu frames=%s",
        eventName,
        argumentCount,
        frames);

    for (size_t index = 0; index < argumentCount; ++index) {
        napi_value value = arguments != nullptr ? arguments[index] : nullptr;
        napi_valuetype type = napi_undefined;
        if (value == nullptr ||
            gTypeof == nullptr ||
            gTypeof(env, value, &type) != napi_ok) {
            Log("NAPI_EVENT_ARG name=%s index=%zu type=missing", eventName, index);
            continue;
        }

        Log(
            "NAPI_EVENT_ARG name=%s index=%zu type=%s",
            eventName,
            index,
            NapiValueTypeName(type));
        if (type == napi_object || type == napi_function) {
            char label[128] = {};
            snprintf(label, sizeof(label), "NAPI_EVENT_JSON.%s[%zu]",
                eventName, index);
            LogNapiEventJson(env, label, value, 24000);
        }
    }
}

bool HasReadableProperty(napi_env env, napi_value object, const char* name) {
    if (env == nullptr ||
        object == nullptr ||
        name == nullptr ||
        gGetNamedProperty == nullptr ||
        gTypeof == nullptr) {
        return false;
    }

    napi_value value = nullptr;
    napi_valuetype type = napi_undefined;
    return gGetNamedProperty(env, object, name, &value) == napi_ok &&
        value != nullptr &&
        gTypeof(env, value, &type) == napi_ok &&
        type != napi_undefined &&
        type != napi_null;
}

bool LooksLikeMessageRecord(napi_env env, napi_value value) {
    if (value == nullptr || gTypeof == nullptr) {
        return false;
    }

    napi_valuetype type = napi_undefined;
    if (gTypeof(env, value, &type) != napi_ok || type != napi_object) {
        return false;
    }

    return HasReadableProperty(env, value, "msgSeq") &&
        HasReadableProperty(env, value, "msgType");
}

bool LooksLikeMessageEventValue(napi_env env, napi_value value) {
    if (value == nullptr ||
        gTypeof == nullptr ||
        gGetNamedProperty == nullptr ||
        gIsArray == nullptr ||
        gGetArrayLength == nullptr ||
        gGetElement == nullptr) {
        return false;
    }

    napi_valuetype type = napi_undefined;
    if (gTypeof(env, value, &type) != napi_ok || type != napi_object) {
        return false;
    }

    bool isArray = false;
    if (gIsArray(env, value, &isArray) == napi_ok && isArray) {
        uint32_t length = 0;
        if (gGetArrayLength(env, value, &length) == napi_ok && length > 0) {
            napi_value first = nullptr;
            if (gGetElement(env, value, 0, &first) == napi_ok &&
                LooksLikeMessageRecord(env, first)) {
                return true;
            }
        }
    }

    if (LooksLikeMessageRecord(env, value)) {
        return true;
    }

    static const char* const kListNames[] = {
        "msgList",
        "messages",
        "msgs",
    };
    for (const char* name : kListNames) {
        napi_value list = nullptr;
        if (gGetNamedProperty(env, value, name, &list) != napi_ok ||
            list == nullptr) {
            continue;
        }

        bool listIsArray = false;
        uint32_t listLength = 0;
        if (gIsArray(env, list, &listIsArray) == napi_ok &&
            listIsArray &&
            gGetArrayLength(env, list, &listLength) == napi_ok &&
            listLength > 0) {
            return true;
        }
    }

    return false;
}

bool IsCapturedMessageListener(napi_env env, napi_value value) {
    if (env == nullptr ||
        value == nullptr ||
        gMsgListenerReference == nullptr ||
        gGetReferenceValue == nullptr) {
        return false;
    }
    if (gStrictEquals == nullptr) {
        LoadNapiSymbol("napi_strict_equals", &gStrictEquals);
    }
    if (gStrictEquals == nullptr) {
        return false;
    }

    napi_value listener = nullptr;
    if (gGetReferenceValue(env, gMsgListenerReference, &listener) != napi_ok ||
        listener == nullptr) {
        return false;
    }

    bool equal = false;
    return gStrictEquals(env, value, listener, &equal) == napi_ok && equal;
}

void LogCallbackArguments(
    napi_env env,
    const char* label,
    napi_value thisArgument,
    size_t argumentCount,
    const napi_value* arguments) {
    if (env == nullptr || label == nullptr) {
        return;
    }

    char frames[1024] = {};
    AppendFrameOffsets(frames, sizeof(frames));
    Log(
        "NAPI_CALLBACK name=%s argc=%zu frames=%s",
        label,
        argumentCount,
        frames);

    if (thisArgument != nullptr) {
        napi_valuetype thisType = napi_undefined;
        if (gTypeof != nullptr &&
            gTypeof(env, thisArgument, &thisType) == napi_ok) {
            Log(
                "NAPI_CALLBACK_THIS name=%s type=%s",
                label,
                NapiValueTypeName(thisType));
            if (thisType == napi_object) {
                LogNapiEventJson(
                    env,
                    "NAPI_CALLBACK_THIS_JSON",
                    thisArgument,
                    4096);
            }
        }
    }

    LogNapiEventArguments(env, label, argumentCount, arguments);
}

bool CaptureListenerFunctionReference(
    napi_env env,
    napi_value listener,
    const char* name,
    napi_ref* destination) {
    if (env == nullptr ||
        listener == nullptr ||
        name == nullptr ||
        destination == nullptr ||
        *destination != nullptr) {
        return destination != nullptr && *destination != nullptr;
    }

    if (gCreateReference == nullptr) {
        LoadNapiSymbol("napi_create_reference", &gCreateReference);
    }

    napi_value function = nullptr;
    if (gCreateReference == nullptr ||
        !GetFunctionProperty(env, listener, name, &function)) {
        Log("event probe could not capture %s", name);
        return false;
    }

    napi_ref reference = nullptr;
    const napi_status status =
        gCreateReference(env, function, 1, &reference);
    if (status != napi_ok || reference == nullptr) {
        Log(
            "event probe reference for %s failed status=%d",
            name,
            static_cast<int>(status));
        return false;
    }

    *destination = reference;
    Log("event probe captured %s", name);
    return true;
}

constexpr uintptr_t kMsgInfoAddEventTag = 0x51;
constexpr uintptr_t kMsgInfoUpdateEventTag = 0x52;

napi_value ListenerEventWrapper(napi_env env, napi_callback_info info) {
    napi_value arguments[16] = {};
    size_t argumentCount = sizeof(arguments) / sizeof(arguments[0]);
    napi_value thisArgument = nullptr;
    void* rawTag = nullptr;
    if (gGetCbInfo == nullptr ||
        gGetCbInfo(
            env,
            info,
            &argumentCount,
            arguments,
            &thisArgument,
            &rawTag) != napi_ok) {
        Log("listener event wrapper could not read callback info");
        return nullptr;
    }

    const uintptr_t tag = reinterpret_cast<uintptr_t>(rawTag);
    napi_ref originalReference = nullptr;
    const char* eventName = "unknown";
    if (tag == kMsgInfoAddEventTag) {
        originalReference = gMsgInfoAddReference;
        eventName = "onMsgInfoListAdd";
    } else if (tag == kMsgInfoUpdateEventTag) {
        originalReference = gMsgInfoUpdateReference;
        eventName = "onMsgInfoListUpdate";
    }

    if (!gLoggingNapiEvent) {
        gLoggingNapiEvent = true;
        LogCallbackArguments(
            env,
            eventName,
            thisArgument,
            argumentCount,
            arguments);
        gLoggingNapiEvent = false;
    }

    napi_value original = nullptr;
    if (originalReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gGetReferenceValue(env, originalReference, &original) != napi_ok ||
        original == nullptr ||
        gCallFunction == nullptr) {
        Log("listener event wrapper has no original for %s", eventName);
        return nullptr;
    }

    if (thisArgument == nullptr && gMsgListenerReference != nullptr) {
        gGetReferenceValue(env, gMsgListenerReference, &thisArgument);
    }

    napi_value result = nullptr;
    gLoggingNapiEvent = true;
    const napi_status status = gCallFunction(
        env,
        thisArgument,
        original,
        argumentCount,
        argumentCount > 0 ? arguments : nullptr,
        &result);
    gLoggingNapiEvent = false;
    if (status != napi_ok) {
        Log(
            "listener event wrapper forwarding %s failed status=%d",
            eventName,
            static_cast<int>(status));
        ClearPendingJsException(env, "listener event forwarding");
        return nullptr;
    }
    return result;
}

bool InstallListenerEventWrappers(napi_env env, napi_value listener) {
    if (env == nullptr ||
        listener == nullptr ||
        gCreateFunction == nullptr ||
        gSetNamedProperty == nullptr ||
        gMsgInfoAddReference == nullptr ||
        gMsgInfoUpdateReference == nullptr) {
        return false;
    }
    if (gListenerEventsWrapped) {
        return true;
    }

    napi_value addWrapper = nullptr;
    napi_value updateWrapper = nullptr;
    napi_status addStatus = gCreateFunction(
        env,
        "qqarOnMsgInfoListAdd",
        kNapiAutoLength,
        ListenerEventWrapper,
        reinterpret_cast<void*>(kMsgInfoAddEventTag),
        &addWrapper);
    napi_status updateStatus = gCreateFunction(
        env,
        "qqarOnMsgInfoListUpdate",
        kNapiAutoLength,
        ListenerEventWrapper,
        reinterpret_cast<void*>(kMsgInfoUpdateEventTag),
        &updateWrapper);
    if (addStatus != napi_ok ||
        updateStatus != napi_ok ||
        addWrapper == nullptr ||
        updateWrapper == nullptr ||
        gSetNamedProperty(
            env,
            listener,
            "onMsgInfoListAdd",
            addWrapper) != napi_ok ||
        gSetNamedProperty(
            env,
            listener,
            "onMsgInfoListUpdate",
            updateWrapper) != napi_ok) {
        Log(
            "listener event wrappers failed add=%d update=%d",
            static_cast<int>(addStatus),
            static_cast<int>(updateStatus));
        ClearPendingJsException(env, "install listener event wrappers");
        return false;
    }

    gListenerEventsWrapped = true;
    Log("listener event wrappers installed");
    return true;
}

void LogObjectFunctionNames(
    napi_env env,
    const char* label,
    napi_value object,
    uint32_t limit) {
    if (object == nullptr ||
        gGetPropertyNames == nullptr ||
        gGetArrayLength == nullptr ||
        gGetElement == nullptr ||
        gCoerceToString == nullptr ||
        gGetValueStringUtf8 == nullptr ||
        gTypeof == nullptr) {
        Log("%s method inventory unavailable", label);
        return;
    }

    napi_value names = nullptr;
    if (gGetPropertyNames(env, object, &names) != napi_ok || names == nullptr) {
        Log("%s method inventory could not read property names", label);
        ClearPendingJsException(env, "napi_get_property_names");
        return;
    }

    uint32_t count = 0;
    if (gGetArrayLength(env, names, &count) != napi_ok) {
        Log("%s method inventory could not read the name count", label);
        return;
    }

    uint32_t logged = 0;
    for (uint32_t index = 0; index < count && logged < limit; ++index) {
        napi_value key = nullptr;
        napi_value textValue = nullptr;
        napi_valuetype type = napi_undefined;
        if (gGetElement(env, names, index, &key) != napi_ok ||
            key == nullptr ||
            gCoerceToString(env, key, &textValue) != napi_ok ||
            textValue == nullptr) {
            continue;
        }

        char name[192] = {};
        size_t length = 0;
        if (gGetValueStringUtf8(
                env,
                textValue,
                name,
                sizeof(name),
                &length) != napi_ok ||
            length == 0 ||
            length >= sizeof(name)) {
            continue;
        }

        napi_value property = nullptr;
        const napi_status propertyStatus =
            gGetNamedProperty(env, object, name, &property);
        if (propertyStatus != napi_ok) {
            ClearPendingJsException(env, "method inventory property");
            continue;
        }
        if (property == nullptr ||
            gTypeof(env, property, &type) != napi_ok ||
            type != napi_function) {
            continue;
        }

        uint64_t arity = 0;
        ReadUint64Property(env, property, "length", &arity);
        Log("%s method[%u]=%s arity=%llu",
            label,
            logged,
            name,
            static_cast<unsigned long long>(arity));
        ++logged;
    }

    Log("%s method inventory total=%u logged=%u", label, count, logged);
}

bool CaptureMsgListener(napi_env env, napi_value candidate) {
    if (env == nullptr || candidate == nullptr) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    const bool alreadyCaptured = gMsgListenerReference != nullptr;
    pthread_mutex_unlock(&gLock);
    if (alreadyCaptured) {
        InstallListenerEventWrappers(env, candidate);
        return true;
    }

    const bool hasUpdate =
        IsFunctionProperty(env, candidate, "onMsgInfoListUpdate");
    const bool hasAdd = IsFunctionProperty(env, candidate, "onMsgInfoListAdd");
    Log(
        "kernel msg listener probe hasUpdate=%d hasAdd=%d",
        hasUpdate ? 1 : 0,
        hasAdd ? 1 : 0);
    LogObjectFunctionNames(env, "kernelMsgListener", candidate, 80);

    napi_value updateFunction = nullptr;
    if (GetFunctionProperty(
            env,
            candidate,
            "onMsgInfoListUpdate",
            &updateFunction)) {
        DumpFunctionSource(env, "onMsgInfoListUpdate", updateFunction);
    }
    napi_value addFunction = nullptr;
    if (GetFunctionProperty(
            env,
            candidate,
            "onMsgInfoListAdd",
            &addFunction)) {
        DumpFunctionSource(env, "onMsgInfoListAdd", addFunction);
    }
    CaptureListenerFunctionReference(
        env,
        candidate,
        "onMsgInfoListAdd",
        &gMsgInfoAddReference);
    CaptureListenerFunctionReference(
        env,
        candidate,
        "onMsgInfoListUpdate",
        &gMsgInfoUpdateReference);

    if (gCreateReference == nullptr) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    if (gMsgListenerReference == nullptr) {
        napi_status status =
            gCreateReference(env, candidate, 1, &gMsgListenerReference);
        Log("kernel msg listener reference status=%d", static_cast<int>(status));
    }
    pthread_mutex_unlock(&gLock);
    InstallListenerEventWrappers(env, candidate);
    return gMsgListenerReference != nullptr;
}

void DumpFunctionSource(
    napi_env env,
    const char* label,
    napi_value function) {
    if (function == nullptr ||
        gGetNamedProperty == nullptr ||
        gCallFunction == nullptr ||
        gCoerceToString == nullptr ||
        gGetValueStringUtf8 == nullptr) {
        Log("cannot dump %s source: bridge is incomplete", label);
        return;
    }

    napi_value toStringFunction = nullptr;
    const napi_status lookupStatus =
        gGetNamedProperty(env, function, "toString", &toStringFunction);
    if (lookupStatus != napi_ok || toStringFunction == nullptr) {
        Log("cannot dump %s source: toString lookup failed", label);
        ClearPendingJsException(env, "toString lookup");
        return;
    }

    napi_value source = nullptr;
    const napi_status callStatus = gCallFunction(
        env,
        function,
        toStringFunction,
        0,
        nullptr,
        &source);
    if (callStatus != napi_ok || source == nullptr) {
        Log(
            "cannot dump %s source: toString call status=%d",
            label,
            static_cast<int>(callStatus));
        ClearPendingJsException(env, "toString call");
        return;
    }

    napi_value textValue = nullptr;
    if (gCoerceToString(env, source, &textValue) != napi_ok ||
        textValue == nullptr) {
        Log("cannot dump %s source: string coercion failed", label);
        ClearPendingJsException(env, "toString coercion");
        return;
    }

    char buffer[8192] = {};
    size_t length = 0;
    if (gGetValueStringUtf8(
            env,
            textValue,
            buffer,
            sizeof(buffer) - 1,
            &length) != napi_ok) {
        Log("cannot dump %s source: UTF-8 conversion failed", label);
        ClearPendingJsException(env, "toString UTF-8 conversion");
        return;
    }
    buffer[length] = '\0';
    Log("=== %s source length=%zu begin ===", label, length);
    Log("%s", buffer);
    Log("=== %s source end ===", label);
}

bool GetFunctionProperty(
    napi_env env,
    napi_value object,
    const char* name,
    napi_value* output);

bool CaptureMsgService(napi_env env, napi_value candidate) {
    if (env == nullptr || candidate == nullptr) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    const bool alreadyCaptured =
        gMsgServiceReference != nullptr && gThreadsafeFunction != nullptr;
    pthread_mutex_unlock(&gLock);
    if (alreadyCaptured) {
        return true;
    }

    if (!IsFunctionProperty(env, candidate, "addKernelMsgListener") ||
        !IsFunctionProperty(env, candidate, "addLocalJsonGrayTipMsg")) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    if (gMsgServiceReference == nullptr && gCreateReference != nullptr) {
        napi_status status = gCreateReference(env, candidate, 1, &gMsgServiceReference);
        Log("msgService reference status=%d", static_cast<int>(status));
    }

    if (gThreadsafeFunction == nullptr &&
        gCreateThreadsafeFunction != nullptr &&
        gCreateStringUtf8 != nullptr) {
        napi_value resourceName = CreateString(env, "QQARRecallTip");
        napi_status status = gCreateThreadsafeFunction(
            env,
            nullptr,
            nullptr,
            resourceName,
            0,
            1,
            nullptr,
            nullptr,
            nullptr,
            ThreadsafeCallback,
            &gThreadsafeFunction);
        Log("threadsafe function status=%d", static_cast<int>(status));
    }

    if (gEnterOrExitAioReference == nullptr && gCreateReference != nullptr) {
        napi_value enterOrExitAio = nullptr;
        if (GetFunctionProperty(
                env,
                candidate,
                "enterOrExitAio",
                &enterOrExitAio)) {
            napi_ref reference = nullptr;
            const napi_status status =
                gCreateReference(env, enterOrExitAio, 1, &reference);
            if (status == napi_ok && reference != nullptr) {
                gEnterOrExitAioReference = reference;
                Log("captured enterOrExitAio for argument probe");
            } else {
                Log(
                    "could not reference enterOrExitAio status=%d",
                    static_cast<int>(status));
            }
        } else {
            Log("enterOrExitAio is unavailable on msgService");
        }
    }
    pthread_mutex_unlock(&gLock);

    Log("captured the kernel message service");
    if (!gLoggedMsgServiceMethods) {
        gLoggedMsgServiceMethods = true;
        LogObjectFunctionNames(env, "msgService", candidate, 220);
        if (gGetPrototype != nullptr) {
            napi_value prototype = nullptr;
            if (gGetPrototype(env, candidate, &prototype) == napi_ok &&
                prototype != nullptr) {
                LogObjectFunctionNames(
                    env,
                    "msgService.prototype",
                    prototype,
                    220);
            }
        }
        static const char* const kListenerNames[] = {
            "getKernelMsgListener",
            "getMsgListener",
            "getKernelMsgListeners",
            "kernelMsgListener",
            "msgListener",
            "listener",
        };
        for (const char* name : kListenerNames) {
            napi_value value = nullptr;
            napi_valuetype type = napi_undefined;
            const napi_status status =
                gGetNamedProperty != nullptr
                ? gGetNamedProperty(env, candidate, name, &value)
                : napi_generic_failure;
            if (status != napi_ok || value == nullptr) {
                Log("msgService listener probe %s=missing", name);
                continue;
            }
            gTypeof(env, value, &type);
            Log(
                "msgService listener probe %s type=%d",
                name,
                static_cast<int>(type));
        }
    }
    return true;
}

bool CaptureRecentContactService(napi_env env, napi_value candidate) {
    if (env == nullptr ||
        candidate == nullptr ||
        gCreateReference == nullptr) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    const bool alreadyCaptured =
        gRecentContactServiceReference != nullptr &&
        gEnterOrExitMsgListReference != nullptr;
    pthread_mutex_unlock(&gLock);
    if (alreadyCaptured) {
        return true;
    }

    napi_value enterOrExitMsgList = nullptr;
    if (!GetFunctionProperty(
            env,
            candidate,
            "enterOrExitMsgList",
            &enterOrExitMsgList)) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    if (gRecentContactServiceReference == nullptr) {
        const napi_status status =
            gCreateReference(env, candidate, 1, &gRecentContactServiceReference);
        Log("recentContactService reference status=%d", static_cast<int>(status));
    }
    if (gEnterOrExitMsgListReference == nullptr) {
        const napi_status status = gCreateReference(
            env,
            enterOrExitMsgList,
            1,
            &gEnterOrExitMsgListReference);
        Log("enterOrExitMsgList reference status=%d", static_cast<int>(status));
    }
    pthread_mutex_unlock(&gLock);

    if (gRecentContactServiceReference != nullptr &&
        gEnterOrExitMsgListReference != nullptr) {
        Log("captured recent contact service for session reload probe");
        return true;
    }
    return false;
}

bool CaptureSession(napi_env env, napi_value candidate) {
    if (env == nullptr ||
        candidate == nullptr ||
        gCreateReference == nullptr) {
        return false;
    }

    pthread_mutex_lock(&gLock);
    const bool alreadyCaptured = gSessionReference != nullptr;
    pthread_mutex_unlock(&gLock);
    if (alreadyCaptured) {
        return true;
    }

    napi_ref reference = nullptr;
    const napi_status status =
        gCreateReference(env, candidate, 1, &reference);
    if (status != napi_ok || reference == nullptr) {
        Log("session reference status=%d", static_cast<int>(status));
        return false;
    }

    pthread_mutex_lock(&gLock);
    if (gSessionReference == nullptr) {
        gSessionReference = reference;
    }
    pthread_mutex_unlock(&gLock);
    Log("captured the wrapper session for message-list reload");
    return true;
}

bool CaptureRecentContactServiceFromSession(napi_env env) {
    if (env == nullptr ||
        gRecentContactServiceReference != nullptr) {
        return gRecentContactServiceReference != nullptr;
    }

    napi_value session = nullptr;
    if (gSessionReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gGetReferenceValue(env, gSessionReference, &session) != napi_ok ||
        session == nullptr) {
        return false;
    }

    napi_value getService = nullptr;
    if (!GetFunctionProperty(
            env,
            session,
            "getRecentContactService",
            &getService)) {
        Log("getRecentContactService is unavailable on the wrapper session");
        return false;
    }

    napi_value service = nullptr;
    const napi_status status =
        gCallFunction(env, session, getService, 0, nullptr, &service);
    if (status != napi_ok || service == nullptr) {
        Log("getRecentContactService call failed status=%d", static_cast<int>(status));
        return false;
    }

    return CaptureRecentContactService(env, service);
}

struct AsyncTipContext {
    RecallEvent* event;
};

bool IsC2CPeer(const RecallEvent* event) {
    return event != nullptr &&
        event->peer[0] == 'u' &&
        event->peer[1] == '_';
}

bool GetFunctionProperty(
    napi_env env,
    napi_value object,
    const char* name,
    napi_value* output) {
    if (output == nullptr) {
        return false;
    }

    *output = nullptr;
    napi_valuetype type = napi_undefined;
    return gGetNamedProperty(env, object, name, output) == napi_ok &&
        *output != nullptr &&
        gTypeof(env, *output, &type) == napi_ok &&
        type == napi_function;
}

bool BuildPeerObject(napi_env env, const RecallEvent* event, napi_value* output) {
    if (event == nullptr || output == nullptr) {
        return false;
    }

    const bool isC2C = IsC2CPeer(event);
    const int32_t contactChatType = isC2C
        ? 1
        : (event->chatType >= 2 ? event->chatType : 2);
    napi_value peerObject = nullptr;
    napi_value chatType = nullptr;
    napi_value guildId = CreateString(env, "");
    napi_value peerUid = CreateString(env, event->peer);
    if (gCreateObject(env, &peerObject) != napi_ok ||
        gCreateInt32(env, contactChatType, &chatType) != napi_ok ||
        !SetProperty(env, peerObject, "chatType", chatType) ||
        !SetProperty(env, peerObject, "guildId", guildId) ||
        !SetProperty(env, peerObject, "peerUid", peerUid)) {
        return false;
    }

    *output = peerObject;
    return true;
}

bool ReadUint64Property(
    napi_env env,
    napi_value object,
    const char* name,
    uint64_t* output) {
    if (object == nullptr || name == nullptr || output == nullptr) {
        return false;
    }

    napi_value value = nullptr;
    napi_valuetype type = napi_undefined;
    if (gGetNamedProperty(env, object, name, &value) != napi_ok ||
        value == nullptr ||
        gTypeof(env, value, &type) != napi_ok ||
        type == napi_undefined ||
        type == napi_null) {
        return false;
    }

    napi_value textValue = nullptr;
    if (gCoerceToString(env, value, &textValue) != napi_ok || textValue == nullptr) {
        return false;
    }

    char text[64] = {};
    size_t length = 0;
    if (gGetValueStringUtf8(env, textValue, text, sizeof(text), &length) != napi_ok ||
        length == 0) {
        return false;
    }

    errno = 0;
    char* end = nullptr;
    const unsigned long long parsed = strtoull(text, &end, 10);
    if (errno != 0 || end == text || *end != '\0') {
        return false;
    }

    *output = static_cast<uint64_t>(parsed);
    return true;
}

bool ReadFirstUint64Property(
    napi_env env,
    napi_value object,
    const char* const* names,
    size_t count,
    uint64_t* output) {
    for (size_t index = 0; index < count; ++index) {
        if (ReadUint64Property(env, object, names[index], output)) {
            return true;
        }
    }

    return false;
}

bool ReadUint64Value(napi_env env, napi_value value, uint64_t* output) {
    if (value == nullptr || output == nullptr) {
        return false;
    }

    napi_valuetype type = napi_undefined;
    if (gTypeof(env, value, &type) != napi_ok ||
        type == napi_undefined ||
        type == napi_null) {
        return false;
    }

    if (type == napi_object) {
        return ReadUint64Property(env, value, "msgId", output);
    }

    napi_value textValue = nullptr;
    if (gCoerceToString(env, value, &textValue) != napi_ok || textValue == nullptr) {
        return false;
    }

    char text[64] = {};
    size_t length = 0;
    if (gGetValueStringUtf8(env, textValue, text, sizeof(text), &length) != napi_ok ||
        length == 0) {
        return false;
    }

    errno = 0;
    char* end = nullptr;
    const unsigned long long parsed = strtoull(text, &end, 10);
    if (errno != 0 || end == text || *end != '\0') {
        return false;
    }

    *output = static_cast<uint64_t>(parsed);
    return true;
}

bool AttachPromiseHandlers(
    napi_env env,
    napi_value promise,
    void* data,
    napi_callback onResolved,
    napi_callback onRejected) {
    if (promise == nullptr ||
        gCreateFunction == nullptr ||
        gGetNamedProperty == nullptr ||
        gCallFunction == nullptr) {
        return false;
    }

    napi_value thenFunction = nullptr;
    if (!GetFunctionProperty(env, promise, "then", &thenFunction)) {
        return false;
    }

    napi_value resolveCallback = nullptr;
    napi_value rejectCallback = nullptr;
    if (gCreateFunction(
            env,
            "qqarPromiseResolved",
            kNapiAutoLength,
            onResolved,
            data,
            &resolveCallback) != napi_ok ||
        gCreateFunction(
            env,
            "qqarPromiseRejected",
            kNapiAutoLength,
            onRejected,
            data,
            &rejectCallback) != napi_ok) {
        return false;
    }

    napi_value argv[2] = {resolveCallback, rejectCallback};
    napi_value ignored = nullptr;
    return gCallFunction(env, promise, thenFunction, 2, argv, &ignored) == napi_ok;
}

void DeliverRecallTip(napi_env env, RecallEvent* event);
void ReloadMessageList(napi_env env, const char* peer);

void* DispatchMessageListReload(void* rawContext) {
    RecallEvent* event = static_cast<RecallEvent*>(rawContext);
    if (event == nullptr) {
        return nullptr;
    }

    usleep(120000);
    pthread_mutex_lock(&gLock);
    napi_threadsafe_function function = gThreadsafeFunction;
    pthread_mutex_unlock(&gLock);
    if (function == nullptr || gCallThreadsafeFunction == nullptr) {
        Log("skip message-list reload: threadsafe function is not ready");
        free(event);
        return nullptr;
    }

    const napi_status status = gCallThreadsafeFunction(
        function,
        event,
        napi_tsfn_nonblocking);
    if (status != napi_ok) {
        Log(
            "message-list reload dispatch failed: %d",
            static_cast<int>(status));
        free(event);
    }
    return nullptr;
}

void ScheduleMessageListReload(const char* peer) {
    auto* event = static_cast<RecallEvent*>(
        calloc(1, sizeof(RecallEvent)));
    if (event == nullptr) {
        return;
    }

    event->reloadOnly = true;
    snprintf(
        event->peer,
        sizeof(event->peer),
        "%s",
        peer != nullptr ? peer : "");

    pthread_t thread = {};
    if (pthread_create(
            &thread,
            nullptr,
            DispatchMessageListReload,
            event) == 0) {
        pthread_detach(thread);
        return;
    }

    free(event);
    Log("could not schedule the message-list reload");
}

const char* ValueTypeName(napi_valuetype type) {
    switch (type) {
        case napi_undefined: return "undefined";
        case napi_null: return "null";
        case napi_boolean: return "boolean";
        case napi_number: return "number";
        case napi_string: return "string";
        case napi_symbol: return "symbol";
        case napi_object: return "object";
        case napi_function: return "function";
        case napi_external: return "external";
        case napi_bigint: return "bigint";
        default: return "unknown";
    }
}

void LogLookupValueShape(
    napi_env env,
    const char* label,
    napi_value value,
    int depth) {
    napi_valuetype type = napi_undefined;
    if (value == nullptr || gTypeof(env, value, &type) != napi_ok) {
        Log("%s type=missing", label);
        return;
    }

    Log("%s type=%s", label, ValueTypeName(type));
    if (type != napi_object || depth > 1) {
        return;
    }

    bool isArray = false;
    if (gIsArray != nullptr && gIsArray(env, value, &isArray) == napi_ok && isArray) {
        uint32_t length = 0;
        if (gGetArrayLength != nullptr &&
            gGetArrayLength(env, value, &length) == napi_ok) {
            Log("%s arrayLength=%u", label, length);
        }
        if (length > 0 && gGetElement != nullptr) {
            napi_value first = nullptr;
            if (gGetElement(env, value, 0, &first) == napi_ok && first != nullptr) {
                char childLabel[96] = {};
                snprintf(childLabel, sizeof(childLabel), "%s[0]", label);
                LogLookupValueShape(env, childLabel, first, depth + 1);
            }
        }
        return;
    }

    napi_value names = nullptr;
    if (gGetPropertyNames == nullptr ||
        gGetPropertyNames(env, value, &names) != napi_ok ||
        names == nullptr ||
        gGetArrayLength == nullptr ||
        gGetElement == nullptr) {
        Log("%s keys=unavailable", label);
        return;
    }

    uint32_t keyCount = 0;
    if (gGetArrayLength(env, names, &keyCount) != napi_ok) {
        Log("%s keys=unreadable", label);
        return;
    }
    Log("%s keys=%u", label, keyCount);
    const uint32_t limit = keyCount < 80 ? keyCount : 80;
    for (uint32_t index = 0; index < limit; ++index) {
        napi_value key = nullptr;
        napi_value keyText = nullptr;
        char keyBuffer[160] = {};
        size_t keyLength = 0;
        if (gGetElement(env, names, index, &key) != napi_ok ||
            key == nullptr ||
            gCoerceToString(env, key, &keyText) != napi_ok ||
            keyText == nullptr ||
            gGetValueStringUtf8(
                env,
                keyText,
                keyBuffer,
                sizeof(keyBuffer),
                &keyLength) != napi_ok) {
            continue;
        }
        Log("%s key[%u]=%s", label, index, keyBuffer);

        if (depth == 0 &&
            (strcmp(keyBuffer, "msgRecord") == 0 ||
             strcmp(keyBuffer, "msg") == 0 ||
             strcmp(keyBuffer, "message") == 0 ||
             strcmp(keyBuffer, "msgList") == 0 ||
             strcmp(keyBuffer, "msgs") == 0 ||
             strcmp(keyBuffer, "records") == 0 ||
             strcmp(keyBuffer, "msgsRsp") == 0 ||
             strcmp(keyBuffer, "msgRsp") == 0 ||
             strcmp(keyBuffer, "data") == 0)) {
            napi_value child = nullptr;
            if (gGetNamedProperty(env, value, keyBuffer, &child) == napi_ok &&
                child != nullptr) {
                char childLabel[160] = {};
                snprintf(childLabel, sizeof(childLabel), "%s.%s", label, keyBuffer);
                LogLookupValueShape(env, childLabel, child, depth + 1);
            }
        }
    }
}

napi_value OnMessageLookupResolved(napi_env env, napi_callback_info info) {
    napi_value arguments[1] = {};
    size_t argumentCount = 1;
    void* rawContext = nullptr;
    if (gGetCbInfo(
            env,
            info,
            &argumentCount,
            arguments,
            nullptr,
            &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<AsyncTipContext*>(rawContext);
    RecallEvent* event = context->event;
    if (event == nullptr) {
        free(context);
        return nullptr;
    }

    napi_value message = argumentCount > 0 ? arguments[0] : nullptr;
    Log(
        "getSingleMsg result argumentCount=%zu peer=%s lookupSeq=%llu",
        argumentCount,
        event->peer,
        static_cast<unsigned long long>(event->seq));
    LogLookupValueShape(env, "getSingleMsg.result", message, 0);
    if (message != nullptr) {
        bool isArray = false;
        uint32_t arrayLength = 0;
        if (gIsArray != nullptr &&
            gGetArrayLength != nullptr &&
            gGetElement != nullptr &&
            gIsArray(env, message, &isArray) == napi_ok &&
            isArray &&
            gGetArrayLength(env, message, &arrayLength) == napi_ok &&
            arrayLength > 0) {
            napi_value first = nullptr;
            if (gGetElement(env, message, 0, &first) == napi_ok && first != nullptr) {
                message = first;
                Log("getSingleMsg.result unwrapped first array element");
            }
        }
    }
    if (message != nullptr) {
        napi_value msgList = nullptr;
        napi_valuetype listType = napi_undefined;
        if (gGetNamedProperty(env, message, "msgList", &msgList) == napi_ok &&
            msgList != nullptr &&
            gTypeof(env, msgList, &listType) == napi_ok &&
            listType == napi_object &&
            gIsArray != nullptr &&
            gGetArrayLength != nullptr &&
            gGetElement != nullptr) {
            bool isArray = false;
            uint32_t arrayLength = 0;
            if (gIsArray(env, msgList, &isArray) == napi_ok &&
                isArray &&
                gGetArrayLength(env, msgList, &arrayLength) == napi_ok &&
                arrayLength > 0) {
                napi_value first = nullptr;
                if (gGetElement(env, msgList, 0, &first) == napi_ok &&
                    first != nullptr) {
                    message = first;
                    Log("getSingleMsg.result unwrapped msgList[0]");
                }
            }
        }
    }
    if (message != nullptr) {
        LogLookupValueShape(env, "getSingleMsg.record", message, 0);
    }
    uint64_t value = 0;
    bool foundMsgId = false;
    bool foundMsgSeq = false;
    bool foundCliSeq = false;
    bool foundMsgTime = false;
    bool foundMsgRandom = false;
    if (message != nullptr) {
        foundMsgId = ReadUint64Property(env, message, "msgId", &value);
        if (foundMsgId) {
            event->msgId = value;
        }
        foundMsgSeq = ReadUint64Property(env, message, "msgSeq", &value);
        if (foundMsgSeq) {
            event->msgSeq = value;
        }
        static const char* const kCliSeqNames[] = {"clientSeq", "cliSeq"};
        foundCliSeq = ReadFirstUint64Property(
            env,
            message,
            kCliSeqNames,
            sizeof(kCliSeqNames) / sizeof(kCliSeqNames[0]),
            &value);
        if (foundCliSeq) {
            event->cliSeq = value;
        }
        foundMsgTime = ReadUint64Property(env, message, "msgTime", &value);
        if (foundMsgTime) {
            event->msgTime = value;
        }
        foundMsgRandom = ReadUint64Property(env, message, "msgRandom", &value);
        if (foundMsgRandom) {
            event->msgRandom = value;
        }
    }

    Log(
        "getSingleMsg resolved peer=%s lookupSeq=%llu "
        "msgId=%llu(%d) msgSeq=%llu(%d) cliSeq=%llu(%d) "
        "msgTime=%llu(%d) msgRandom=%llu(%d)",
        event->peer,
        static_cast<unsigned long long>(event->seq),
        static_cast<unsigned long long>(event->msgId),
        foundMsgId ? 1 : 0,
        static_cast<unsigned long long>(event->msgSeq),
        foundMsgSeq ? 1 : 0,
        static_cast<unsigned long long>(event->cliSeq),
        foundCliSeq ? 1 : 0,
        static_cast<unsigned long long>(event->msgTime),
        foundMsgTime ? 1 : 0,
        static_cast<unsigned long long>(event->msgRandom),
        foundMsgRandom ? 1 : 0);
    event->hasAnchor =
        event->msgId != 0 &&
        event->msgSeq != 0;

    DeliverRecallTip(env, event);
    free(context);
    return nullptr;
}

napi_value OnMessageLookupRejected(napi_env env, napi_callback_info info) {
    void* rawContext = nullptr;
    if (gGetCbInfo(env, info, nullptr, nullptr, nullptr, &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<AsyncTipContext*>(rawContext);
    RecallEvent* event = context->event;
    if (event != nullptr) {
        Log(
            "getSingleMsg rejected; using the bottom fallback peer=%s seq=%llu",
            event->peer,
            static_cast<unsigned long long>(event->seq));
        event->hasAnchor = false;
        DeliverRecallTip(env, event);
    }

    free(context);
    return nullptr;
}

struct InsertedTipProbe {
    RecallEvent* event;
    uint64_t grayMsgId;
};

void LogMessageIdentity(
    napi_env env,
    const char* label,
    napi_value message) {
    uint64_t msgId = 0;
    uint64_t msgSeq = 0;
    uint64_t msgType = 0;
    uint64_t subMsgType = 0;
    uint64_t msgTime = 0;
    ReadUint64Property(env, message, "msgId", &msgId);
    ReadUint64Property(env, message, "msgSeq", &msgSeq);
    ReadUint64Property(env, message, "msgType", &msgType);
    ReadUint64Property(env, message, "subMsgType", &subMsgType);
    ReadUint64Property(env, message, "msgTime", &msgTime);
    Log(
        "%s msgId=%llu msgSeq=%llu msgType=%llu subMsgType=%llu msgTime=%llu",
        label,
        static_cast<unsigned long long>(msgId),
        static_cast<unsigned long long>(msgSeq),
        static_cast<unsigned long long>(msgType),
        static_cast<unsigned long long>(subMsgType),
        static_cast<unsigned long long>(msgTime));
}

bool NotifyMsgListUpdate(napi_env env, napi_value list) {
    if (gMsgListenerReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gCallFunction == nullptr) {
        Log("cannot notify onMsgInfoListUpdate: bridge is incomplete");
        return false;
    }

    napi_value listener = nullptr;
    if (gGetReferenceValue(env, gMsgListenerReference, &listener) != napi_ok ||
        listener == nullptr) {
        Log("cannot notify onMsgInfoListUpdate: listener is gone");
        return false;
    }

    napi_value updateFunction = nullptr;
    if (!GetFunctionProperty(
            env,
            listener,
            "onMsgInfoListUpdate",
            &updateFunction)) {
        Log("listener has no onMsgInfoListUpdate function");
        return false;
    }

    napi_value arguments[1] = {list};
    napi_value result = nullptr;
    const napi_status status = gCallFunction(
        env,
        listener,
        updateFunction,
        1,
        arguments,
        &result);
    Log("onMsgInfoListUpdate invoked status=%d", static_cast<int>(status));
    ClearPendingJsException(env, "onMsgInfoListUpdate");
    return status == napi_ok;
}

void LogElementArrayShape(napi_env env, napi_value message) {
    if (message == nullptr ||
        gGetNamedProperty == nullptr ||
        gIsArray == nullptr ||
        gGetArrayLength == nullptr ||
        gGetElement == nullptr) {
        return;
    }

    napi_value elements = nullptr;
    bool isArray = false;
    uint32_t count = 0;
    if (gGetNamedProperty(env, message, "elements", &elements) != napi_ok ||
        elements == nullptr ||
        gIsArray(env, elements, &isArray) != napi_ok ||
        !isArray ||
        gGetArrayLength(env, elements, &count) != napi_ok) {
        Log("inserted gray tip has no readable elements array");
        return;
    }

    Log("inserted gray tip elements length=%u", count);
    for (uint32_t index = 0; index < count && index < 4; ++index) {
        napi_value element = nullptr;
        if (gGetElement(env, elements, index, &element) != napi_ok ||
            element == nullptr) {
            continue;
        }

        char label[64] = {};
        snprintf(label, sizeof(label), "insertedGrayTip.elements[%u]", index);
        LogLookupValueShape(env, label, element, 1);
    }
}

napi_value OnInsertedTipProbeResolved(
    napi_env env,
    napi_callback_info info) {
    napi_value arguments[1] = {};
    size_t argumentCount = 1;
    void* rawContext = nullptr;
    if (gGetCbInfo(
            env,
            info,
            &argumentCount,
            arguments,
            nullptr,
            &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<InsertedTipProbe*>(rawContext);
    RecallEvent* event = context->event;
    napi_value result = argumentCount > 0 ? arguments[0] : nullptr;
    napi_value list = nullptr;
    bool isArray = false;
    uint32_t count = 0;
    if (result != nullptr &&
        gGetNamedProperty != nullptr &&
        gGetNamedProperty(env, result, "msgList", &list) == napi_ok &&
        list != nullptr &&
        gIsArray != nullptr &&
        gIsArray(env, list, &isArray) == napi_ok &&
        isArray &&
        gGetArrayLength != nullptr &&
        gGetArrayLength(env, list, &count) == napi_ok) {
        Log(
            "inserted tip probe peer=%s seq=%llu grayMsgId=%llu msgListLength=%u",
            event != nullptr ? event->peer : "",
            static_cast<unsigned long long>(event != nullptr ? event->seq : 0),
            static_cast<unsigned long long>(context->grayMsgId),
            count);
    } else {
        Log(
            "inserted tip probe got no msgList peer=%s grayMsgId=%llu",
            event != nullptr ? event->peer : "",
            static_cast<unsigned long long>(context->grayMsgId));
        count = 0;
    }

    napi_value grayTipMessage = nullptr;
    napi_value anchorMessage = nullptr;
    for (uint32_t index = 0; index < count && index < 32; ++index) {
        napi_value message = nullptr;
        if (gGetElement == nullptr ||
            gGetElement(env, list, index, &message) != napi_ok ||
            message == nullptr) {
            continue;
        }

        char label[64] = {};
        snprintf(label, sizeof(label), "inserted tip probe msgList[%u]", index);
        LogMessageIdentity(env, label, message);

        uint64_t msgId = 0;
        uint64_t msgType = 0;
        uint64_t msgSeq = 0;
        ReadUint64Property(env, message, "msgId", &msgId);
        ReadUint64Property(env, message, "msgType", &msgType);
        ReadUint64Property(env, message, "msgSeq", &msgSeq);
        const bool sameSequence =
            event == nullptr ||
            event->msgSeq == 0 ||
            msgSeq == event->msgSeq;
        if (sameSequence && msgType == 5 && grayTipMessage == nullptr) {
            grayTipMessage = message;
            Log(
                "inserted gray tip candidate at msgList[%u] "
                "msgId=%llu requestedGrayMsgId=%llu",
                index,
                static_cast<unsigned long long>(msgId),
                static_cast<unsigned long long>(context->grayMsgId));
        }
        if (sameSequence &&
            msgType != 5 &&
            anchorMessage == nullptr &&
            (msgId == context->grayMsgId ||
             (event != nullptr && msgId == event->msgId))) {
            anchorMessage = message;
            Log(
                "inserted tip anchor candidate at msgList[%u] msgId=%llu",
                index,
                static_cast<unsigned long long>(msgId));
        }
    }

    napi_value matched = grayTipMessage != nullptr
        ? grayTipMessage
        : anchorMessage;
    if (matched != nullptr) {
        Log(
            "inserted tip probe selected %s",
            grayTipMessage != nullptr ? "the gray tip record" : "the anchor record");
        LogLookupValueShape(env, "insertedGrayTip.record", matched, 0);
        LogElementArrayShape(env, matched);
        NotifyMsgListUpdate(env, list);
    } else {
        Log(
            "inserted gray tip object was not present in getSingleMsg peer=%s "
            "seq=%llu grayMsgId=%llu",
            event != nullptr ? event->peer : "",
            static_cast<unsigned long long>(event != nullptr ? event->seq : 0),
            static_cast<unsigned long long>(context->grayMsgId));
    }

    free(event);
    free(context);
    return nullptr;
}

napi_value OnInsertedTipProbeRejected(
    napi_env env,
    napi_callback_info info) {
    void* rawContext = nullptr;
    if (gGetCbInfo(env, info, nullptr, nullptr, nullptr, &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<InsertedTipProbe*>(rawContext);
    Log(
        "inserted tip probe rejected peer=%s grayMsgId=%llu",
        context->event != nullptr ? context->event->peer : "",
        static_cast<unsigned long long>(context->grayMsgId));
    free(context->event);
    free(context);
    return nullptr;
}

bool StartInsertedTipProbe(
    napi_env env,
    RecallEvent* event,
    uint64_t grayMsgId) {
    if (event == nullptr ||
        gMsgServiceReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gCallFunction == nullptr ||
        gCreateStringUtf8 == nullptr) {
        Log("inserted tip probe prerequisites are missing");
        return false;
    }

    napi_value msgService = nullptr;
    if (gGetReferenceValue(env, gMsgServiceReference, &msgService) != napi_ok ||
        msgService == nullptr) {
        Log("inserted tip probe could not resolve msgService");
        return false;
    }

    napi_value getSingleMsg = nullptr;
    if (!GetFunctionProperty(env, msgService, "getSingleMsg", &getSingleMsg)) {
        Log("inserted tip probe could not find getSingleMsg");
        return false;
    }

    napi_value peerObject = nullptr;
    if (!BuildPeerObject(env, event, &peerObject)) {
        Log("inserted tip probe could not build the peer object");
        return false;
    }

    char seqText[32] = {};
    Uint64Text(event->msgSeq, seqText, sizeof(seqText));
    napi_value arguments[2] = {
        peerObject,
        CreateString(env, seqText),
    };
    napi_value promise = nullptr;
    if (gCallFunction(
            env,
            msgService,
            getSingleMsg,
            2,
            arguments,
            &promise) != napi_ok ||
        promise == nullptr) {
        Log("inserted tip probe getSingleMsg call failed");
        return false;
    }

    auto* context = static_cast<InsertedTipProbe*>(
        calloc(1, sizeof(InsertedTipProbe)));
    if (context == nullptr) {
        return false;
    }
    context->event = event;
    context->grayMsgId = grayMsgId;
    if (!AttachPromiseHandlers(
            env,
            promise,
            context,
            OnInsertedTipProbeResolved,
            OnInsertedTipProbeRejected)) {
        free(context);
        Log("inserted tip probe could not attach promise handlers");
        return false;
    }

    Log(
        "inserted tip probe requested peer=%s seq=%llu grayMsgId=%llu",
        event->peer,
        static_cast<unsigned long long>(event->msgSeq),
        static_cast<unsigned long long>(grayMsgId));
    return true;
}

napi_value OnExtendedTipResolved(napi_env env, napi_callback_info info) {
    napi_value arguments[1] = {};
    size_t argumentCount = 1;
    void* rawContext = nullptr;
    if (gGetCbInfo(
            env,
            info,
            &argumentCount,
            arguments,
            nullptr,
            &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<AsyncTipContext*>(rawContext);
    RecallEvent* event = context->event;
    if (event == nullptr) {
        free(context);
        return nullptr;
    }

    uint64_t resultId = 0;
    const bool numeric = argumentCount > 0 &&
        ReadUint64Value(env, arguments[0], &resultId);
    if (!numeric || resultId == 0) {
        Log(
            "extended gray tip was not acknowledged; using the bottom fallback "
            "peer=%s seq=%llu numeric=%d result=%llu",
            event->peer,
            static_cast<unsigned long long>(event->seq),
            numeric ? 1 : 0,
            static_cast<unsigned long long>(resultId));
        event->hasAnchor = false;
        DeliverRecallTip(env, event);
    } else {
        Log(
            "extended gray tip accepted peer=%s seq=%llu grayMsgId=%llu",
            event->peer,
            static_cast<unsigned long long>(event->seq),
            static_cast<unsigned long long>(resultId));
        ScheduleMessageListReload(event->peer);
        free(event);
    }

    free(context);
    return nullptr;
}

napi_value OnExtendedTipRejected(napi_env env, napi_callback_info info) {
    void* rawContext = nullptr;
    if (gGetCbInfo(env, info, nullptr, nullptr, nullptr, &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<AsyncTipContext*>(rawContext);
    RecallEvent* event = context->event;
    if (event != nullptr) {
        Log(
            "extended gray tip rejected; using the bottom fallback peer=%s seq=%llu",
            event->peer,
            static_cast<unsigned long long>(event->seq));
        event->hasAnchor = false;
        DeliverRecallTip(env, event);
    }

    free(context);
    return nullptr;
}

struct ReloadPromiseContext {
    char peer[kMaxPeerLength];
    char method[64];
};

napi_value OnReloadPromiseResolved(
    napi_env env,
    napi_callback_info info) {
    napi_value arguments[1] = {};
    size_t argumentCount = 1;
    void* rawContext = nullptr;
    if (gGetCbInfo(
            env,
            info,
            &argumentCount,
            arguments,
            nullptr,
            &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<ReloadPromiseContext*>(rawContext);
    uint64_t resultId = 0;
    ReadUint64Value(
        env,
        argumentCount > 0 ? arguments[0] : nullptr,
        &resultId);
    Log(
        "message-list reload resolved method=%s peer=%s result=%llu",
        context->method,
        context->peer,
        static_cast<unsigned long long>(resultId));
    free(context);
    return nullptr;
}

napi_value OnReloadPromiseRejected(
    napi_env env,
    napi_callback_info info) {
    void* rawContext = nullptr;
    if (gGetCbInfo(env, info, nullptr, nullptr, nullptr, &rawContext) != napi_ok ||
        rawContext == nullptr) {
        return nullptr;
    }

    auto* context = static_cast<ReloadPromiseContext*>(rawContext);
    Log(
        "message-list reload rejected method=%s peer=%s",
        context->method,
        context->peer);
    ClearPendingJsException(env, "message-list reload");
    free(context);
    return nullptr;
}

bool SetInt32Property(
    napi_env env,
    napi_value object,
    const char* name,
    int32_t value) {
    napi_value number = nullptr;
    return gCreateInt32(env, value, &number) == napi_ok &&
        SetProperty(env, object, name, number);
}

bool InvokeRecentContactListReload(
    napi_env env,
    const char* peer) {
    if (env == nullptr ||
        gRecentContactServiceReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gCreateObject == nullptr ||
        gCreateArray == nullptr ||
        gSetElement == nullptr ||
        gCallFunction == nullptr) {
        return false;
    }

    napi_value service = nullptr;
    if (gGetReferenceValue(
            env,
            gRecentContactServiceReference,
            &service) != napi_ok ||
        service == nullptr) {
        return false;
    }

    napi_value function = nullptr;
    if (!GetFunctionProperty(
            env,
            service,
            "enterOrExitMsgList",
            &function)) {
        Log("enterOrExitMsgList is unavailable");
        return false;
    }

    napi_value list = nullptr;
    if (gCreateArray(env, &list) != napi_ok || list == nullptr) {
        return false;
    }

    const int32_t options[] = {2, 1};
    for (uint32_t index = 0; index < 2; ++index) {
        napi_value item = nullptr;
        if (gCreateObject(env, &item) != napi_ok ||
            item == nullptr ||
            !SetInt32Property(env, item, "msgListType", 1) ||
            !SetInt32Property(env, item, "option", options[index]) ||
            gSetElement(env, list, index, item) != napi_ok) {
            Log("could not construct enterOrExitMsgList item=%u", index);
            return false;
        }
    }

    napi_value arguments[1] = {list};
    napi_value promise = nullptr;
    const napi_status status =
        gCallFunction(env, service, function, 1, arguments, &promise);
    if (status != napi_ok || promise == nullptr) {
        Log(
            "enterOrExitMsgList call failed status=%d",
            static_cast<int>(status));
        return false;
    }

    auto* context = static_cast<ReloadPromiseContext*>(
        calloc(1, sizeof(ReloadPromiseContext)));
    if (context != nullptr) {
        snprintf(
            context->peer,
            sizeof(context->peer),
            "%s",
            peer != nullptr ? peer : "");
        snprintf(
            context->method,
            sizeof(context->method),
            "%s",
            "enterOrExitMsgList");
        if (!AttachPromiseHandlers(
                env,
                promise,
                context,
                OnReloadPromiseResolved,
                OnReloadPromiseRejected)) {
            free(context);
        }
    }

    Log(
        "requested message-list reload peer=%s type=1 exit+enter",
        peer != nullptr ? peer : "");
    return true;
}

bool InvokeAioReload(
    napi_env env,
    const char* peer) {
    if (env == nullptr ||
        gMsgServiceReference == nullptr ||
        gGetReferenceValue == nullptr ||
        gCreateObject == nullptr ||
        gCreateArray == nullptr ||
        gSetElement == nullptr ||
        gCallFunction == nullptr ||
        peer == nullptr ||
        peer[0] == '\0') {
        return false;
    }

    napi_value service = nullptr;
    if (gGetReferenceValue(env, gMsgServiceReference, &service) != napi_ok ||
        service == nullptr) {
        return false;
    }

    napi_value function = nullptr;
    if (!GetFunctionProperty(env, service, "enterOrExitAio", &function)) {
        return false;
    }

    RecallEvent shape = {};
    shape.chatType = peer[0] == 'u' && peer[1] == '_' ? 1 : 2;
    snprintf(shape.peer, sizeof(shape.peer), "%s", peer);
    napi_value peerObject = nullptr;
    if (!BuildPeerObject(env, &shape, &peerObject)) {
        return false;
    }

    napi_value list = nullptr;
    if (gCreateArray(env, &list) != napi_ok || list == nullptr) {
        return false;
    }

    const int32_t options[] = {2, 1};
    for (uint32_t index = 0; index < 2; ++index) {
        napi_value item = nullptr;
        if (gCreateObject(env, &item) != napi_ok ||
            item == nullptr ||
            !SetProperty(env, item, "peer", peerObject) ||
            !SetInt32Property(env, item, "option", options[index]) ||
            gSetElement(env, list, index, item) != napi_ok) {
            return false;
        }
    }

    napi_value arguments[1] = {list};
    napi_value promise = nullptr;
    const napi_status status =
        gCallFunction(env, service, function, 1, arguments, &promise);
    if (status != napi_ok || promise == nullptr) {
        Log("enterOrExitAio reload call failed status=%d", static_cast<int>(status));
        return false;
    }

    auto* context = static_cast<ReloadPromiseContext*>(
        calloc(1, sizeof(ReloadPromiseContext)));
    if (context != nullptr) {
        snprintf(context->peer, sizeof(context->peer), "%s", peer);
        snprintf(context->method, sizeof(context->method), "%s", "enterOrExitAio");
        if (!AttachPromiseHandlers(
                env,
                promise,
                context,
                OnReloadPromiseResolved,
                OnReloadPromiseRejected)) {
            free(context);
        }
    }
    Log("requested AIO reload peer=%s exit+enter", peer);
    return true;
}

void ReloadMessageList(napi_env env, const char* peer) {
    CaptureRecentContactServiceFromSession(env);
    if (InvokeRecentContactListReload(env, peer)) {
        return;
    }
    Log("recent contact list reload unavailable; trying enterOrExitAio");
    InvokeAioReload(env, peer);
}

void DeliverRecallTip(napi_env env, RecallEvent* event) {
    if (event == nullptr) {
        return;
    }

    if (gMsgServiceReference == nullptr ||
        gCreateObject == nullptr ||
        gCreateInt32 == nullptr ||
        gGetBoolean == nullptr ||
        gGetNull == nullptr ||
        gGetNamedProperty == nullptr ||
        gTypeof == nullptr ||
        gCallFunction == nullptr ||
        gGetReferenceValue == nullptr) {
        Log("skip tip: N-API bridge is incomplete");
        free(event);
        return;
    }

    napi_value msgService = nullptr;
    napi_status referenceStatus =
        gGetReferenceValue(env, gMsgServiceReference, &msgService);
    if (referenceStatus != napi_ok || msgService == nullptr) {
        Log("napi_get_reference_value failed: %d", static_cast<int>(referenceStatus));
        free(event);
        return;
    }

    const bool isC2C = IsC2CPeer(event);
    const int32_t contactChatType = isC2C
        ? 1
        : (event->chatType >= 2 ? event->chatType : 2);
    const int32_t grayTipBusiId = isC2C
        ? kC2CGrayTipBusiId
        : kGroupGrayTipBusiId;

    napi_value peerObject = nullptr;
    if (!BuildPeerObject(env, event, &peerObject)) {
        Log("could not construct the gray-tip peer object");
        free(event);
        return;
    }

    const char* json =
        "{\"align\":\"center\",\"items\":[{\"txt\":\"已拦截此次消息撤回\",\"type\":\"nor\",\"col\":\"1\"}]}";
    napi_value tipObject = nullptr;
    napi_value busiId = nullptr;
    napi_value jsonValue = CreateString(env, json);
    napi_value recentAbstract = CreateString(env, kTipText);
    napi_value isServer = nullptr;
    napi_value extension = nullptr;
    if (gCreateObject(env, &tipObject) != napi_ok ||
        gCreateInt32(env, grayTipBusiId, &busiId) != napi_ok ||
        gGetBoolean(env, false, &isServer) != napi_ok ||
        gGetNull(env, &extension) != napi_ok ||
        !SetProperty(env, tipObject, "busiId", busiId) ||
        !SetProperty(env, tipObject, "jsonStr", jsonValue) ||
        !SetProperty(env, tipObject, "recentAbstract", recentAbstract) ||
        !SetProperty(env, tipObject, "isServer", isServer) ||
        !SetProperty(env, tipObject, "ext", extension)) {
        Log("could not construct the gray-tip payload");
        free(event);
        return;
    }

    napi_value store = nullptr;
    napi_value recentContact = nullptr;
    if (gGetBoolean(env, true, &store) != napi_ok ||
        gGetBoolean(env, true, &recentContact) != napi_ok) {
        Log("could not construct gray-tip delivery flags");
        free(event);
        return;
    }

    bool useExtended =
        event->hasAnchor &&
        event->msgId != 0 &&
        event->msgSeq != 0;
    const uint64_t nowSeconds = static_cast<uint64_t>(time(nullptr));
    const uint32_t grayRandom =
        static_cast<uint32_t>(NowMillis() & 0xffffffffULL) ^
        static_cast<uint32_t>(reinterpret_cast<uintptr_t>(event));
    const uint64_t generatedMsgId =
        (nowSeconds << 32) | static_cast<uint64_t>(grayRandom);
    const uint64_t tipMsgId =
        useExtended && event->msgId != UINT64_MAX
        ? event->msgId + 1
        : generatedMsgId;
    napi_value nativeFunction = nullptr;
    if (useExtended &&
        !GetFunctionProperty(
            env,
            msgService,
            "addLocalJsonGrayTipMsgExt",
            &nativeFunction)) {
        Log("addLocalJsonGrayTipMsgExt is unavailable; using the bottom fallback");
        useExtended = false;
    }

    napi_value msgInfo = nullptr;
    if (useExtended) {
        char msgIdText[32] = {};
        char msgSeqText[32] = {};
        char cliSeqText[32] = {};
        char msgTimeText[32] = {};
        char msgRandomText[32] = {};
        const uint64_t tipMsgRandom =
            event->msgRandom == UINT64_MAX
            ? 1
            : event->msgRandom + 1;
        Uint64Text(tipMsgId, msgIdText, sizeof(msgIdText));
        Uint64Text(event->msgSeq, msgSeqText, sizeof(msgSeqText));
        Uint64Text(event->cliSeq, cliSeqText, sizeof(cliSeqText));
        Uint64Text(event->msgTime, msgTimeText, sizeof(msgTimeText));
        Uint64Text(tipMsgRandom, msgRandomText, sizeof(msgRandomText));

        napi_value msgId = CreateString(env, msgIdText);
        napi_value msgSeq = CreateString(env, msgSeqText);
        napi_value cliSeq = CreateString(env, cliSeqText);
        napi_value msgTime = CreateString(env, msgTimeText);
        napi_value msgRandom = CreateString(env, msgRandomText);
        if (gCreateObject(env, &msgInfo) != napi_ok ||
            !SetProperty(env, msgInfo, "msgId", msgId) ||
            !SetProperty(env, msgInfo, "msgSeq", msgSeq) ||
            !SetProperty(env, msgInfo, "cliSeq", cliSeq) ||
            !SetProperty(env, msgInfo, "msgTime", msgTime) ||
            !SetProperty(env, msgInfo, "msgRandom", msgRandom)) {
            Log("could not construct the gray-tip anchor");
            free(event);
            return;
        }
    } else if (!GetFunctionProperty(
                   env,
                   msgService,
                   "addLocalJsonGrayTipMsg",
                   &nativeFunction)) {
        Log("addLocalJsonGrayTipMsg is unavailable");
        free(event);
        return;
    }

    napi_value promise = nullptr;
    napi_status callStatus = napi_generic_failure;
    size_t argumentCount = 0;
    napi_value arguments[5] = {};
    if (useExtended) {
        arguments[0] = peerObject;
        arguments[1] = msgInfo;
        arguments[2] = tipObject;
        arguments[3] = store;
        arguments[4] = recentContact;
        argumentCount = 5;
    } else {
        arguments[0] = peerObject;
        arguments[1] = tipObject;
        arguments[2] = store;
        arguments[3] = recentContact;
        argumentCount = 4;
    }
    if (useExtended) {
        pthread_mutex_lock(&gLock);
        gForceMsgListRefreshUntilMillis = NowMillis() + 3000;
        pthread_mutex_unlock(&gLock);
    }

    callStatus = gCallFunction(
        env,
        msgService,
        nativeFunction,
        argumentCount,
        arguments,
        &promise);

    const char* functionName = useExtended
        ? "addLocalJsonGrayTipMsgExt"
        : "addLocalJsonGrayTipMsg";
    if (callStatus != napi_ok) {
        Log(
            "%s call failed: %d peer=%s type=%d seq=%llu anchor=%d",
            functionName,
            static_cast<int>(callStatus),
            event->peer,
            contactChatType,
            static_cast<unsigned long long>(event->seq),
            useExtended ? 1 : 0);
        free(event);
        return;
    }

    Log(
        "queued recall tip peer=%s rawType=%d contactType=%d busiId=%d "
        "seq=%llu anchor=%d originalMsgId=%llu tipMsgId=%llu "
        "msgSeq=%llu cliSeq=%llu "
        "msgTime=%llu msgRandom=%llu",
        event->peer,
        event->chatType,
        contactChatType,
        grayTipBusiId,
        static_cast<unsigned long long>(event->seq),
        useExtended ? 1 : 0,
        static_cast<unsigned long long>(event->msgId),
        static_cast<unsigned long long>(tipMsgId),
        static_cast<unsigned long long>(event->msgSeq),
        static_cast<unsigned long long>(event->cliSeq),
        static_cast<unsigned long long>(event->msgTime),
        static_cast<unsigned long long>(event->msgRandom));

    if (useExtended) {
        auto* context = static_cast<AsyncTipContext*>(
            calloc(1, sizeof(AsyncTipContext)));
        if (context != nullptr) {
            context->event = event;
            if (AttachPromiseHandlers(
                    env,
                    promise,
                    context,
                    OnExtendedTipResolved,
                    OnExtendedTipRejected)) {
                return;
            }
            free(context);
        }

        Log("could not observe the extended gray-tip result");
    }

    free(event);
}

bool LookupOriginalMessage(napi_env env, RecallEvent* event) {
    if (event == nullptr ||
        gCreateFunction == nullptr ||
        gCoerceToString == nullptr ||
        gGetValueStringUtf8 == nullptr) {
        return false;
    }

    napi_value msgService = nullptr;
    if (gGetReferenceValue(env, gMsgServiceReference, &msgService) != napi_ok ||
        msgService == nullptr) {
        return false;
    }

    napi_value getSingleMsg = nullptr;
    if (!GetFunctionProperty(env, msgService, "getSingleMsg", &getSingleMsg)) {
        Log("getSingleMsg is unavailable");
        return false;
    }

    napi_value peerObject = nullptr;
    if (!BuildPeerObject(env, event, &peerObject)) {
        Log("could not construct the getSingleMsg peer object");
        return false;
    }

    char seqText[32] = {};
    Uint64Text(event->msgSeq, seqText, sizeof(seqText));
    napi_value arguments[2] = {
        peerObject,
        CreateString(env, seqText),
    };
    napi_value promise = nullptr;
    if (gCallFunction(
            env,
            msgService,
            getSingleMsg,
            2,
            arguments,
            &promise) != napi_ok ||
        promise == nullptr) {
        Log(
            "getSingleMsg call failed peer=%s msgSeq=%llu",
            event->peer,
            static_cast<unsigned long long>(event->msgSeq));
        return false;
    }

    auto* context = static_cast<AsyncTipContext*>(
        calloc(1, sizeof(AsyncTipContext)));
    if (context == nullptr) {
        return false;
    }
    context->event = event;
    if (!AttachPromiseHandlers(
            env,
            promise,
            context,
            OnMessageLookupResolved,
            OnMessageLookupRejected)) {
        free(context);
        Log("could not attach getSingleMsg promise handlers");
        return false;
    }

    Log(
        "getSingleMsg requested peer=%s seq=%llu msgSeq=%llu",
        event->peer,
        static_cast<unsigned long long>(event->seq),
        static_cast<unsigned long long>(event->msgSeq));
    return true;
}

void ThreadsafeCallback(napi_env env, napi_value, void*, void* rawData) {
    RecallEvent* event = static_cast<RecallEvent*>(rawData);
    if (event == nullptr) {
        return;
    }

    if (event->reloadOnly) {
        ReloadMessageList(env, event->peer);
        free(event);
        return;
    }

    if (gMsgServiceReference == nullptr ||
        gCreateObject == nullptr ||
        gCreateInt32 == nullptr ||
        gGetBoolean == nullptr ||
        gGetNull == nullptr ||
        gGetNamedProperty == nullptr ||
        gTypeof == nullptr ||
        gCallFunction == nullptr ||
        gGetReferenceValue == nullptr) {
        Log("skip tip: N-API bridge is incomplete");
        free(event);
        return;
    }

    CaptureRecentContactServiceFromSession(env);
    if (IsC2CPeer(event) &&
        event->msgSeq == 0 &&
        event->seq != 0) {
        event->msgSeq = event->seq;
    }
    if (event->msgId == 0 &&
        event->msgSeq != 0 &&
        LookupOriginalMessage(env, event)) {
        return;
    }

    DeliverRecallTip(env, event);
}

const char* IdentifyListenerEvent(napi_env env, napi_value function) {
    if (env == nullptr ||
        function == nullptr ||
        gGetReferenceValue == nullptr) {
        return nullptr;
    }

    if (gStrictEquals == nullptr) {
        LoadNapiSymbol("napi_strict_equals", &gStrictEquals);
    }
    if (gStrictEquals == nullptr) {
        return nullptr;
    }

    struct EventReference {
        const char* name;
        napi_ref reference;
    };
    const EventReference candidates[] = {
        {"onMsgInfoListAdd", gMsgInfoAddReference},
        {"onMsgInfoListUpdate", gMsgInfoUpdateReference},
    };
    for (const EventReference& candidate : candidates) {
        if (candidate.reference == nullptr) {
            continue;
        }

        napi_value target = nullptr;
        if (gGetReferenceValue(env, candidate.reference, &target) != napi_ok ||
            target == nullptr) {
            continue;
        }

        bool equal = false;
        if (gStrictEquals(env, function, target, &equal) == napi_ok && equal) {
            return candidate.name;
        }
    }
    return nullptr;
}

bool ValueMatchesReference(
    napi_env env,
    napi_value value,
    napi_ref reference) {
    if (env == nullptr ||
        value == nullptr ||
        reference == nullptr ||
        gGetReferenceValue == nullptr ||
        gStrictEquals == nullptr) {
        return false;
    }

    napi_value target = nullptr;
    bool equal = false;
    return gGetReferenceValue(env, reference, &target) == napi_ok &&
        target != nullptr &&
        gStrictEquals(env, value, target, &equal) == napi_ok &&
        equal;
}

napi_status CallFunctionHook(
    napi_env env,
    napi_value recv,
    napi_value function,
    size_t argumentCount,
    const napi_value* arguments,
    napi_value* result) {
    napi_call_function_fn realCall = gCallFunction;
    if (realCall == nullptr) {
        realCall = reinterpret_cast<napi_call_function_fn>(
            ResolveNapiSymbol("napi_call_function"));
        gCallFunction = realCall;
    }
    if (realCall == nullptr) {
        return napi_generic_failure;
    }

    if (gStrictEquals == nullptr) {
        LoadNapiSymbol("napi_strict_equals", &gStrictEquals);
    }

    if (!gLoggingNapiEvent) {
        const char* probeName = nullptr;
        if (ValueMatchesReference(
                env,
                function,
                gEnterOrExitAioReference)) {
            probeName = "enterOrExitAio";
        } else if (ValueMatchesReference(
                       env,
                       function,
                       gEnterOrExitMsgListReference) ||
                   ValueMatchesReference(
                       env,
                       recv,
                       gRecentContactServiceReference)) {
            probeName = "recentContactServiceCall";
        } else if (ValueMatchesReference(
                       env,
                       recv,
                       gMsgServiceReference)) {
            probeName = "msgServiceCall";
        }

        if (probeName != nullptr) {
            gLoggingNapiEvent = true;
            LogNapiEventArguments(
                env,
                probeName,
                argumentCount,
                arguments);
            gLoggingNapiEvent = false;
        }
    }

    if (!gLoggingNapiEvent) {
        const char* eventName = IdentifyListenerEvent(env, function);
        if (eventName != nullptr) {
            gLoggingNapiEvent = true;
            LogNapiEventArguments(env, eventName, argumentCount, arguments);
            gLoggingNapiEvent = false;
        }
    }

    return realCall(env, recv, function, argumentCount, arguments, result);
}

napi_status CreateReferenceHook(
    napi_env env,
    napi_value value,
    uint32_t referenceCount,
    napi_ref* result) {
    if (gCreateReference == nullptr) {
        LoadNapiSymbol("napi_create_reference", &gCreateReference);
    }
    if (gCreateReference == nullptr) {
        return napi_generic_failure;
    }

    const napi_status status =
        gCreateReference(env, value, referenceCount, result);
    if (status != napi_ok ||
        value == nullptr ||
        gProbingListener ||
        gTypeof == nullptr) {
        return status;
    }

    napi_valuetype type = napi_undefined;
    if (gTypeof(env, value, &type) != napi_ok || type != napi_object) {
        return status;
    }

    gProbingListener = true;
    if (gMsgListenerReference == nullptr &&
        IsFunctionProperty(env, value, "onMsgInfoListUpdate")) {
        Log("napi_create_reference observed the kernel msg listener");
        CaptureMsgListener(env, value);
    }
    if (gRecentContactServiceReference == nullptr &&
        IsFunctionProperty(env, value, "enterOrExitMsgList")) {
        Log("napi_create_reference observed the recent contact service");
        CaptureRecentContactService(env, value);
    }
    gProbingListener = false;
    return status;
}

napi_value AddListenerHook(napi_env env, napi_callback_info info) {
    Log("addKernelMsgListener invoked");
    if (gGetCbInfo != nullptr) {
        napi_value arguments[1] = {};
        size_t argumentCount = 1;
        napi_value thisArgument = nullptr;
        if (gGetCbInfo(
                env,
                info,
                &argumentCount,
                arguments,
                &thisArgument,
                nullptr) == napi_ok) {
            if (thisArgument != nullptr) {
                CaptureMsgService(env, thisArgument);
                CaptureRecentContactServiceFromSession(env);
            }
            if (argumentCount > 0 && arguments[0] != nullptr) {
                CaptureMsgListener(env, arguments[0]);
            }
        }
    }

    return gOriginalAddListener != nullptr
        ? gOriginalAddListener(env, info)
        : nullptr;
}

napi_value AddRecentContactListenerHook(
    napi_env env,
    napi_callback_info info) {
    Log("addKernelRecentContactListener invoked");
    if (gGetCbInfo != nullptr) {
        napi_value arguments[1] = {};
        size_t argumentCount = 1;
        napi_value thisArgument = nullptr;
        if (gGetCbInfo(
                env,
                info,
                &argumentCount,
                arguments,
                &thisArgument,
                nullptr) == napi_ok &&
            thisArgument != nullptr) {
            CaptureRecentContactService(env, thisArgument);
        }
    }

    return gOriginalAddRecentContactListener != nullptr
        ? gOriginalAddRecentContactListener(env, info)
        : nullptr;
}

napi_value GetMsgServiceHook(napi_env env, napi_callback_info info) {
    if (gGetCbInfo != nullptr) {
        napi_value thisArgument = nullptr;
        if (gGetCbInfo(
                env,
                info,
                nullptr,
                nullptr,
                &thisArgument,
                nullptr) == napi_ok &&
            thisArgument != nullptr) {
            CaptureSession(env, thisArgument);
        }
    }

    return gOriginalGetMsgService != nullptr
        ? gOriginalGetMsgService(env, info)
        : nullptr;
}

napi_status DefineClassHook(
    napi_env env,
    const char* utf8name,
    size_t length,
    napi_callback constructor,
    void* data,
    size_t propertyCount,
    const napi_property_descriptor* properties,
    napi_value* result) {
    if (gRealDefineClass == nullptr) {
        LoadNapiSymbol("napi_define_class", &gRealDefineClass);
    }

    if (gRealDefineClass == nullptr) {
        return napi_generic_failure;
    }

    if (properties == nullptr || propertyCount == 0) {
        return gRealDefineClass(
            env,
            utf8name,
            length,
            constructor,
            data,
            propertyCount,
            properties,
            result);
    }

    auto* copied = static_cast<napi_property_descriptor*>(
        calloc(propertyCount, sizeof(napi_property_descriptor)));
    if (copied == nullptr) {
        return napi_generic_failure;
    }
    memcpy(copied, properties, propertyCount * sizeof(napi_property_descriptor));

    bool changed = false;
    for (size_t index = 0; index < propertyCount; ++index) {
        napi_property_descriptor& property = copied[index];
        if (property.method == nullptr) {
            continue;
        }

        if (EqualsName(property.utf8name, kNapiAutoLength, "getMsgService")) {
            pthread_mutex_lock(&gLock);
            gOriginalGetMsgService = property.method;
            pthread_mutex_unlock(&gLock);
            property.method = GetMsgServiceHook;
            changed = true;
            Log(
                "captured getMsgService class=%s data=%p",
                utf8name != nullptr ? utf8name : "",
                property.data);
        } else if (EqualsName(
                       property.utf8name,
                       kNapiAutoLength,
                       "addKernelMsgListener")) {
            pthread_mutex_lock(&gLock);
            gOriginalAddListener = property.method;
            pthread_mutex_unlock(&gLock);
            property.method = AddListenerHook;
            changed = true;
            Log(
                "captured addKernelMsgListener class=%s data=%p",
                utf8name != nullptr ? utf8name : "",
                property.data);
        } else if (EqualsName(
                       property.utf8name,
                       kNapiAutoLength,
                       "addKernelRecentContactListener")) {
            pthread_mutex_lock(&gLock);
            gOriginalAddRecentContactListener = property.method;
            pthread_mutex_unlock(&gLock);
            property.method = AddRecentContactListenerHook;
            changed = true;
            Log(
                "captured addKernelRecentContactListener class=%s data=%p",
                utf8name != nullptr ? utf8name : "",
                property.data);
        }
    }

    napi_status status = gRealDefineClass(
        env,
        utf8name,
        length,
        constructor,
        data,
        propertyCount,
        copied,
        result);
    free(copied);

    if (changed) {
        Log("patched addKernelMsgListener definition status=%d", static_cast<int>(status));
    }
    return status;
}

napi_status GetCbInfoHook(
    napi_env env,
    napi_callback_info info,
    size_t* argc,
    napi_value* argv,
    napi_value* thisArgument,
    void** data) {
    if (gGetCbInfo == nullptr) {
        LoadNapiSymbol("napi_get_cb_info", &gGetCbInfo);
    }
    if (gGetCbInfo == nullptr) {
        return napi_generic_failure;
    }

    const napi_status status = gGetCbInfo(env, info, argc, argv, thisArgument, data);
    if (status != napi_ok) {
        return status;
    }

    if (!gLoggedFirstCbInfo) {
        gLoggedFirstCbInfo = true;
        Log("napi_get_cb_info hook is active");
    }

    if (!gProbingCallback &&
        !gLoggingNapiEvent &&
        gMsgListenerReference != nullptr &&
        (thisArgument != nullptr || argv != nullptr)) {
        const size_t receivedCount = argc != nullptr ? *argc : 0;
        bool interesting =
            thisArgument != nullptr &&
            IsCapturedMessageListener(env, *thisArgument);
        for (size_t index = 0;
             !interesting && argv != nullptr && index < receivedCount;
             ++index) {
            interesting = LooksLikeMessageEventValue(env, argv[index]);
        }

        if (interesting) {
            gLoggingNapiEvent = true;
            LogCallbackArguments(
                env,
                "kernelMsgCallback",
                thisArgument != nullptr ? *thisArgument : nullptr,
                receivedCount,
                argv);
            gLoggingNapiEvent = false;
        }
    }

    if (!gProbingCallback &&
        thisArgument != nullptr &&
        *thisArgument != nullptr) {
        pthread_mutex_lock(&gLock);
        const bool alreadyCaptured = gMsgServiceReference != nullptr &&
            gThreadsafeFunction != nullptr;
        pthread_mutex_unlock(&gLock);
        if (!alreadyCaptured) {
            gProbingCallback = true;
            CaptureMsgService(env, *thisArgument);
            gProbingCallback = false;
        }
    }

    if (!gProbingListener &&
        gMsgListenerReference == nullptr &&
        argc != nullptr &&
        *argc > 0 &&
        argv != nullptr &&
        argv[0] != nullptr &&
        gTypeof != nullptr) {
        napi_valuetype argumentType = napi_undefined;
        if (gTypeof(env, argv[0], &argumentType) == napi_ok &&
            argumentType == napi_object &&
            IsFunctionProperty(env, argv[0], "onMsgInfoListUpdate")) {
            gProbingListener = true;
            Log("napi_get_cb_info observed the kernel msg listener");
            CaptureMsgListener(env, argv[0]);
            gProbingListener = false;
        }
    }

    return status;
}

bool CopyString(const void* stringObject, char* output, size_t outputLength) {
    if (stringObject == nullptr || output == nullptr || outputLength == 0) {
        return false;
    }

    const auto* bytes = static_cast<const uint8_t*>(stringObject);
    const uint8_t first = bytes[0];
    const char* data = nullptr;
    size_t length = 0;
    if ((first & 1U) != 0) {
        data = *reinterpret_cast<const char* const*>(bytes + 16);
        length = *reinterpret_cast<const size_t*>(bytes + 8);
    } else {
        data = reinterpret_cast<const char*>(bytes + 1);
        length = first >> 1U;
    }

    if (data == nullptr || length == 0 || length >= outputLength) {
        return false;
    }

    memcpy(output, data, length);
    output[length] = '\0';
    return true;
}

void QueueRecallTip(
    int32_t chatType,
    uint64_t seq,
    const char* peer,
    const RecallAnchor* anchor = nullptr);

struct DelayedRecallTip {
    int32_t chatType;
    uint64_t seq;
    char peer[kMaxPeerLength];
    bool hasAnchor;
    RecallAnchor anchor;
};

void* DispatchDelayedRecallTip(void* rawContext) {
    auto* context = static_cast<DelayedRecallTip*>(rawContext);
    if (context == nullptr) {
        return nullptr;
    }

    usleep(300000);
    QueueRecallTip(
        context->chatType,
        context->seq,
        context->peer,
        context->hasAnchor ? &context->anchor : nullptr);
    free(context);
    return nullptr;
}

void QueueRecallTipDelayed(
    int32_t chatType,
    uint64_t seq,
    const char* peer,
    const RecallAnchor* anchor) {
    auto* context = static_cast<DelayedRecallTip*>(
        calloc(1, sizeof(DelayedRecallTip)));
    if (context == nullptr) {
        QueueRecallTip(chatType, seq, peer, anchor);
        return;
    }

    context->chatType = chatType;
    context->seq = seq;
    snprintf(
        context->peer,
        sizeof(context->peer),
        "%s",
        peer != nullptr ? peer : "");
    if (anchor != nullptr) {
        context->hasAnchor = true;
        context->anchor = *anchor;
    }

    pthread_t thread = {};
    if (pthread_create(
            &thread,
            nullptr,
            DispatchDelayedRecallTip,
            context) == 0) {
        pthread_detach(thread);
        return;
    }

    QueueRecallTip(chatType, seq, peer, anchor);
    free(context);
}

void QueuePendingGroupTip(
    const RecallAnchor& anchor,
    const char* peer,
    const char* from,
    const char* operatorUid,
    uint32_t operatorType) {
    if (anchor.msgSeq == 0 || peer == nullptr || peer[0] == '\0') {
        return;
    }

    const uint64_t now = NowMillis();
    PendingGroupTip queued = {};
    queued.anchor = anchor;
    queued.atMillis = now;
    queued.operatorType = operatorType;
    snprintf(queued.peer, sizeof(queued.peer), "%s", peer);
    snprintf(
        queued.from,
        sizeof(queued.from),
        "%s",
        from != nullptr ? from : "");
    snprintf(
        queued.operatorUid,
        sizeof(queued.operatorUid),
        "%s",
        operatorUid != nullptr ? operatorUid : "");

    pthread_mutex_lock(&gLock);
    for (PendingGroupTip& item : gPendingGroupTips) {
        if (!item.consumed &&
            item.anchor.msgSeq == anchor.msgSeq &&
            item.atMillis != 0 &&
            now - item.atMillis < kDuplicateWindowMillis &&
            strcmp(item.peer, peer) == 0) {
            pthread_mutex_unlock(&gLock);
            return;
        }
    }

    PendingGroupTip& target =
        gPendingGroupTips[gPendingGroupTipIndex++ % 16];
    target = queued;
    pthread_mutex_unlock(&gLock);

    Log(
        "queued pending group tip seq=%llu random=%llu time=%llu "
        "peer=%s from=%s operator=%s operatorType=%u",
        static_cast<unsigned long long>(queued.anchor.msgSeq),
        static_cast<unsigned long long>(queued.anchor.msgRandom),
        static_cast<unsigned long long>(queued.anchor.msgTime),
        queued.peer,
        queued.from,
        queued.operatorUid,
        static_cast<unsigned>(queued.operatorType));
}

bool TakePendingGroupTip(
    uint64_t seq,
    const char* handlerPeer,
    PendingGroupTip* output) {
    if (output == nullptr) {
        return false;
    }

    bool found = false;
    const uint64_t now = NowMillis();
    pthread_mutex_lock(&gLock);
    for (PendingGroupTip& item : gPendingGroupTips) {
        if (item.consumed ||
            item.anchor.msgSeq == 0 ||
            item.anchor.msgSeq != seq ||
            item.atMillis == 0 ||
            now - item.atMillis >= 10000) {
            continue;
        }

        if (handlerPeer == nullptr ||
            handlerPeer[0] == '\0' ||
            item.from[0] == '\0' ||
            strcmp(item.from, handlerPeer) == 0) {
            *output = item;
            item.consumed = true;
            found = true;
            break;
        }
    }
    pthread_mutex_unlock(&gLock);
    return found;
}

void GroupElementHook(
    void* destination,
    const void* source) {
    if (source != nullptr) {
        const auto* senderUid = static_cast<const uint8_t*>(source);
        const auto* bytes = senderUid - 0x48;
        RecallAnchor anchor = {};
        memcpy(&anchor.msgSeq, bytes + 0x20, sizeof(anchor.msgSeq));
        memcpy(&anchor.cliSeq, bytes + 0x28, sizeof(anchor.cliSeq));
        memcpy(&anchor.msgRandom, bytes + 0x30, sizeof(anchor.msgRandom));
        memcpy(&anchor.msgId, bytes + 0x38, sizeof(anchor.msgId));
        memcpy(&anchor.msgTime, bytes + 0x40, sizeof(anchor.msgTime));

        char field6[kMaxPeerLength] = {};
        char field60[kMaxPeerLength] = {};
        char field80[kMaxPeerLength] = {};
        char fieldA8[kMaxPeerLength] = {};
        CopyString(bytes + 0x48, field6, sizeof(field6));
        CopyString(bytes + 0x60, field60, sizeof(field60));
        CopyString(bytes + 0x80, field80, sizeof(field80));
        CopyString(bytes + 0xa8, fieldA8, sizeof(fieldA8));

        Log(
            "group element destination=%p sender=%p info=%p msgSeq=%llu "
            "cliSeq=%llu msgRandom=%llu msgId=%llu msgTime=%llu "
            "f6=%s f60=%s f80=%s fa8=%s flags=%u/%u/%u",
            destination,
            source,
            static_cast<const void*>(bytes),
            static_cast<unsigned long long>(anchor.msgSeq),
            static_cast<unsigned long long>(anchor.cliSeq),
            static_cast<unsigned long long>(anchor.msgRandom),
            static_cast<unsigned long long>(anchor.msgId),
            static_cast<unsigned long long>(anchor.msgTime),
            field6,
            field60,
            field80,
            fieldA8,
            static_cast<unsigned>(bytes[0xc0]),
            static_cast<unsigned>(bytes[0xc1]),
            static_cast<unsigned>(bytes[0xc2]));

        if (anchor.msgSeq != 0 && field60[0] != '\0') {
            QueuePendingGroupTip(
                anchor,
                field60,
                field6[0] != '\0' ? field6 : field80,
                field80,
                0);
        }
    }

    if (gGroupElementOriginal != nullptr) {
        gGroupElementOriginal(destination, source);
    }
}

void GroupLogHook(
    uintptr_t source,
    uintptr_t argumentCount,
    uintptr_t message,
    uintptr_t line,
    uintptr_t file,
    uintptr_t format,
    uintptr_t from,
    uintptr_t to,
    uintptr_t peer,
    uintptr_t sequence,
    uintptr_t random,
    uintptr_t timestamp,
    uintptr_t operatorUid,
    uintptr_t operatorType,
    uintptr_t isOffline,
    uintptr_t tracelessFlag,
    uintptr_t androidSilence) {
    char fromText[kMaxPeerLength] = {};
    char toText[kMaxPeerLength] = {};
    char peerText[kMaxPeerLength] = {};
    char operatorText[kMaxPeerLength] = {};

    CopyString(reinterpret_cast<const void*>(from), fromText, sizeof(fromText));
    CopyString(reinterpret_cast<const void*>(to), toText, sizeof(toText));
    CopyString(reinterpret_cast<const void*>(peer), peerText, sizeof(peerText));
    CopyString(
        reinterpret_cast<const void*>(operatorUid),
        operatorText,
        sizeof(operatorText));

    Log(
        "group recall probe from=%s to=%s peer=%s seq=%llu random=%llu "
        "time=%llu operator=%s operatorType=%u offline=%u traceless=%u "
        "androidSilence=%u",
        fromText,
        toText,
        peerText,
        static_cast<unsigned long long>(sequence & 0xffffffffULL),
        static_cast<unsigned long long>(random & 0xffffffffULL),
        static_cast<unsigned long long>(timestamp & 0xffffffffULL),
        operatorText,
        static_cast<unsigned>(operatorType & 0xffffffffULL),
        static_cast<unsigned>(isOffline & 0xffffffffULL),
        static_cast<unsigned>(tracelessFlag & 0xffffffffULL),
        static_cast<unsigned>(androidSilence & 0xffffffffULL));

    const uint64_t now = NowMillis();
    if (peerText[0] != '\0' && sequence != 0) {
        pthread_mutex_lock(&gLock);
        RecentGroupRecall& recent =
            gRecentGroupRecalls[gRecentGroupRecallIndex++ % 32];
        recent.seq = sequence & 0xffffffffULL;
        recent.atMillis = now;
        snprintf(recent.fromUid, sizeof(recent.fromUid), "%s", fromText);
        snprintf(recent.operatorUid, sizeof(recent.operatorUid), "%s", operatorText);
        pthread_mutex_unlock(&gLock);
    }

    if (gGroupLogOriginal != nullptr) {
        gGroupLogOriginal(
            source,
            argumentCount,
            message,
            line,
            file,
            format,
            from,
            to,
            peer,
            sequence,
            random,
            timestamp,
            operatorUid,
            operatorType,
            isOffline,
            tracelessFlag,
            androidSilence);
    }
}

extern "C" uint32_t MsgListChangedHook(
    void* self,
    void* change,
    uint32_t notificationType) {
    if (self == nullptr) {
        return 0;
    }

    auto* selfBytes = static_cast<uint8_t*>(self);
    const uint32_t previousSequence =
        *reinterpret_cast<uint32_t*>(selfBytes + 0xa0);
    uint32_t location = 0;
    uint32_t sequenceA = 0;
    uint32_t sequenceB = 0;
    uint64_t sequence = 0;
    uint64_t sortCount = 0;
    uint64_t dataCount = 0;
    uint8_t changeFlag = 0;
    char sortKeys[512] = {};
    char dataKeys[512] = {};
    if (change != nullptr) {
        auto* changeBytes = static_cast<uint8_t*>(change);
        memcpy(&location, changeBytes + 0x38, sizeof(location));
        memcpy(&sequenceA, changeBytes + 0x40, sizeof(sequenceA));
        memcpy(&sequenceB, changeBytes + 0x44, sizeof(sequenceB));
        memcpy(&sequence, changeBytes + 0x50, sizeof(sequence));
        changeFlag = changeBytes[0xb0];

        uintptr_t sortBegin = 0;
        uintptr_t sortEnd = 0;
        uintptr_t dataBegin = 0;
        uintptr_t dataEnd = 0;
        memcpy(&sortBegin, changeBytes + 0x08, sizeof(sortBegin));
        memcpy(&sortEnd, changeBytes + 0x10, sizeof(sortEnd));
        memcpy(&dataBegin, changeBytes + 0x20, sizeof(dataBegin));
        memcpy(&dataEnd, changeBytes + 0x28, sizeof(dataEnd));
        if (sortEnd >= sortBegin) {
            sortCount = (sortEnd - sortBegin) / sizeof(uint64_t);
        }
        if (dataEnd >= dataBegin) {
            dataCount = (dataEnd - dataBegin) / 0x5d8;
        }

        size_t sortUsed = 0;
        for (uint64_t index = 0;
             index < sortCount && index < 8 && sortBegin != 0;
             ++index) {
            uint64_t key = 0;
            memcpy(
                &key,
                reinterpret_cast<const void*>(sortBegin + index * sizeof(key)),
                sizeof(key));
            const int written = snprintf(
                sortKeys + sortUsed,
                sizeof(sortKeys) - sortUsed,
                "%s%llu",
                index == 0 ? "" : ",",
                static_cast<unsigned long long>(key));
            if (written <= 0 ||
                static_cast<size_t>(written) >= sizeof(sortKeys) - sortUsed) {
                break;
            }
            sortUsed += static_cast<size_t>(written);
        }

        size_t dataUsed = 0;
        for (uint64_t index = 0;
             index < dataCount && index < 8 && dataBegin != 0;
             ++index) {
            uint64_t key = 0;
            memcpy(
                &key,
                reinterpret_cast<const void*>(
                    dataBegin + index * 0x5d8 + 0x18),
                sizeof(key));
            const int written = snprintf(
                dataKeys + dataUsed,
                sizeof(dataKeys) - dataUsed,
                "%s%llu",
                index == 0 ? "" : ",",
                static_cast<unsigned long long>(key));
            if (written <= 0 ||
                static_cast<size_t>(written) >= sizeof(dataKeys) - dataUsed) {
                break;
            }
            dataUsed += static_cast<size_t>(written);
        }
    }

    Log(
        "MsgListChanged probe self=%p change=%p type=%u previousSeq=%u "
        "location=%u seqA=%u seqB=%u seq=%llu sortCount=%llu "
        "dataCount=%llu first=%u flag=%u sortKeys=[%s] dataKeys=[%s]",
        self,
        change,
        static_cast<unsigned>(notificationType),
        static_cast<unsigned>(previousSequence),
        static_cast<unsigned>(location),
        static_cast<unsigned>(sequenceA),
        static_cast<unsigned>(sequenceB),
        static_cast<unsigned long long>(sequence),
        static_cast<unsigned long long>(sortCount),
        static_cast<unsigned long long>(dataCount),
        static_cast<unsigned>(selfBytes[0xa8]),
        static_cast<unsigned>(changeFlag),
        sortKeys,
        dataKeys);

    return previousSequence;
}

bool IsDuplicate(int32_t chatType, uint64_t seq, const char* peer) {
    const uint64_t now = NowMillis();
    pthread_mutex_lock(&gLock);
    bool duplicate = false;
    for (const RecentEvent& item : gRecentEvents) {
        if (item.atMillis != 0 &&
            now - item.atMillis < kDuplicateWindowMillis &&
            item.chatType == chatType &&
            item.seq == seq &&
            strcmp(item.peer, peer) == 0) {
            duplicate = true;
            break;
        }
    }

    if (!duplicate) {
        RecentEvent& target = gRecentEvents[gRecentEventIndex++ % 64];
        target.chatType = chatType;
        target.seq = seq;
        target.atMillis = now;
        snprintf(target.peer, sizeof(target.peer), "%s", peer);
    }

    pthread_mutex_unlock(&gLock);
    return duplicate;
}

bool IsGroupRecallEcho(const char* peer) {
    const uint64_t now = NowMillis();
    pthread_mutex_lock(&gLock);
    bool echo = false;
    for (const RecentGroupRecall& item : gRecentGroupRecalls) {
        if (item.atMillis != 0 &&
            now - item.atMillis < kDuplicateWindowMillis &&
            ((item.fromUid[0] != '\0' && strcmp(item.fromUid, peer) == 0) ||
             (item.operatorUid[0] != '\0' &&
              strcmp(item.operatorUid, peer) == 0))) {
            echo = true;
            break;
        }
    }
    pthread_mutex_unlock(&gLock);
    return echo;
}

uint64_t ReadRecordSeq(void* record) {
    if (record == nullptr) {
        return 0;
    }

    void** vtable = *reinterpret_cast<void***>(record);
    if (vtable == nullptr || vtable[3] == nullptr) {
        return 0;
    }

    using GetSeq = uint64_t (*)(void*);
    return reinterpret_cast<GetSeq>(vtable[3])(record);
}

void QueueRecallTip(
    int32_t chatType,
    uint64_t seq,
    const char* peer,
    const RecallAnchor* anchor) {
    if (IsDuplicate(chatType, seq, peer)) {
        return;
    }

    pthread_mutex_lock(&gLock);
    napi_threadsafe_function function = gThreadsafeFunction;
    pthread_mutex_unlock(&gLock);
    if (function == nullptr || gCallThreadsafeFunction == nullptr) {
        Log("skip tip: threadsafe function is not ready peer=%s seq=%llu", peer, seq);
        return;
    }

    auto* event = static_cast<RecallEvent*>(calloc(1, sizeof(RecallEvent)));
    if (event == nullptr) {
        return;
    }

    event->chatType = chatType;
    event->seq = seq;
    snprintf(event->peer, sizeof(event->peer), "%s", peer);
    if (anchor != nullptr && anchor->msgSeq != 0) {
        event->hasAnchor = true;
        event->msgId = anchor->msgId;
        event->msgSeq = anchor->msgSeq;
        event->cliSeq = anchor->cliSeq;
        event->msgTime = anchor->msgTime;
        event->msgRandom = anchor->msgRandom;
    }
    napi_status status = gCallThreadsafeFunction(
        function,
        event,
        napi_tsfn_nonblocking);
    if (status != napi_ok) {
        Log("napi_call_threadsafe_function failed: %d", static_cast<int>(status));
        free(event);
    }
}

void QQARRecallHandler(
    void* manager,
    void* recordSharedPointer,
    void* peerString,
    uint32_t chatType,
    void*,
    uint32_t) {
    if (recordSharedPointer == nullptr) {
        Log("skip tip: record shared pointer is null");
        return;
    }

    void* record = *static_cast<void**>(recordSharedPointer);
    if (record == nullptr) {
        Log("skip tip: record is null");
        return;
    }

    char peer[kMaxPeerLength] = {};
    if (!CopyString(peerString, peer, sizeof(peer))) {
        Log("skip tip: peer string is invalid");
        return;
    }

    const uint64_t seq = ReadRecordSeq(record);
    if (seq == 0) {
        Log("skip tip: sequence is zero peer=%s type=%u", peer, chatType);
        return;
    }

    const bool looksC2C = peer[0] == 'u' && peer[1] == '_';
    const uintptr_t returnAddress =
        reinterpret_cast<uintptr_t>(__builtin_return_address(0));
    const uintptr_t returnRva =
        gWrapperBase != 0 && returnAddress >= gWrapperBase
        ? returnAddress - gWrapperBase
        : 0;
    Log(
        "recall handler peer=%s chatType=%u seq=%llu c2c=%d manager=%p rva=0x%llx",
        peer,
        static_cast<unsigned>(chatType),
        static_cast<unsigned long long>(seq),
        looksC2C ? 1 : 0,
        manager,
        static_cast<unsigned long long>(returnRva));

    PendingGroupTip pending = {};
    if (TakePendingGroupTip(seq, peer, &pending)) {
        Log(
            "matched pending group tip seq=%llu peer=%s from=%s "
            "random=%llu time=%llu",
            static_cast<unsigned long long>(seq),
            pending.peer,
            pending.from,
            static_cast<unsigned long long>(pending.anchor.msgRandom),
            static_cast<unsigned long long>(pending.anchor.msgTime));
        QueueRecallTipDelayed(2, seq, pending.peer, &pending.anchor);
        return;
    }

    if (IsGroupRecallEcho(peer)) {
        Log("skip c2c tip for group recall peer=%s seq=%llu", peer, seq);
        return;
    }

    if (chatType >= 2 || !looksC2C) {
        Log(
            "skip group tip without a captured anchor peer=%s type=%u seq=%llu",
            peer,
            static_cast<unsigned>(chatType),
            static_cast<unsigned long long>(seq));
        return;
    }

    QueueRecallTip(static_cast<int32_t>(chatType), seq, peer);
}

struct _dyld_image {
    const mach_header* header;
    const char* name;
};

bool FindWrapperImage(_dyld_image* image) {
    const uint32_t count = _dyld_image_count();
    const char* fallbackName = nullptr;
    const mach_header* fallbackHeader = nullptr;
    for (uint32_t index = 0; index < count; ++index) {
        const char* name = _dyld_get_image_name(index);
        if (name == nullptr || strstr(name, "wrapper.node") == nullptr) {
            continue;
        }

        const mach_header* header = _dyld_get_image_header(index);
        if (strstr(name, "/versions/") != nullptr) {
            image->header = header;
            image->name = name;
            return true;
        }

        if (fallbackHeader == nullptr) {
            fallbackHeader = header;
            fallbackName = name;
        }
    }

    if (fallbackHeader != nullptr) {
        image->header = fallbackHeader;
        image->name = fallbackName;
        return true;
    }
    return false;
}

void* AllocateNearbyExecutable(uintptr_t target, size_t size) {
    static const intptr_t kOffsets[] = {
        0x10000000,
        -0x10000000,
        0x20000000,
        -0x20000000,
        0x30000000,
        -0x30000000,
        0x40000000,
        -0x40000000,
        0x50000000,
        -0x50000000,
        0x60000000,
        -0x60000000,
    };

    for (const intptr_t offset : kOffsets) {
        const uintptr_t hint = target + static_cast<uintptr_t>(offset);
        void* mapping = mmap(
            reinterpret_cast<void*>(hint),
            size,
            PROT_READ | PROT_WRITE | PROT_EXEC,
            MAP_PRIVATE | MAP_ANON | MAP_JIT,
            -1,
            0);
        if (mapping != MAP_FAILED) {
            return mapping;
        }
    }

    void* mapping = mmap(
        nullptr,
        size,
        PROT_READ | PROT_WRITE,
        MAP_PRIVATE | MAP_ANON,
        -1,
        0);
    if (mapping == MAP_FAILED) {
        return nullptr;
    }

    if (mprotect(mapping, size, PROT_READ | PROT_EXEC) != 0) {
        munmap(mapping, size);
        return nullptr;
    }
    return mapping;
}

void* BuildTrampoline(uintptr_t wrapperBase) {
    static constexpr size_t kMsgListChangedTrampolineOffset = 48;
    const size_t pageSize = static_cast<size_t>(getpagesize());
    void* mapping = AllocateNearbyExecutable(wrapperBase + 0xdba078, pageSize);
    if (mapping == nullptr) {
        Log("could not allocate executable trampoline: %s", strerror(errno));
        return nullptr;
    }

    auto* code = static_cast<uint8_t*>(mapping);
    code[0] = 0x48;
    code[1] = 0xB8;
    const uintptr_t handler = reinterpret_cast<uintptr_t>(&QQARRecallHandler);
    memcpy(code + 2, &handler, sizeof(handler));
    code[10] = 0xFF;
    code[11] = 0xE0;

    code[16] = 0x48;
    code[17] = 0xB8;
    const uintptr_t getCbInfoHandler = reinterpret_cast<uintptr_t>(&GetCbInfoHook);
    memcpy(code + 18, &getCbInfoHandler, sizeof(getCbInfoHandler));
    code[26] = 0xFF;
    code[27] = 0xE0;

    code[32] = 0x48;
    code[33] = 0xB8;
    const uintptr_t callFunctionHandler =
        reinterpret_cast<uintptr_t>(&CallFunctionHook);
    memcpy(code + 34, &callFunctionHandler, sizeof(callFunctionHandler));
    code[42] = 0xFF;
    code[43] = 0xE0;

    uint8_t* msgListChanged = code + kMsgListChangedTrampolineOffset;
    msgListChanged[0] = 0x48;
    msgListChanged[1] = 0xB8;
    const uintptr_t msgListChangedHook =
        reinterpret_cast<uintptr_t>(&MsgListChangedHook);
    memcpy(msgListChanged + 2, &msgListChangedHook, sizeof(msgListChangedHook));
    msgListChanged[10] = 0xFF;
    msgListChanged[11] = 0xD0;
    msgListChanged[12] = 0x4C;
    msgListChanged[13] = 0x89;
    msgListChanged[14] = 0xF7;
    msgListChanged[15] = 0x48;
    msgListChanged[16] = 0x89;
    msgListChanged[17] = 0xDE;
    msgListChanged[18] = 0x44;
    msgListChanged[19] = 0x89;
    msgListChanged[20] = 0xFA;
    msgListChanged[21] = 0x45;
    msgListChanged[22] = 0x89;
    msgListChanged[23] = 0xBE;
    msgListChanged[24] = 0xA0;
    msgListChanged[25] = 0x00;
    msgListChanged[26] = 0x00;
    msgListChanged[27] = 0x00;
    msgListChanged[28] = 0xE9;
    const uintptr_t resume =
        wrapperBase + 0x3ea42c;
    const uintptr_t jumpSite =
        reinterpret_cast<uintptr_t>(msgListChanged + 28);
    const intptr_t resumeRelative = static_cast<intptr_t>(resume) -
        static_cast<intptr_t>(jumpSite + 5);
    if (resumeRelative < INT32_MIN || resumeRelative > INT32_MAX) {
        Log("msg list resume target is out of range");
        munmap(mapping, pageSize);
        return nullptr;
    }
    const int32_t resumeDisplacement =
        static_cast<int32_t>(resumeRelative);
    memcpy(
        msgListChanged + 29,
        &resumeDisplacement,
        sizeof(resumeDisplacement));
    return mapping;
}

bool WriteBranch(uint8_t* site, uintptr_t target, uint8_t opcode, size_t instructionSize) {
    const intptr_t relative = static_cast<intptr_t>(target) -
        (reinterpret_cast<intptr_t>(site) + 5);
    if (relative < INT32_MIN || relative > INT32_MAX) {
        Log(
            "call target out of range site=%p target=%p",
            site,
            reinterpret_cast<void*>(target));
        return false;
    }

    const long pageSize = sysconf(_SC_PAGESIZE);
    const uintptr_t pageStart = reinterpret_cast<uintptr_t>(site) &
        ~(static_cast<uintptr_t>(pageSize) - 1);
    if (mprotect(
            reinterpret_cast<void*>(pageStart),
            static_cast<size_t>(pageSize),
            PROT_READ | PROT_WRITE | PROT_EXEC) != 0) {
        Log("mprotect wrapper text failed: %s", strerror(errno));
        return false;
    }

    site[0] = opcode;
    const int32_t displacement = static_cast<int32_t>(relative);
    memcpy(site + 1, &displacement, sizeof(displacement));
    for (size_t index = 5; index < instructionSize; ++index) {
        site[index] = 0x90;
    }

    if (mprotect(
            reinterpret_cast<void*>(pageStart),
            static_cast<size_t>(pageSize),
            PROT_READ | PROT_EXEC) != 0) {
        Log("restore wrapper text protection failed: %s", strerror(errno));
    }
    return true;
}

bool WriteBytes(uint8_t* site, const uint8_t* bytes, size_t length) {
    if (site == nullptr || bytes == nullptr || length == 0) {
        return false;
    }

    const uintptr_t start = reinterpret_cast<uintptr_t>(site);
    if (length > UINTPTR_MAX - start) {
        return false;
    }

    const uintptr_t end = start + length;
    const long pageSize = sysconf(_SC_PAGESIZE);
    if (pageSize <= 0) {
        Log("could not determine the system page size");
        return false;
    }

    const uintptr_t pageMask = static_cast<uintptr_t>(pageSize) - 1;
    if (end > UINTPTR_MAX - pageMask) {
        return false;
    }

    const uintptr_t pageStart = start &
        ~(static_cast<uintptr_t>(pageSize) - 1);
    const uintptr_t pageEnd = (end + pageMask) & ~pageMask;
    const size_t protectLength = static_cast<size_t>(pageEnd - pageStart);
    if (mprotect(
            reinterpret_cast<void*>(pageStart),
            protectLength,
            PROT_READ | PROT_WRITE | PROT_EXEC) != 0) {
        Log("mprotect wrapper text failed: %s", strerror(errno));
        return false;
    }

    memcpy(site, bytes, length);

    if (mprotect(
            reinterpret_cast<void*>(pageStart),
            protectLength,
            PROT_READ | PROT_EXEC) != 0) {
        Log("restore wrapper text protection failed: %s", strerror(errno));
    }
    return true;
}

bool WriteCall(uint8_t* site, uintptr_t target) {
    return WriteBranch(site, target, 0xE8, 5);
}

bool WriteJump(uint8_t* site, uintptr_t target) {
    return WriteBranch(site, target, 0xE9, 6);
}

void PatchNapiCallbackStub(uintptr_t wrapperBase, void* trampoline) {
    struct StubPatch {
        uintptr_t rva;
        size_t trampolineOffset;
        const char* name;
    };
    static const StubPatch patches[] = {
        {0x4581daa, 16, "napi_get_cb_info"},
        {0x4581d44, 32, "napi_call_function"},
    };

    for (const StubPatch& patch : patches) {
        auto* stub = reinterpret_cast<uint8_t*>(wrapperBase + patch.rva);
        if (stub[0] != 0xFF || stub[1] != 0x25) {
            Log(
                "unexpected %s stub bytes rva=0x%llx bytes=%02x %02x %02x",
                patch.name,
                static_cast<unsigned long long>(patch.rva),
                stub[0],
                stub[1],
                stub[2]);
            continue;
        }

        auto* functionTrampoline =
            static_cast<uint8_t*>(trampoline) + patch.trampolineOffset;
        if (WriteJump(
                stub,
                reinterpret_cast<uintptr_t>(functionTrampoline))) {
            Log("patched %s stub", patch.name);
        }
    }
}

void InstallCallSitePatches() {
    _dyld_image wrapper = {};
    for (int attempt = 0; attempt < 3000; ++attempt) {
        if (FindWrapperImage(&wrapper)) {
            break;
        }
        usleep(10000);
    }

    if (wrapper.header == nullptr) {
        Log("wrapper.node was not found");
        return;
    }

    const uintptr_t base = reinterpret_cast<uintptr_t>(wrapper.header);
    Log("wrapper image=%s base=%p", wrapper.name != nullptr ? wrapper.name : "", wrapper.header);
    gWrapperBase = base;
    void* trampoline = BuildTrampoline(base);
    if (trampoline == nullptr) {
        return;
    }
    Log("trampoline=%p", trampoline);

    static const uintptr_t kSites[] = {
        0xdb9731,
        0xdbe030,
        0xdbe0ea,
        0xdc16f3,
        0xdceb76,
        0xdced26,
        0xdd17e4,
        0xdd1972,
    };

    int patched = 0;
    for (uintptr_t rva : kSites) {
        uint8_t* site = reinterpret_cast<uint8_t*>(base + rva);
        if (site[0] == 0x90 && site[1] == 0x90 && site[2] == 0x90 &&
            site[3] == 0x90 && site[4] == 0x90) {
            if (WriteCall(site, reinterpret_cast<uintptr_t>(trampoline))) {
                ++patched;
            }
        } else {
            Log(
                "unexpected call-site bytes rva=0x%llx bytes=%02x %02x %02x %02x %02x",
                static_cast<unsigned long long>(rva),
                site[0],
                site[1],
                site[2],
                site[3],
                site[4]);
        }
    }

    gPatchInstalled = patched == static_cast<int>(sizeof(kSites) / sizeof(kSites[0]));
    Log("patched %d/%zu recall sites", patched, sizeof(kSites) / sizeof(kSites[0]));

    static constexpr uintptr_t kGroupElementCallSite = 0xdd70bc;
    uint8_t* groupElementCall =
        reinterpret_cast<uint8_t*>(base + kGroupElementCallSite);
    if (groupElementCall[0] == 0xE8) {
        int32_t displacement = 0;
        memcpy(&displacement, groupElementCall + 1, sizeof(displacement));
        const uintptr_t target = reinterpret_cast<uintptr_t>(groupElementCall) +
            5 +
            static_cast<intptr_t>(displacement);
        if (target == base + 0x4580e44) {
            gGroupElementOriginal = reinterpret_cast<StdStringCopyFn>(target);
            if (WriteCall(
                    groupElementCall,
                    reinterpret_cast<uintptr_t>(&GroupElementHook))) {
                Log("installed group element anchor probe");
            }
        } else {
            Log(
                "unexpected group element copy target rva=0x%llx target=0x%llx",
                static_cast<unsigned long long>(kGroupElementCallSite),
                static_cast<unsigned long long>(target - base));
        }
    } else {
        Log(
            "unexpected group element bytes rva=0x%llx bytes=%02x %02x %02x %02x %02x",
            static_cast<unsigned long long>(kGroupElementCallSite),
            groupElementCall[0],
            groupElementCall[1],
            groupElementCall[2],
            groupElementCall[3],
            groupElementCall[4]);
    }

    static constexpr uintptr_t kGroupLogCallSite = 0xdd7194;
    uint8_t* groupLogCall = reinterpret_cast<uint8_t*>(base + kGroupLogCallSite);
    if (groupLogCall[0] == 0xE8) {
        int32_t displacement = 0;
        memcpy(&displacement, groupLogCall + 1, sizeof(displacement));
        const uintptr_t target = reinterpret_cast<uintptr_t>(groupLogCall) +
            5 +
            static_cast<intptr_t>(displacement);
        if (target == base + 0xdd73ba) {
            gGroupLogOriginal = reinterpret_cast<GroupLogFn>(target);
            if (WriteCall(
                    groupLogCall,
                    reinterpret_cast<uintptr_t>(&GroupLogHook))) {
                Log("installed group recall probe");
            }
        } else {
            Log(
                "unexpected group log target rva=0x%llx target=0x%llx",
                static_cast<unsigned long long>(kGroupLogCallSite),
                static_cast<unsigned long long>(target - base));
        }
    } else {
        Log(
            "unexpected group log bytes rva=0x%llx bytes=%02x %02x %02x %02x %02x",
            static_cast<unsigned long long>(kGroupLogCallSite),
            groupLogCall[0],
            groupLogCall[1],
            groupLogCall[2],
            groupLogCall[3],
            groupLogCall[4]);
    }

    static constexpr uintptr_t kMsgListChangedSequenceSite = 0x3ea426;
    static constexpr uint8_t kExpectedSequenceStore[] = {
        0x89,
        0x97,
        0xa0,
        0x00,
        0x00,
        0x00,
    };
    uint8_t* msgListChangedSequence =
        reinterpret_cast<uint8_t*>(base + kMsgListChangedSequenceSite);
    if (memcmp(
            msgListChangedSequence,
            kExpectedSequenceStore,
            sizeof(kExpectedSequenceStore)) == 0) {
        const uintptr_t hookTrampoline =
            reinterpret_cast<uintptr_t>(trampoline) + 48;
        if (WriteJump(msgListChangedSequence, hookTrampoline)) {
            Log("installed msg list full-refresh hook");
        }
    } else {
        Log(
            "unexpected msg list sequence bytes rva=0x%llx "
            "bytes=%02x %02x %02x %02x %02x %02x",
            static_cast<unsigned long long>(kMsgListChangedSequenceSite),
            msgListChangedSequence[0],
            msgListChangedSequence[1],
            msgListChangedSequence[2],
            msgListChangedSequence[3],
            msgListChangedSequence[4],
            msgListChangedSequence[5]);
    }

    static constexpr uintptr_t kGrayTipNotifyCallGate = 0xf2548c;
    static constexpr uint8_t kExpectedCallGate[] = {0x74, 0x12};
    static constexpr uint8_t kAlwaysCallNotify[] = {0x90, 0x90};
    uint8_t* notifyCallGate =
        reinterpret_cast<uint8_t*>(base + kGrayTipNotifyCallGate);
    if (memcmp(
            notifyCallGate,
            kExpectedCallGate,
            sizeof(kExpectedCallGate)) == 0) {
        if (WriteBytes(
                notifyCallGate,
                kAlwaysCallNotify,
                sizeof(kAlwaysCallNotify))) {
            Log("enabled gray tip notification call");
        }
    } else {
        Log(
            "unexpected gray tip call gate bytes rva=0x%llx bytes=%02x %02x",
            static_cast<unsigned long long>(kGrayTipNotifyCallGate),
            notifyCallGate[0],
            notifyCallGate[1]);
    }

    static constexpr uintptr_t kGrayTipNotifySequenceGate = 0xf25f75;
    static constexpr uint8_t kExpectedSequenceGate[] = {
        0x44,
        0x0a,
        0x7d,
        0xbf,
    };
    static constexpr uint8_t kForceNotify[] = {0x41, 0xb7, 0x01, 0x90};
    uint8_t* notifySequenceGate =
        reinterpret_cast<uint8_t*>(base + kGrayTipNotifySequenceGate);
    if (memcmp(
            notifySequenceGate,
            kExpectedSequenceGate,
            sizeof(kExpectedSequenceGate)) == 0) {
        if (WriteBytes(
                notifySequenceGate,
                kForceNotify,
                sizeof(kForceNotify))) {
            Log("forced immediate gray tip UI notification");
        }
    } else {
        Log(
            "unexpected gray tip sequence gate bytes rva=0x%llx "
            "bytes=%02x %02x %02x %02x",
            static_cast<unsigned long long>(kGrayTipNotifySequenceGate),
            notifySequenceGate[0],
            notifySequenceGate[1],
            notifySequenceGate[2],
            notifySequenceGate[3]);
    }

    PatchNapiCallbackStub(base, trampoline);
}

void* InstallThread(void*) {
    InstallCallSitePatches();
    return nullptr;
}

__attribute__((constructor)) void InitializeHook() {
    Log("QQAR hook loaded pid=%d", getpid());
    Log("N-API bridge loaded=%s", LoadNapiApi() ? "true" : "false");

    pthread_t thread = {};
    if (pthread_create(&thread, nullptr, InstallThread, nullptr) == 0) {
        pthread_detach(thread);
    } else {
        Log("could not create installer thread");
    }
}

} // namespace

#define DYLD_INTERPOSE(replacement, replacee)                                     \
    __attribute__((used)) static struct {                                         \
        const void* replacement;                                                  \
        const void* replacee;                                                     \
    } _interpose_##replacee __attribute__((section("__DATA,__interpose"))) = {    \
        reinterpret_cast<const void*>(reinterpret_cast<uintptr_t>(&replacement)), \
        reinterpret_cast<const void*>(reinterpret_cast<uintptr_t>(&replacee)),    \
    }

extern "C" napi_status napi_define_class(
    napi_env,
    const char*,
    size_t,
    napi_callback,
    void*,
    size_t,
    const napi_property_descriptor*,
    napi_value*);

DYLD_INTERPOSE(DefineClassHook, napi_define_class);

extern "C" napi_status napi_get_cb_info(
    napi_env,
    napi_callback_info,
    size_t*,
    napi_value*,
    napi_value*,
    void**);

DYLD_INTERPOSE(GetCbInfoHook, napi_get_cb_info);

extern "C" napi_status napi_call_function(
    napi_env,
    napi_value,
    napi_value,
    size_t,
    const napi_value*,
    napi_value*);

DYLD_INTERPOSE(CallFunctionHook, napi_call_function);

extern "C" napi_status napi_create_reference(
    napi_env,
    napi_value,
    uint32_t,
    napi_ref*);

DYLD_INTERPOSE(CreateReferenceHook, napi_create_reference);
