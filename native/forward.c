#include <stdint.h>
#include <string.h>
#include <wchar.h>
#include "proxy.h"
#include "forwards.h"

extern void *fw_slots[FORWARD_COUNT];

static INIT_ONCE g_once = INIT_ONCE_STATIC_INIT;
static HMODULE g_system;

static const char *const g_error_codes[] = {
    "WinHttpAddRequestHeadersEx", "WinHttpCreateProxyResolver", "WinHttpFreeProxySettingsEx",
    "WinHttpGetProxyForUrlEx", "WinHttpGetProxyForUrlEx2", "WinHttpGetProxyResult", "WinHttpGetProxyResultEx",
    "WinHttpGetProxySettingsEx", "WinHttpGetProxySettingsResultEx", "WinHttpGetProxySettingsVersion",
    "WinHttpIsHostInProxyBypassList", "WinHttpProtocolReceive", "WinHttpProtocolSend",
    "WinHttpQueryConnectionGroup", "WinHttpQueryHeadersEx", "WinHttpReadDataEx", "WinHttpReadProxySettings",
    "WinHttpRegisterProxyChangeNotification", "WinHttpResetAutoProxy", "WinHttpSetProxySettingsPerUser",
    "WinHttpUnregisterProxyChangeNotification", "WinHttpWebSocketClose", "WinHttpWebSocketQueryCloseStatus",
    "WinHttpWebSocketReceive", "WinHttpWebSocketSend", "WinHttpWebSocketShutdown", "WinHttpWriteProxySettings",
};

static DWORD missing(void)
{
    return g_system ? ERROR_PROC_NOT_FOUND : ERROR_MOD_NOT_FOUND;
}

static DWORD_PTR fail_zero(void)
{
    SetLastError(missing());
    return 0;
}

static DWORD_PTR fail_error(void)
{
    DWORD error = missing();
    SetLastError(error);
    return error;
}

static DWORD_PTR fail_callback(void)
{
    SetLastError(missing());
    return (DWORD_PTR)-1;
}

static DWORD_PTR fail_can_unload(void)
{
    return (DWORD)S_FALSE;
}

static DWORD_PTR fail_class(void)
{
    return (DWORD)CLASS_E_CLASSNOTAVAILABLE;
}

static void *failure(const char *name)
{
    DWORD_PTR (*fail)(void) = fail_zero;
    if (strcmp(name, "DllCanUnloadNow") == 0)
        fail = fail_can_unload;
    else if (strcmp(name, "DllGetClassObject") == 0)
        fail = fail_class;
    else if (strcmp(name, "WinHttpSetStatusCallback") == 0)
        fail = fail_callback;
    else
        for (size_t i = 0; i < sizeof g_error_codes / sizeof g_error_codes[0]; i++)
            if (strcmp(name, g_error_codes[i]) == 0)
                fail = fail_error;
    return (void *)(uintptr_t)fail;
}

static BOOL CALLBACK load(PINIT_ONCE once, PVOID parameter, PVOID *context)
{
    (void)once;
    (void)parameter;
    (void)context;
    wchar_t path[MAX_PATH];
    UINT n = GetSystemDirectoryW(path, MAX_PATH);
    if (n > 0 && n < MAX_PATH && wcscat_s(path, MAX_PATH, L"\\winhttp.dll") == 0)
        g_system = LoadLibraryW(path);
    if (g_system)
        plog("forward: the system's winhttp.dll is loaded; each of its %d exports is resolved when first called", FORWARD_COUNT);
    else
        plog("forward: the system's winhttp.dll could not be loaded (%lu); every WinHTTP call fails as a missing WinHTTP would", GetLastError());
    return TRUE;
}

void *fw_resolve(unsigned index)
{
    if (index >= FORWARD_COUNT)
        return (void *)(uintptr_t)fail_zero;
    InitOnceExecuteOnce(&g_once, load, NULL, NULL);
    void *target = g_system ? (void *)(uintptr_t)GetProcAddress(g_system, forward_names[index]) : NULL;
    if (!target)
    {
        if (g_system)
            plog("forward: %s is not in the system's winhttp.dll; its calls fail", forward_names[index]);
        target = failure(forward_names[index]);
    }
    InterlockedExchangePointer(&fw_slots[index], target);
    return target;
}
