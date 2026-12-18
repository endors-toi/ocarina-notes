#include <string.h>
#include "hooks.h"

#define PAD_SIZE 32

static volatile uint32_t *volatile g_pad;
static volatile LONG64 g_pad_tried;

static volatile uint32_t *pad_block(void)
{
    if (g_pad)
        return g_pad;
    LONG64 now = (LONG64)GetTickCount64();
    LONG64 last = g_pad_tried;
    if (now - last < 250 || InterlockedCompareExchange64(&g_pad_tried, now, last) != last)
        return NULL;
    HANDLE map = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, L"Local\\OcarinaNotes.TestPad");
    if (!map)
        return NULL;
    void *view = MapViewOfFile(map, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, PAD_SIZE);
    if (!view)
    {
        CloseHandle(map);
        return NULL;
    }
    InterlockedExchange((volatile LONG *)view, 1);
    g_pad = (volatile uint32_t *)view;
    plog("test: the virtual pad's block is open");
    return g_pad;
}

static DWORD WINAPI pad_get_state(DWORD user, void *state)
{
    volatile uint32_t *b = pad_block();
    if (user == 0 && b && b[1] && state)
    {
        uint8_t *s = (uint8_t *)state;
        memset(s, 0, 16);
        *(DWORD *)s = b[3];
        *(WORD *)(s + 4) = (WORD)b[2];
        uint32_t triggers = b[4];
        s[6] = (uint8_t)triggers;
        s[7] = (uint8_t)(triggers >> 8);
        memcpy(s + 8, (const void *)(b + 5), 8);
        return ERROR_SUCCESS;
    }
    return ERROR_DEVICE_NOT_CONNECTED;
}

static DWORD WINAPI pad_thread(LPVOID unused)
{
    (void)unused;
    HMODULE target = LoadLibraryW(L"xinput1_4.dll");
    uint8_t *fn = target ? (uint8_t *)(void *)GetProcAddress(target, "XInputGetState") : NULL;
    if (!fn)
    {
        plog("test: the virtual pad is not placed");
        return 0;
    }
    uint8_t jump[14] = { 0xFF, 0x25, 0, 0, 0, 0 };
    uint64_t to = (uint64_t)(uintptr_t)pad_get_state;
    memcpy(jump + 6, &to, sizeof to);
    DWORD old;
    if (!VirtualProtect(fn, sizeof jump, PAGE_EXECUTE_READWRITE, &old))
    {
        plog("test: the virtual pad is not placed (%lu)", GetLastError());
        return 0;
    }
    memcpy(fn, jump, sizeof jump);
    VirtualProtect(fn, sizeof jump, old, &old);
    FlushInstructionCache(GetCurrentProcess(), fn, sizeof jump);
    plog("test: the virtual pad answers XInputGetState: pad 0 while its block says so, no other pad");
    return 0;
}

void testpad_start(void)
{
    HANDLE t = CreateThread(NULL, 0, pad_thread, NULL, 0, NULL);
    if (t)
        CloseHandle(t);
}
