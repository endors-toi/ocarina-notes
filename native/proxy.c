#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include <wchar.h>
#include "hooks.h"

settings g_settings;
static HANDLE g_log = INVALID_HANDLE_VALUE;

static void settings_path(const wchar_t *ini, size_t folder, wchar_t *value)
{
    if (!value[0] || value[0] == L'\\' || value[1] == L':')
        return;
    size_t n = wcslen(value);
    if (folder + 1 + n >= MAX_PATH)
    {
        value[0] = 0;
        return;
    }
    wchar_t joined[MAX_PATH];
    wmemcpy(joined, ini, folder);
    joined[folder] = L'\\';
    wmemcpy(joined + folder + 1, value, n + 1);
    wcscpy_s(value, MAX_PATH, joined);
}

void settings_load(HINSTANCE self)
{
    static const wchar_t name[] = L"ocarina_notes\\ocarina_notes.ini";
    wchar_t ini[MAX_PATH];
    DWORD n = GetModuleFileNameW(self, ini, MAX_PATH);
    if (n == 0 || n >= MAX_PATH)
        return;
    wchar_t *slash = wcsrchr(ini, L'\\');
    if (!slash || (size_t)(slash + 1 - ini) + _countof(name) >= MAX_PATH)
        return;
    wcscpy_s(slash + 1, MAX_PATH - (slash + 1 - ini), name);
    if (GetFileAttributesW(ini) == INVALID_FILE_ATTRIBUTES)
        return;
    size_t folder = (size_t)(wcsrchr(ini, L'\\') - ini);

    g_settings.enabled = GetPrivateProfileIntW(L"proxy", L"enabled", 0, ini);
    g_settings.standin_port = GetPrivateProfileIntW(L"proxy", L"standin_port", 0, ini);
    GetPrivateProfileStringW(L"proxy", L"ca_der", L"", g_settings.ca_der, MAX_PATH, ini);
    GetPrivateProfileStringW(L"proxy", L"log", L"", g_settings.log, MAX_PATH, ini);
    g_settings.test_controls = GetPrivateProfileIntW(L"proxy", L"test_controls", 0, ini);
    g_settings.tab = GetPrivateProfileIntW(L"proxy", L"tab", 0, ini);
    GetPrivateProfileStringW(L"proxy", L"game", L"", g_settings.game, _countof(g_settings.game), ini);
    settings_path(ini, folder, g_settings.ca_der);
    settings_path(ini, folder, g_settings.log);

    if (g_settings.log[0])
        g_log = CreateFileW(g_settings.log, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
}

void plog(const char *format, ...)
{
    if (g_log == INVALID_HANDLE_VALUE)
        return;
    char line[2048];
    SYSTEMTIME t;
    GetLocalTime(&t);
    int head = _snprintf_s(line, sizeof line, _TRUNCATE, "[%04u-%02u-%02u %02u:%02u:%02u.%03u] [%lu:%lu] ",
        t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds,
        GetCurrentProcessId(), GetCurrentThreadId());
    if (head < 0)
        return;
    va_list args;
    va_start(args, format);
    int body = _vsnprintf_s(line + head, sizeof line - head - 2, _TRUNCATE, format, args);
    va_end(args);
    int len = head + (body < 0 ? (int)strlen(line + head) : body);
    line[len++] = '\r';
    line[len++] = '\n';
    DWORD written;
    WriteFile(g_log, line, (DWORD)len, &written, NULL);
}

static const wchar_t *next_argument(const wchar_t *at, wchar_t *out, size_t room)
{
    while (*at == L' ' || *at == L'\t')
        at++;
    if (!*at)
        return NULL;
    size_t n = 0;
    int quoted = 0;
    for (; *at && (quoted || (*at != L' ' && *at != L'\t')); at++)
    {
        if (*at == L'"')
            quoted = !quoted;
        else if (n + 1 < room)
            out[n++] = *at;
    }
    out[n] = 0;
    return at;
}

static int crash_watch(DWORD *game, char *run, size_t room)
{
    wchar_t argument[128];
    const wchar_t *at = next_argument(GetCommandLineW(), argument, _countof(argument));
    if (!at || !(at = next_argument(at, argument, _countof(argument))) || wcscmp(argument, L"--crash-watch") != 0)
        return 0;
    *game = 0;
    run[0] = 0;
    if ((at = next_argument(at, argument, _countof(argument))) != NULL)
    {
        *game = wcstoul(argument, NULL, 10);
        if (next_argument(at, argument, _countof(argument)))
        {
            size_t n = 0;
            for (const wchar_t *c = argument; *c && n + 1 < room; c++)
                if ((*c >= L'0' && *c <= L'9') || (*c >= L'a' && *c <= L'f'))
                    run[n++] = (char)*c;
            run[n] = 0;
        }
    }
    return 1;
}

static int older_bridge(HINSTANCE self)
{
    static const wchar_t mark[] = L"ocarina_notes\\ocarina_notes.ini";
    wchar_t path[MAX_PATH];
    DWORD n = GetModuleFileNameW(self, path, MAX_PATH);
    wchar_t *slash = n && n < MAX_PATH ? wcsrchr(path, L'\\') : NULL;
    if (!slash || wcscpy_s(slash + 1, MAX_PATH - (slash + 1 - path), L"winhttp.dll") != 0)
        return 0;
    const uint8_t *image = (const uint8_t *)GetModuleHandleW(path);
    if (!image)
        return 0;
    const IMAGE_NT_HEADERS64 *nt = (const IMAGE_NT_HEADERS64 *)(image + ((const IMAGE_DOS_HEADER *)image)->e_lfanew);
    const IMAGE_SECTION_HEADER *section = IMAGE_FIRST_SECTION(nt);
    for (WORD i = 0; i < nt->FileHeader.NumberOfSections; i++, section++)
    {
        if (!(section->Characteristics & IMAGE_SCN_MEM_READ) || section->Misc.VirtualSize < sizeof mark)
            continue;
        const uint8_t *data = image + section->VirtualAddress;
        for (size_t at = 0; at + sizeof mark <= section->Misc.VirtualSize; at += sizeof(wchar_t))
            if (memcmp(data + at, mark, sizeof mark) == 0)
                return 1;
    }
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        wchar_t runtime[MAX_PATH];
        DWORD length = GetModuleFileNameW(NULL, runtime, MAX_PATH);
        if (length == 0 || length >= MAX_PATH || !runtime_known(runtime))
            return TRUE;
        settings_load(self);
        if (older_bridge(self))
        {
            plog("the older bridge, winhttp.dll, is loaded beside this one and serves the game; this one only forwards");
            return TRUE;
        }
        DWORD game;
        char run[64];
        if (crash_watch(&game, run, sizeof run))
        {
            plog("loaded, crash watch of %lu (run %s)", game, run[0] ? run : "-");
            return TRUE;
        }
        if (!g_settings.enabled)
        {
            plog("loaded, pass-through");
            tab_folder(0);
            return TRUE;
        }
        plog("loaded, reviving (stand-in port %d)", g_settings.standin_port);
        hooks_install(self);
        if (g_settings.test_controls)
        {
            plog(hooks_tab_placed() ? "test: the test controls are on: the virtual pad and the page's command channel"
                                    : "test: the test controls are on: the virtual pad only, since the tab's hooks are not placed");
            testpad_start();
        }
        else
            plog("test: the test controls are off");
        tab_folder(hooks_tab_placed());
        if (hooks_tab_placed())
            tab_start();
    }
    return TRUE;
}
