#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include "hooks.h"

#ifndef SEC_IMAGE_NO_EXECUTE
#define SEC_IMAGE_NO_EXECUTE 0x11000000
#endif

settings g_settings;

void plog(const char *format, ...)
{
    va_list args;
    va_start(args, format);
    vprintf(format, args);
    va_end(args);
    putchar('\n');
}

static int imports(const uint8_t *base, const char *dll)
{
    const IMAGE_NT_HEADERS64 *nt = (const IMAGE_NT_HEADERS64 *)(base + ((const IMAGE_DOS_HEADER *)base)->e_lfanew);
    const IMAGE_DATA_DIRECTORY *dir = &nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (!dir->VirtualAddress)
        return 0;
    for (const IMAGE_IMPORT_DESCRIPTOR *d = (const IMAGE_IMPORT_DESCRIPTOR *)(base + dir->VirtualAddress); d->Name; d++)
        if (_stricmp((const char *)base + d->Name, dll) == 0)
            return 1;
    return 0;
}

int wmain(int argc, wchar_t **argv)
{
    if (argc < 2 || argc > 3)
    {
        puts("portcheck <runtime exe> [game module id, for a port that keeps no main beside it]");
        return 2;
    }
    wchar_t path[MAX_PATH];
    DWORD n = GetFullPathNameW(argv[1], MAX_PATH, path, NULL);
    if (n == 0 || n >= MAX_PATH)
        return 2;
    g_settings.tab = 1;
    if (argc == 3)
        wcsncpy_s(g_settings.game, _countof(g_settings.game), argv[2], _TRUNCATE);
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    HANDLE mapping = file == INVALID_HANDLE_VALUE ? NULL : CreateFileMappingW(file, NULL, PAGE_READONLY | SEC_IMAGE_NO_EXECUTE, 0, 0, NULL);
    const uint8_t *base = mapping ? (const uint8_t *)MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, 0) : NULL;
    if (!base)
    {
        printf("cannot map %ls (%lu)\n", path, GetLastError());
        return 2;
    }
    int loads = imports(base, "WINMM.dll");
    printf("WINMM.dll %s\n", loads ? "is imported at load" : "is not imported at load, so the bridge would not be loaded");
    int core = hooks_prepare(path, base);
    hooks_report(core);
    printf("%s\n", core && loads ? "PASS: the bridge can be placed" : "FAIL: the bridge cannot be placed");
    return core && loads ? 0 : 1;
}
