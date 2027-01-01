#include <stdint.h>
#include <string.h>
#include <wchar.h>
#include "proxy.h"
#include <mmsystem.h>
#include "forwards.h"

extern void *fw_slots[FORWARD_COUNT];

static INIT_ONCE g_once = INIT_ONCE_STATIC_INIT;
static HMODULE g_system;

static DWORD_PTR fail_zero(void)
{
    SetLastError(g_system ? ERROR_PROC_NOT_FOUND : ERROR_MOD_NOT_FOUND);
    return 0;
}

static DWORD_PTR fail_result(void)
{
    return MMSYSERR_NODRIVER;
}

static DWORD_PTR fail_mci(void)
{
    return MCIERR_DEVICE_NOT_INSTALLED;
}

static DWORD_PTR fail_position(void)
{
    return (DWORD_PTR)-1;
}

static int begins(const char *name, const char *with)
{
    return strncmp(name, with, strlen(with)) == 0;
}

static void *failure(const char *name)
{
    static const char *const results[] = {
        "waveIn", "waveOut", "midi", "mixer", "aux", "joy", "timeBeginPeriod", "timeEndPeriod", "timeGetDevCaps",
        "timeGetSystemTime", "timeKillEvent", "mmioAdvance", "mmioAscend", "mmioClose", "mmioCreateChunk",
        "mmioDescend", "mmioFlush", "mmioGetInfo", "mmioRename", "mmioSetBuffer", "mmioSetInfo",
    };
    static const char *const positions[] = { "mmioRead", "mmioSeek", "mmioWrite" };
    DWORD_PTR (*fail)(void) = fail_zero;
    if (name && !strstr(name, "GetNumDevs"))
    {
        if (begins(name, "mciSend"))
            fail = fail_mci;
        for (size_t i = 0; i < _countof(results); i++)
            if (begins(name, results[i]))
                fail = fail_result;
        for (size_t i = 0; i < _countof(positions); i++)
            if (begins(name, positions[i]))
                fail = fail_position;
    }
    return (void *)(uintptr_t)fail;
}

static BOOL CALLBACK load(PINIT_ONCE once, PVOID parameter, PVOID *context)
{
    (void)once;
    (void)parameter;
    (void)context;
    wchar_t path[MAX_PATH];
    UINT n = GetSystemDirectoryW(path, MAX_PATH);
    if (n > 0 && n < MAX_PATH && wcscat_s(path, MAX_PATH, L"\\winmm.dll") == 0)
        g_system = LoadLibraryW(path);
    if (g_system)
        plog("forward: the system's winmm.dll is loaded; each of its %d exports is resolved when first called", FORWARD_COUNT);
    else
        plog("forward: the system's winmm.dll could not be loaded (%lu); every call to it fails", GetLastError());
    return TRUE;
}

void *fw_resolve(unsigned index)
{
    if (index >= FORWARD_COUNT)
        return (void *)(uintptr_t)fail_zero;
    InitOnceExecuteOnce(&g_once, load, NULL, NULL);
    const char *name = forwards[index].name;
    void *target = g_system ? (void *)(uintptr_t)GetProcAddress(g_system, name ? name : MAKEINTRESOURCEA(forwards[index].ordinal)) : NULL;
    if (!target)
    {
        if (g_system)
            plog("forward: %s (ordinal %u) is not in the system's winmm.dll; its calls fail", name ? name : "-", forwards[index].ordinal);
        target = failure(name);
    }
    InterlockedExchangePointer(&fw_slots[index], target);
    return target;
}
