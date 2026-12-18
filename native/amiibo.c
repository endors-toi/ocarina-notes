#include <stdio.h>
#include <string.h>
#include "hooks.h"

#define CHANNEL_NAME 0x76
#define CHANNEL_STATUS 0x77
#define BLOCK_SIZE 512
#define NAME_BYTES 256
#define NAME_LIMIT 200
#define OPEN_EVERY_MS 1000

typedef struct amiibo_block
{
    volatile LONG request;
    volatile LONG length;
    char name[NAME_BYTES];
    volatile LONG handed;
    volatile LONG status_sequence;
    volatile LONG status;
} amiibo_block;

int (*rt_rx_option)(int id, int fallback);
uint8_t *const *rt_vk;

static amiibo_block *volatile g_block;
static HANDLE g_mapping;
static volatile LONG64 g_tried;
static volatile LONG g_busy;
static int g_handing;
static LONG g_sequence;
static LONG g_length;
static LONG g_at;
static char g_name[NAME_BYTES + 1];
static int g_held;

static amiibo_block *block(ULONGLONG now)
{
    amiibo_block *known = g_block;
    if (known)
        return known;
    LONG64 tried = g_tried;
    if (tried && now - (ULONGLONG)tried < OPEN_EVERY_MS)
        return NULL;
    if (InterlockedCompareExchange64(&g_tried, (LONG64)now, tried) != tried)
        return NULL;
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\OcarinaNotes.Amiibo.%d", g_settings.standin_port);
    HANDLE mapping = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, name);
    if (!mapping)
        return NULL;
    amiibo_block *view = (amiibo_block *)MapViewOfFile(mapping, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, BLOCK_SIZE);
    if (!view)
    {
        CloseHandle(mapping);
        return NULL;
    }
    if (InterlockedCompareExchangePointer((PVOID volatile *)&g_block, view, NULL) != NULL)
    {
        UnmapViewOfFile(view);
        CloseHandle(mapping);
        return g_block;
    }
    g_mapping = mapping;
    plog("amiibo: the companion's reader block is open, and held open so a restarted companion finds it");
    return view;
}

static int sanctioned(const char *name, LONG length)
{
    static const char prefix[] = "ocarina-notes-";
    static const char suffix[] = ".bin";
    LONG p = (LONG)(sizeof prefix - 1), s = (LONG)(sizeof suffix - 1);
    if (length <= p + s || length >= NAME_LIMIT)
        return 0;
    if (memcmp(name, prefix, p) != 0 || memcmp(name + length - s, suffix, s) != 0)
        return 0;
    for (LONG i = p; i < length - s; i++)
        if (name[i] < '0' || name[i] > '9')
            return 0;
    return 1;
}

static int next_byte(amiibo_block *b)
{
    if (!g_handing)
    {
        LONG request = InterlockedCompareExchange(&b->request, 0, 0);
        LONG handed = InterlockedCompareExchange(&b->handed, 0, 0);
        if (request == handed)
            return 0;
        if (tab_menu_open())
        {
            if (!g_held)
                plog("amiibo: request %ld waits while the pause menu shows, so the game is looking when the card lands", request);
            g_held = 1;
            return 0;
        }
        if (g_held)
            plog("amiibo: the pause menu is closed; request %ld is handed now", request);
        g_held = 0;
        LONG length = b->length;
        int fits = length >= 0 && length <= NAME_BYTES;
        if (fits)
            memcpy(g_name, b->name, (size_t)length);
        if (!fits || (length && !sanctioned(g_name, length)))
        {
            plog("amiibo: refused a name the companion does not write (%ld bytes); nothing is handed", length);
            InterlockedExchange(&b->handed, request);
            return 0;
        }
        g_name[length] = 0;
        g_handing = 1;
        g_sequence = request;
        g_length = length;
        g_at = 0;
    }
    if (g_at < g_length)
        return (unsigned char)g_name[g_at++];
    g_handing = 0;
    InterlockedExchange(&b->handed, g_sequence);
    if (g_length)
        plog("amiibo: handed %s", g_name);
    else
        plog("amiibo: handed the take-off");
    return 0x0a;
}

int h_rx_option(int id, int fallback)
{
    if (id != CHANNEL_NAME)
        return rt_rx_option(id, fallback);
    amiibo_block *b = block(GetTickCount64());
    if (!b || InterlockedCompareExchange(&g_busy, 1, 0) != 0)
        return rt_rx_option(id, fallback);
    int answer = next_byte(b);
    InterlockedExchange(&g_busy, 0);
    return answer > 0 ? answer : rt_rx_option(id, fallback);
}

uint64_t h_rx_option_set(uint64_t id, uint64_t value, uint64_t third, uint64_t fourth)
{
    if ((int)id == CHANNEL_STATUS)
    {
        amiibo_block *b = block(GetTickCount64());
        if (b)
        {
            InterlockedExchange(&b->status, (LONG)value);
            InterlockedIncrement(&b->status_sequence);
            plog("amiibo: reader status %d", (int)value);
            return 0;
        }
    }
    const uint8_t *table = *rt_vk;
    if (!table)
        return 0;
    uint64_t (*set)(uint64_t, uint64_t, uint64_t, uint64_t) = *(uint64_t (*const *)(uint64_t, uint64_t, uint64_t, uint64_t))(table + VK_SET_OPTION);
    return set ? set(id, value, third, fourth) : 0;
}
