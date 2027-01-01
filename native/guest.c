#include <stdio.h>
#include <string.h>
#include "hooks.h"

#define NSO_MAGIC 0x304F534E

static const uint8_t g_known[GAME_MODULE_SIZE] = {
    0xe0, 0xf3, 0xcc, 0xfa, 0xf5, 0x00, 0x65, 0xae, 0x4e, 0xa0, 0x1e, 0xb5, 0xae, 0xb1, 0x3b, 0x1a,
    0x45, 0xda, 0x33, 0x48,
};

int runtime_is_triforce(const wchar_t *runtime)
{
    const wchar_t *slash = wcsrchr(runtime, L'\\');
    return _wcsicmp(slash ? slash + 1 : runtime, L"Triforce.exe") == 0;
}

int runtime_known(const wchar_t *runtime)
{
    static const wchar_t *const names[] = {
        L"Triforce.exe", L"hookshot.exe", L"HeyListen.exe", L"relink-game.exe", L"longshot-game.exe", L"ocarina_reborn.exe",
    };
    const wchar_t *slash = wcsrchr(runtime, L'\\');
    for (size_t i = 0; i < _countof(names); i++)
        if (_wcsicmp(slash ? slash + 1 : runtime, names[i]) == 0)
            return 1;
    return 0;
}

static int main_beside(const wchar_t *runtime, wchar_t *path)
{
    static const wchar_t *const folders[] = { L".triforce_exefs", L".hookshot_exefs", L".relink_exefs", L".ocarina_reborn_exefs" };
    wchar_t dir[MAX_PATH];
    if (wcscpy_s(dir, MAX_PATH, runtime) != 0)
        return 0;
    for (int up = 0; up < 2; up++)
    {
        wchar_t *slash = wcsrchr(dir, L'\\');
        if (!slash)
            return 0;
        *slash = 0;
        for (size_t k = 0; k < _countof(folders); k++)
            if (swprintf_s(path, MAX_PATH, L"%s\\%s\\main", dir, folders[k]) >= 0 && GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES)
                return 1;
    }
    return 0;
}

static int main_module(const wchar_t *path, uint8_t *module)
{
    uint8_t head[GAME_MODULE_OFFSET + GAME_MODULE_SIZE];
    DWORD got = 0;
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (file == INVALID_HANDLE_VALUE)
        return 0;
    int read = ReadFile(file, head, sizeof head, &got, NULL) && got == sizeof head && *(const uint32_t *)head == NSO_MAGIC;
    CloseHandle(file);
    if (read)
        memcpy(module, head + GAME_MODULE_OFFSET, GAME_MODULE_SIZE);
    return read;
}

static int hex(wchar_t c)
{
    return c >= L'0' && c <= L'9' ? c - L'0' : c >= L'a' && c <= L'f' ? c - L'a' + 10 : c >= L'A' && c <= L'F' ? c - L'A' + 10 : -1;
}

static int stated_module(const wchar_t *text, uint8_t *module)
{
    if (wcslen(text) != GAME_MODULE_SIZE * 2)
        return 0;
    for (size_t i = 0; i < GAME_MODULE_SIZE; i++)
    {
        int high = hex(text[i * 2]), low = hex(text[i * 2 + 1]);
        if (high < 0 || low < 0)
            return 0;
        module[i] = (uint8_t)(high << 4 | low);
    }
    return 1;
}

int guest_known_game(const wchar_t *runtime)
{
    wchar_t path[MAX_PATH];
    uint8_t module[GAME_MODULE_SIZE];
    int beside = main_beside(runtime, path);
    int read = beside ? main_module(path, module) : stated_module(g_settings.game, module);
    if (!read || memcmp(module, g_known, sizeof g_known) != 0)
    {
        plog("standing down: this is not the game build Ocarina Notes knows (%s)",
            read ? "another module id" : beside ? "the main beside the runtime cannot be read" : "no main beside the runtime, and no game= in the settings");
        return 0;
    }
    plog("game: the game's main module is the build Ocarina Notes knows, %s", beside ? "read beside the runtime" : "as the companion read it from the port's game file");
    return 1;
}
