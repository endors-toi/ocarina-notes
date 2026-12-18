#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include "hooks.h"

#define MENU_POINTER 0x84e9cfa8ULL
#define MENU_CATEGORY 0x52c
#define GAMEDATA_POINTER 0x84ea42a8ULL
#define SCREEN_ROW 0x8
#define ROW_NAME 0x20
#define PAGE_NAME "OcarinaNotes_00"
#define OVERLAY_PRESET 0x354
#define OVERLAY_SLOT_COUNT 0x328
#define OVERLAY_SLOTS 0x330
#define SLOT_LAYOUT 0x20
#define PART_PANE 0x1a0
#define PANE_PART 0x8
#define PART_OWN_LAYOUT 0x10
#define PANE_SIZE 0xb0
#define BUTTON_Y 2.0f
#define GAME_FOURTH_X 690.0f
#define PANE_X 0x6c
#define PANE_Y 0x70
#define PANE_FLAGS 0xa8
#define GUIDE_A_BUTTON 1
#define GUIDE_SELECT_LABEL 1
#define GUIDE_BACK_BUTTON 2
#define GUIDE_BACK_LABEL 0
#define SCREEN_LAYOUT 0x28
#define LAYOUT_DATA 0x80
#define DATA_COUNT 0x13c
#define PANE_KIND_MASK 0x3c00000u
#define PANE_KIND_TEXT 0x800000u
#define PANE_KIND_PICTURE 0x400000u
#define INDICATOR_X -1450.0f
#define INDICATOR_Y -1020.0f
#define TAB_CATEGORY 7
#define MAP_CATEGORY 2
#define BOOL_TABLE 0x000
#define OPENED_FLAG 0x6203007au
#define REG_COUNT 100
#define POOL_SIZE 0x40000
#define TEXT_MAX 512
#define MENU_QUIET_MS 300
#define PAGE_GAP_MS 250
#define APPLY_EVERY_MS 100
#define ANSWER_WAIT_MS 3000
#define LIVE_100NS 50000000ULL
#define OPEN_EVERY_MS 1000

#define PAGE_SIZE_BYTES 0x30000
#define PB_SEQUENCE 0x000
#define PB_HEARTBEAT 0x008
#define PB_SCREEN 0x010
#define PB_CONTENT 0x014
#define PB_ANSWERED 0x018
#define PB_OPS 0x01c
#define PB_FOCUS 0x020
#define PB_RING 0x024
#define PB_RING_MAX 28
#define PB_INDICATOR 0x040
#define PB_INDICATOR_MAX 96
#define PB_TITLE 0x0a0
#define PB_LINE 0x0d0
#define PB_PATH_MAX 48
#define PB_OP_AT 0x100
#define OP_SIZE 288
#define OPS_MOST 512
#define OPS_FIRST 128
#define PB_OP_MORE 0xd100
#define OP_PATH 16
#define OP_PATH_MAX 80
#define OP_TEXT 96
#define OP_TEXT_MAX 192
#define PB_FOCUS_AT 0x9100
#define FOCUS_SIZE 512
#define FOCUS_MOST 32
#define FOCUS_PATH 8
#define FOCUS_PATH_MAX 56
#define FOCUS_TITLE 64
#define FOCUS_TITLE_MAX 128
#define FOCUS_LINE 192
#define FOCUS_LINE_MAX 256
#define FOCUS_LABEL 448
#define FOCUS_LABEL_MAX 32
#define FOCUS_RING 480
#define FOCUS_ACTS 1u
#define FOCUS_RINGED 2u

#define PRESS_SIZE_BYTES 256
#define PR_NUMBER 0x00
#define PR_CONTENT 0x04
#define PR_CLOSING 0x08
#define PR_OPENING 0x0c
#define PR_SCREEN 0x10
#define PR_PATH 0x20
#define PR_PATH_MAX 64

#define TEST_SIZE 4096
#define TEST_OPENED 0x000
#define TEST_NUMBER 0x004
#define TEST_DONE 0x008
#define TEST_RESULT 0x00c
#define TEST_COMMAND 0x010
#define TEST_ROOT 0x014
#define TEST_FLOATS 0x018
#define TEST_INTS 0x028
#define TEST_TEXT_LENGTH 0x038
#define TEST_PATH 0x040
#define TEST_PATH_MAX 192
#define TEST_TEXT 0x100
#define TEST_TEXT_MAX 1024
#define TEST_ANSWER 0x500
#define TEST_ANSWER_MAX 1024
#define TEST_POOL 0x10000
#define TEST_JOURNAL 64
#define TEST_OPEN_EVERY_MS 250
#define TEST_IDLE_MS 250
#define ROOT_OVERLAY 9
#define GUIDE_BUTTONS 10
#define GUIDE_LABELS 10
#define PANE_ALPHA 0x74
#define PANE_SCALE 0x60
#define PANE_TURN 0x68
#define ICON_SIZE 0x58
#define ICON_VTABLE 0x84c02cb8ULL
#define ICON_PANE 0x18
#define ICON_SLOT 0x20
#define ICON_ALPHA 0x30
#define ICON_NAME 0x38
#define ICON_STATE 0x48
#define ICON_FLAGS 0x4c
#define ICON_TYPE 0x50
#define ICON_NAME_MAX 0x40
#define ICON_TYPES 6
#define ICONS 128
#define PICTURE_MATERIAL 0x30
#define MATERIAL_TEXTURES 0x30
#define MATERIAL_TEXTURES_END 0x38
#define MATERIAL_ENTRY 0x50
#define ENTRY_WIDTH 0x14
#define ENTRY_HEIGHT 0x16
#define ENTRY_TEXTURE 0x48
#define HEAP_NAME 0x20
#define HEAP_PARENT 0x38
#define HEAP_SCAN 0x400
#define SCREEN_HEAP "StaticScreenHeap"
#define SHOWN_MOST 320
#define SCREEN_FOCUS_LIST 0x2d8
#define NODE_PART 0x8
#define NODE_STATE 0x10
#define NODE_FLAGS 0x18
#define NODE_FOCUSED 0x1000u
#define NODE_DECIDED 4u
#define NODES_MOST 8

enum { CMD_TEXT = 1, CMD_SHOW, CMD_HIDE, CMD_MOVE, CMD_FRAME, CMD_GUIDES, CMD_PROBE, CMD_ICON, CMD_UNDO, CMD_RESET, CMD_STATE, CMD_ALPHA, CMD_SCALE, CMD_TURN };
enum { TEST_OK = 0, TEST_OFF_PAGE = -1, TEST_NO_PANE = -2, TEST_WRONG_KIND = -3, TEST_UNKNOWN = -4, TEST_NOT_BUILT = -5, TEST_FAULTED = -6, TEST_FULL = -7 };
enum { OP_TEXT_KIND = 1, OP_SHOW, OP_HIDE, OP_ICON, OP_COPY, OP_ALPHA, OP_PLACE, OP_SCALE, OP_TURN };

void (*rt_set_text)(uint64_t *regs);
void (*rt_anim_frame)(uint64_t *regs);
void (*rt_slot_label)(uint64_t *regs);
void (*rt_slot_show)(uint64_t *regs);
void (*rt_slot_focus)(uint64_t *regs);
void (*rt_pane_move)(uint64_t *regs);
void (*rt_pane_visible)(uint64_t *regs);
void (*rt_guide_count)(uint64_t *regs);
void (*rt_guide)(uint64_t *regs);
void (*rt_pane_text)(uint64_t *regs);
void (*rt_pane_named)(uint64_t *regs);
void (*rt_game_new)(uint64_t *regs);
void (*rt_icon_make)(uint64_t *regs);
void (*rt_icon_name)(uint64_t *regs);
void (*rt_icon_drop)(uint64_t *regs);
void (*rt_pane_alpha)(uint64_t *regs);
void (*rt_pane_scale)(uint64_t *regs);

static const wchar_t *const ICON_FOLDERS[ICON_TYPES] = {
    L"UI\\Tex\\Icon", L"UI\\CustomTex\\Map\\Dungeon", L"UI\\CustomTex\\Map\\Field",
    L"UI\\Tex\\PictureBook", L"UI\\Tex\\IconSh", L"UI\\CustomTex\\BossName",
};

typedef struct icon
{
    uint64_t pane;
    uint64_t binding;
    uint64_t entry;
    uint8_t original[MATERIAL_ENTRY];
    int type;
    char name[ICON_NAME_MAX];
} icon;

typedef struct change
{
    int command;
    int root;
    uint64_t pane;
    uint32_t visible;
    float x, y, alpha, sx, sy, turn;
} change;

static uint64_t g_page;
static uint64_t g_heap;
static int g_open;
static uint32_t g_openings;
static volatile ULONGLONG g_page_tick;
static volatile ULONGLONG g_menu_tick;
static uint64_t g_pool;
static uint32_t g_used;
static uint32_t g_mark;
static CRITICAL_SECTION g_writing;
static uint64_t g_label;
static uint64_t g_label_pane;
static uint64_t g_guide_pane;
static int g_mod_on;
static uint64_t g_overlay;
static int g_four;
static int g_guides_shown;
static int g_guides_label;
static volatile LONG g_told;

static uint8_t *volatile g_block;
static volatile LONG64 g_block_tried;
static uint8_t *volatile g_press;
static volatile LONG64 g_press_tried;
static uint8_t g_copy[PAGE_SIZE_BYTES];
static int g_have_copy;
static int g_live;
static uint32_t g_applied;
static ULONGLONG g_applied_tick;
static int g_screen_shown;
static uint64_t g_shown[SHOWN_MOST];
static int g_nshown;
static uint64_t g_focus_records[FOCUS_MOST];
static int g_nfocus;
static uint64_t g_title_pane;
static uint64_t g_line_pane;
static uint64_t g_ring_pane;
static uint64_t g_focused;
static int g_focus_index = -1;
static char g_focus_path[FOCUS_PATH_MAX];
static uint32_t g_wait_from;
static ULONGLONG g_wait_until;
static uint32_t g_presses;
static char g_last_press[FOCUS_PATH_MAX];
static int g_decided;
static int g_reapply;

static uint8_t *volatile g_test;
static ULONGLONG g_test_tried;
static uint64_t g_test_pool;
static uint32_t g_test_used;
static change g_journal[TEST_JOURNAL];
static int g_changes;
static int g_test_guides;
static icon g_icons[ICONS];
static int g_nicons;
static uint64_t g_icon_names;

static const float FOUR_TABS_X[4] = { -780.0f, -260.0f, 260.0f, 780.0f };
static const float BUTTON_X[2] = { -1250.0f, 1250.0f };
static const float GAME_BUTTON_X[2] = { -990.0f, 990.0f };

static uint64_t u64at(uint64_t address)
{
    return *(uint64_t *)guest(address);
}

static uint32_t u32at(uint64_t address)
{
    return *(uint32_t *)guest(address);
}

static uint32_t category(void)
{
    uint64_t menu = u64at(MENU_POINTER);
    return menu ? u32at(menu + MENU_CATEGORY) : 0;
}

static int plausible(uint64_t address)
{
    return address >= 0x10000 && address < 0x10000000000ULL;
}

static uint64_t peek64(uint64_t address)
{
    __try
    {
        return plausible(address) ? u64at(address) : 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

static int named_page(uint64_t screen)
{
    uint64_t row = peek64(screen + SCREEN_ROW);
    uint64_t text = row ? peek64(row + ROW_NAME) : 0;
    if (!plausible(text))
        return 0;
    __try
    {
        return strncmp((const char *)guest(text), PAGE_NAME, sizeof PAGE_NAME) == 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

static int map_find(uint64_t table, uint32_t stride, uint32_t hash, uint64_t *record)
{
    uint32_t count = u32at(table + 0x10);
    uint64_t records = u64at(table + 0x18);
    uint64_t map = u64at(table + 0x20);
    uint32_t cap = u32at(table + 0x2c);
    if (!count || !records || !map || !cap || count > 1000000 || cap > 4000000 || !hash)
        return -1;
    uint32_t start = hash % cap;
    uint32_t i = start;
    do
    {
        uint32_t h = u32at(map + 8ULL * i);
        if (h == hash)
        {
            uint32_t index = u32at(map + 8ULL * i + 4);
            if (index >= count)
                return -1;
            *record = records + (uint64_t)index * stride;
            return 1;
        }
        if (!h)
            return 0;
        i = i + 1 >= cap ? 0 : i + 1;
    } while (i != start);
    return 0;
}

static int bool_flag(uint64_t gd, uint32_t hash)
{
    uint64_t record;
    int found = map_find(gd + BOOL_TABLE, 0x18, hash, &record);
    if (found <= 0)
        return -1;
    return *(uint8_t *)guest(record + 0x16) ? 1 : 0;
}

static void put(char *out, const char *format, ...)
{
    va_list args;
    va_start(args, format);
    _vsnprintf_s(out, TEXT_MAX, _TRUNCATE, format, args);
    va_end(args);
}

static void copy_text(char *out, size_t size, const uint8_t *from, size_t most)
{
    size_t n = strnlen((const char *)from, most);
    if (n >= size)
        n = size - 1;
    memcpy(out, from, n);
    out[n] = 0;
}

static uint8_t *open_block(uint8_t *volatile *slot, volatile LONG64 *tried, const wchar_t *format, DWORD access, size_t size, const char *what)
{
    uint8_t *known = *slot;
    if (known)
        return known;
    ULONGLONG now = GetTickCount64();
    LONG64 last = *tried;
    if (last && now - (ULONGLONG)last < OPEN_EVERY_MS)
        return NULL;
    InterlockedExchange64(tried, (LONG64)now);
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, format, g_settings.standin_port);
    HANDLE mapping = OpenFileMappingW(access, FALSE, name);
    if (!mapping)
        return NULL;
    uint8_t *view = (uint8_t *)MapViewOfFile(mapping, access, 0, 0, size);
    CloseHandle(mapping);
    if (!view)
        return NULL;
    *slot = view;
    plog("tab: the companion's %s is open", what);
    return view;
}

static uint8_t *page_block(void)
{
    return open_block(&g_block, &g_block_tried, L"Local\\OcarinaNotes.Tab.%d", FILE_MAP_READ, PAGE_SIZE_BYTES, "page block");
}

static uint8_t *press_block(void)
{
    return open_block(&g_press, &g_press_tried, L"Local\\OcarinaNotes.TabPress.%d", FILE_MAP_READ | FILE_MAP_WRITE, PRESS_SIZE_BYTES, "press block");
}

static void drop_blocks(void)
{
    uint8_t *b = g_block;
    if (b)
    {
        g_block = NULL;
        InterlockedExchange64(&g_block_tried, 0);
        UnmapViewOfFile(b);
    }
    uint8_t *p = g_press;
    if (p)
    {
        g_press = NULL;
        InterlockedExchange64(&g_press_tried, 0);
        UnmapViewOfFile(p);
    }
}

static int block_copy(uint8_t *copy)
{
    uint8_t *b = page_block();
    if (!b)
        return 0;
    __try
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            LONG before = ReadAcquire((volatile const LONG *)(b + PB_SEQUENCE));
            if (before & 1)
            {
                Sleep(0);
                continue;
            }
            memcpy(copy, b, PAGE_SIZE_BYTES);
            MemoryBarrier();
            LONG after = ReadAcquire((volatile const LONG *)(b + PB_SEQUENCE));
            if (before == after)
                return 1;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        drop_blocks();
    }
    return 0;
}

static uint32_t block_u32(int offset)
{
    uint8_t *b = page_block();
    if (!b)
        return 0;
    __try
    {
        return (uint32_t)ReadAcquire((volatile const LONG *)(b + offset));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        drop_blocks();
        return 0;
    }
}

static int heartbeat_live(const uint8_t *copy)
{
    uint64_t beat;
    memcpy(&beat, copy + PB_HEARTBEAT, 8);
    FILETIME ft;
    GetSystemTimeAsFileTime(&ft);
    uint64_t now = ((uint64_t)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
    return beat && beat < now + LIVE_100NS && now < beat + LIVE_100NS;
}

static void press_signal(void)
{
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\OcarinaNotes.TabPressed.%d", g_settings.standin_port);
    HANDLE event = OpenEventW(EVENT_MODIFY_STATE, FALSE, name);
    if (!event)
        return;
    SetEvent(event);
    CloseHandle(event);
}

static void press_bump(int offset)
{
    uint8_t *p = press_block();
    if (!p)
        return;
    __try
    {
        InterlockedIncrement((volatile LONG *)(p + offset));
        *(volatile uint32_t *)(p + PR_SCREEN) = (uint32_t)g_screen_shown;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        drop_blocks();
        return;
    }
    press_signal();
}

static uint64_t pool_message(uint64_t pool, uint32_t *used, uint32_t size, const char *text, size_t n)
{
    uint32_t need = (uint32_t)((24 + n + 1 + 15) & ~15u);
    if (!pool || *used + need > size)
        return 0;
    uint64_t at = pool + *used;
    *used += need;
    uint8_t *host = (uint8_t *)guest(at);
    memcpy(host + 24, text, n);
    host[24 + n] = 0;
    *(uint64_t *)host = at + 24;
    *(uint32_t *)(host + 8) = (uint32_t)(n + 1);
    *(uint32_t *)(host + 12) = 0;
    *(int64_t *)(host + 16) = -1;
    written(host, 24 + n + 1);
    return at;
}

static uint64_t message(const char *text)
{
    size_t n = strlen(text);
    return pool_message(g_pool, &g_used, POOL_SIZE, text, n >= TEXT_MAX ? TEXT_MAX - 1 : n);
}

static uint64_t name(const char *text)
{
    uint64_t m = message(text);
    return m ? m + 24 : 0;
}

static uint64_t test_message(const char *text, size_t n)
{
    return pool_message(g_test_pool, &g_test_used, TEST_POOL, text, n);
}

static uint64_t test_name(const char *text)
{
    uint64_t m = test_message(text, strlen(text));
    return m ? m + 24 : 0;
}

static void save(uint64_t *kept, const uint64_t *regs)
{
    memcpy(kept, regs, REG_COUNT * sizeof *kept);
}

static void restore(uint64_t *regs, const uint64_t *kept)
{
    memcpy(regs, kept, REG_COUNT * sizeof *kept);
}

static uint64_t call(uint64_t *regs, void (*fn)(uint64_t *), uint64_t a0, uint64_t a1, uint64_t a2, uint64_t a3, uint64_t a4)
{
    regs[0] = a0;
    regs[1] = a1;
    regs[2] = a2;
    regs[3] = a3;
    regs[4] = a4;
    fn(regs);
    return regs[0];
}

static void place(uint64_t *regs, uint64_t pane, float x, float y)
{
    uint64_t *v = regs + REG_S0;
    memset(v, 0, 48);
    memcpy(v, &x, sizeof x);
    memcpy(v + 2, &y, sizeof y);
    regs[0] = pane;
    rt_pane_move(regs);
}

static int layout_known(uint64_t layout)
{
    uint64_t data = plausible(layout) ? peek64(layout + LAYOUT_DATA) : 0;
    if (!plausible(data))
        return 0;
    uint16_t count = *(uint16_t *)guest(data + DATA_COUNT);
    return count > 0 && count <= 1024;
}

static uint64_t pane_find(uint64_t *regs, uint64_t layout, const char *path, int *why, uint64_t *owner, uint64_t (*named)(const char *))
{
    const char *at = path;
    for (;;)
    {
        if (!layout_known(layout))
        {
            *why = at == path ? TEST_NO_PANE : TEST_WRONG_KIND;
            return 0;
        }
        const char *slash = strchr(at, '/');
        size_t n = slash ? (size_t)(slash - at) : strlen(at);
        char part[64];
        if (!n || n >= sizeof part)
        {
            *why = TEST_NO_PANE;
            return 0;
        }
        memcpy(part, at, n);
        part[n] = 0;
        uint64_t pn = named(part);
        if (!pn)
        {
            *why = TEST_FULL;
            return 0;
        }
        uint64_t record = call(regs, rt_pane_named, u64at(layout + LAYOUT_DATA), pn, 0, 0, 0);
        if (!plausible(record))
        {
            *why = TEST_NO_PANE;
            return 0;
        }
        if (!slash)
        {
            *owner = layout;
            return record;
        }
        uint64_t object = peek64(record + PANE_PART);
        if (!plausible(object))
        {
            *why = TEST_WRONG_KIND;
            return 0;
        }
        layout = object + PART_OWN_LAYOUT;
        at = slash + 1;
    }
}

static uint64_t pane_at(uint64_t *regs, uint64_t layout, const char *path, int *why, uint64_t *owner)
{
    return pane_find(regs, layout, path, why, owner, test_name);
}

static uint64_t page_pane(uint64_t *regs, const char *path, uint64_t *owner)
{
    int why = 0;
    uint64_t own = 0;
    uint64_t record = pane_find(regs, u64at(g_page + SCREEN_LAYOUT), path, &why, &own, name);
    if (owner)
        *owner = own;
    return record;
}

static int is_text(uint64_t record)
{
    return (u32at(record + PANE_FLAGS) & PANE_KIND_MASK) == PANE_KIND_TEXT;
}

static int is_picture(uint64_t record)
{
    return (u32at(record + PANE_FLAGS) & PANE_KIND_MASK) == PANE_KIND_PICTURE;
}

static int icon_file(int type, const char *file)
{
    size_t n = strlen(file);
    if (!n || n >= ICON_NAME_MAX)
        return 0;
    for (size_t i = 0; i < n; i++)
    {
        char c = file[i];
        if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'))
            return 0;
    }
    wchar_t exe[MAX_PATH];
    DWORD got = GetModuleFileNameW(NULL, exe, MAX_PATH);
    wchar_t *slash = got && got < MAX_PATH ? wcsrchr(exe, L'\\') : NULL;
    if (!slash)
        return 0;
    *slash = 0;
    wchar_t path[MAX_PATH];
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\romfs\\%s\\%S.bntx.zs", exe, ICON_FOLDERS[type], file);
    DWORD a = GetFileAttributesW(path);
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static uint64_t texture_entry(uint64_t pane)
{
    uint64_t object = peek64(pane + PANE_PART);
    uint64_t material = plausible(object) ? peek64(object + PICTURE_MATERIAL) : 0;
    uint64_t begin = plausible(material) ? peek64(material + MATERIAL_TEXTURES) : 0;
    uint64_t end = plausible(material) ? peek64(material + MATERIAL_TEXTURES_END) : 0;
    if (!plausible(begin) || end < begin + MATERIAL_ENTRY || (end - begin) % MATERIAL_ENTRY != 0)
        return 0;
    return begin;
}

static icon *icon_of(uint64_t pane)
{
    for (int i = 0; i < g_nicons; i++)
        if (g_icons[i].pane == pane)
        {
            uint64_t b = g_icons[i].binding;
            if (b ? peek64(b) == ICON_VTABLE && peek64(b + ICON_PANE) == pane : texture_entry(pane) == g_icons[i].entry)
                return &g_icons[i];
            g_icons[i] = g_icons[--g_nicons];
            return NULL;
        }
    return NULL;
}

static icon *icon_keep(uint64_t pane, uint64_t entry)
{
    if (g_nicons >= ICONS)
        return NULL;
    icon *ic = &g_icons[g_nicons++];
    memset(ic, 0, sizeof *ic);
    ic->pane = pane;
    ic->entry = entry;
    ic->type = -1;
    memcpy(ic->original, guest(entry), MATERIAL_ENTRY);
    return ic;
}

static void icon_state(const icon *ic, char *out)
{
    uint64_t binding = ic->binding, pane = ic->pane;
    if (!binding)
    {
        put(out, "copied; entry=%llx size=%ux%u texture=%llx original=%llx", ic->entry, *(uint16_t *)guest(ic->entry + ENTRY_WIDTH),
            *(uint16_t *)guest(ic->entry + ENTRY_HEIGHT), u64at(ic->entry + ENTRY_TEXTURE), *(const uint64_t *)(ic->original + ENTRY_TEXTURE));
        return;
    }
    put(out, "binding=%llx state=%u flags=%02x type=%u name=%s alpha=%g kept_alpha=%g entry=%llx size=%ux%u texture=%llx original=%llx", binding,
        u32at(binding + ICON_STATE), *(uint8_t *)guest(binding + ICON_FLAGS), u32at(binding + ICON_TYPE),
        plausible(peek64(binding + ICON_NAME)) ? (const char *)guest(u64at(binding + ICON_NAME)) : "-",
        *(float *)guest(pane + PANE_ALPHA), *(float *)guest(binding + ICON_ALPHA), ic->entry,
        *(uint16_t *)guest(ic->entry + ENTRY_WIDTH), *(uint16_t *)guest(ic->entry + ENTRY_HEIGHT), u64at(ic->entry + ENTRY_TEXTURE),
        *(const uint64_t *)(ic->original + ENTRY_TEXTURE));
}

static void icon_drop(uint64_t *regs, uint64_t pane)
{
    icon *ic = icon_of(pane);
    if (!ic)
        return;
    uint64_t binding = ic->binding;
    void *entry = guest(ic->entry);
    memcpy(entry, ic->original, MATERIAL_ENTRY);
    written(entry, MATERIAL_ENTRY);
    ic->type = -1;
    ic->name[0] = 0;
    if (!binding)
        return;
    call(regs, rt_icon_drop, binding, 0, 0, 0, 0);
    memcpy(entry, ic->original, MATERIAL_ENTRY);
    written(entry, MATERIAL_ENTRY);
    float alpha = *(float *)guest(binding + ICON_ALPHA);
    uint64_t *v = regs + REG_S0;
    memset(v, 0, 16);
    memcpy(v, &alpha, sizeof alpha);
    regs[0] = pane;
    rt_pane_alpha(regs);
}

static uint64_t screen_heap(uint64_t screen)
{
    for (uint64_t o = 0; o < HEAP_SCAN; o += 8)
    {
        uint64_t heap = peek64(screen + o);
        uint64_t parent = plausible(heap) ? peek64(heap + HEAP_PARENT) : 0;
        uint64_t named = plausible(parent) ? peek64(parent + HEAP_NAME) : 0;
        if (!plausible(named))
            continue;
        __try
        {
            if (strncmp((const char *)guest(named), SCREEN_HEAP, sizeof SCREEN_HEAP) == 0)
            {
                plog("tab: the page's heap is at %llx (screen + %llx), its parent %s", heap, o, SCREEN_HEAP);
                return heap;
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
        }
    }
    plog("tab: no heap whose parent is %s is found in the page's screen; pictures by name are left out", SCREEN_HEAP);
    return 0;
}

static int bind_icon(uint64_t *regs, uint64_t record, uint64_t owner, int type, const char *texture, const char *leaf, uint64_t (*named)(const char *), char *out)
{
    if (!is_picture(record))
        return TEST_WRONG_KIND;
    if (type < 0 || type >= ICON_TYPES)
        return TEST_WRONG_KIND;
    if (!icon_file(type, texture))
    {
        put(out, "no such texture in the install's romfs");
        return TEST_NO_PANE;
    }
    if (!g_icon_names)
        g_icon_names = rt_sys_alloc(0x10, 0x10);
    icon *ic = icon_of(record);
    if (!g_icon_names || (!ic && g_nicons >= ICONS))
    {
        put(out, "names=%llx icons=%d", g_icon_names, g_nicons);
        return TEST_FULL;
    }
    if (ic && ic->binding && ic->type == type && strcmp(ic->name, texture) == 0)
    {
        put(out, "kept");
        return TEST_OK;
    }
    uint64_t leaf_name = named(leaf);
    uint64_t texture_name = named(texture);
    if (!leaf_name || !texture_name)
    {
        put(out, "no room for the names");
        return TEST_FULL;
    }
    int made = 0;
    if (!ic || !ic->binding)
    {
        uint64_t entry = ic ? ic->entry : texture_entry(record);
        if (!entry)
        {
            put(out, "the picture's material holds no texture entry where one is known");
            return TEST_WRONG_KIND;
        }
        uint64_t heap = plausible(g_heap) ? peek64(g_heap + HEAP_PARENT) : 0;
        uint64_t heap_name = heap ? peek64(heap + HEAP_NAME) : 0;
        if (!plausible(heap_name) || strncmp((const char *)guest(heap_name), SCREEN_HEAP, sizeof SCREEN_HEAP) != 0)
        {
            put(out, "the page's heap is not known, or its parent is not %s", SCREEN_HEAP);
            return TEST_NOT_BUILT;
        }
        if (!ic && !(ic = icon_keep(record, entry)))
            return TEST_FULL;
        uint64_t object = call(regs, rt_game_new, ICON_SIZE, heap, 8, 0, 0);
        if (!plausible(object))
        {
            put(out, "the game's allocator answered %llx from the heap at %llx", object, heap);
            return TEST_FULL;
        }
        *(uint64_t *)guest(g_icon_names) = leaf_name;
        regs[5] = 0;
        regs[6] = ICON_NAME_MAX;
        regs[7] = 2;
        call(regs, rt_icon_make, object, owner, g_icon_names, heap, (uint64_t)type);
        if (peek64(object) != ICON_VTABLE || peek64(object + ICON_PANE) != record || !peek64(object + ICON_SLOT))
        {
            put(out, "the game's binding did not take the pane: vtable=%llx pane=%llx slot=%llx", peek64(object), peek64(object + ICON_PANE),
                peek64(object + ICON_SLOT));
            return TEST_WRONG_KIND;
        }
        ic->binding = object;
        made = 1;
    }
    *(uint32_t *)guest(ic->binding + ICON_TYPE) = (uint32_t)type;
    *(uint64_t *)guest(g_icon_names + 8) = texture_name;
    call(regs, rt_icon_name, ic->binding, g_icon_names + 8, 0, 0, 0);
    ic->type = type;
    strncpy_s(ic->name, sizeof ic->name, texture, _TRUNCATE);
    char state[TEXT_MAX];
    icon_state(ic, state);
    put(out, "%s; %s", made ? "made" : "reused", state);
    return TEST_OK;
}

static int copy_texture(uint64_t *regs, uint64_t record, uint64_t from, char *out)
{
    if (!is_picture(record) || !is_picture(from))
        return TEST_WRONG_KIND;
    icon *ic = icon_of(record);
    uint64_t src = texture_entry(from);
    uint64_t entry = ic ? ic->entry : texture_entry(record);
    if (!src || !entry)
    {
        put(out, "a picture's material holds no texture entry where one is known");
        return TEST_WRONG_KIND;
    }
    if (!ic && !(ic = icon_keep(record, entry)))
        return TEST_FULL;
    if (ic->binding && ic->name[0])
    {
        icon_drop(regs, record);
        call(regs, rt_pane_visible, record, 1, 0, 0, 0);
    }
    memcpy(guest(entry), guest(src), MATERIAL_ENTRY);
    written(guest(entry), MATERIAL_ENTRY);
    icon_state(ic, out);
    return TEST_OK;
}

static void guides(uint64_t *regs, uint64_t overlay, const char *label)
{
    int count = label && label[0] && g_guide_pane ? 2 : 1;
    call(regs, rt_guide_count, overlay, count, 0, 0, 0);
    if (count == 2)
    {
        call(regs, rt_guide, overlay, 0, GUIDE_A_BUTTON, GUIDE_SELECT_LABEL, 0);
        uint64_t m = message(label);
        if (m)
            call(regs, rt_set_text, u64at(overlay + SCREEN_LAYOUT), g_guide_pane, m, 1, 0);
    }
    call(regs, rt_guide, overlay, count - 1, GUIDE_BACK_BUTTON, GUIDE_BACK_LABEL, 0);
    g_guides_shown = 1;
    g_guides_label = count == 2;
}

static const uint8_t *op_entry(uint32_t index)
{
    return index < OPS_FIRST ? g_copy + PB_OP_AT + (size_t)index * OP_SIZE : g_copy + PB_OP_MORE + (size_t)(index - OPS_FIRST) * OP_SIZE;
}

static const uint8_t *focus_entry(int index)
{
    return g_copy + PB_FOCUS_AT + (size_t)index * FOCUS_SIZE;
}

static void indicator(uint64_t *regs, const char *text)
{
    uint64_t group = page_pane(regs, "N_IsOpen_01", NULL);
    uint64_t box = page_pane(regs, "Pa_Message_00", NULL);
    uint64_t base = page_pane(regs, "Pa_Message_00/P_MessageBase_00", NULL);
    uint64_t words = page_pane(regs, "Pa_Message_00/T_Message_00", NULL);
    if (!group || !box || !base || !words || !is_text(words))
    {
        if (InterlockedExchange(&g_told, 1) == 0)
            plog("tab: the page's message part is not the one known; the indicator is left out");
        return;
    }
    call(regs, rt_pane_visible, group, 1, 0, 0, 0);
    call(regs, rt_pane_visible, base, 0, 0, 0, 0);
    place(regs, box, INDICATOR_X, INDICATOR_Y);
    uint64_t m = message(text);
    if (m)
        call(regs, rt_pane_text, words, m, 0, 0, 0);
}

static void focus_ring(uint64_t *regs)
{
    if (!g_ring_pane)
        return;
    const uint8_t *f = g_live && g_focus_index >= 0 ? focus_entry(g_focus_index) : NULL;
    if (f && (*(const uint32_t *)f & FOCUS_RINGED))
    {
        float x, y;
        memcpy(&x, f + FOCUS_RING, 4);
        memcpy(&y, f + FOCUS_RING + 4, 4);
        place(regs, g_ring_pane, x, y);
        call(regs, rt_pane_visible, g_ring_pane, 1, 0, 0, 0);
    }
    else
        call(regs, rt_pane_visible, g_ring_pane, 0, 0, 0, 0);
}

static void focus_words(uint64_t *regs)
{
    const char *label = "";
    focus_ring(regs);
    if (g_live && g_focus_index >= 0)
    {
        const uint8_t *f = focus_entry(g_focus_index);
        char title[FOCUS_TITLE_MAX], line[FOCUS_LINE_MAX];
        copy_text(title, sizeof title, f + FOCUS_TITLE, FOCUS_TITLE_MAX);
        copy_text(line, sizeof line, f + FOCUS_LINE, FOCUS_LINE_MAX);
        g_used = g_mark;
        uint64_t m;
        if (title[0] && g_title_pane && (m = message(title)) != 0)
            call(regs, rt_pane_text, g_title_pane, m, 0, 0, 0);
        if (line[0] && g_line_pane && (m = message(line)) != 0)
            call(regs, rt_pane_text, g_line_pane, m, 0, 0, 0);
        if (*(const uint32_t *)f & FOCUS_ACTS)
            label = (const char *)(f + FOCUS_LABEL);
    }
    if (g_four && g_overlay && !g_test_guides && category() == TAB_CATEGORY && u32at(g_overlay + OVERLAY_PRESET) <= 1)
    {
        char held[FOCUS_LABEL_MAX];
        copy_text(held, sizeof held, (const uint8_t *)label, FOCUS_LABEL_MAX);
        guides(regs, g_overlay, held);
    }
}

static void set_alpha(uint64_t *regs, uint64_t pane, float alpha)
{
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    uint64_t *v = regs + REG_S0;
    memset(v, 0, 16);
    memcpy(v, &alpha, sizeof alpha);
    regs[0] = pane;
    rt_pane_alpha(regs);
    restore(regs, kept);
}

static void set_scale(uint64_t *regs, uint64_t pane, float sx, float sy)
{
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    uint64_t *v = regs + REG_S0;
    memset(v, 0, 48);
    memcpy(v, &sx, sizeof sx);
    memcpy(v + 2, &sy, sizeof sy);
    regs[0] = pane;
    rt_pane_scale(regs);
    restore(regs, kept);
}

static void set_turn(uint64_t *regs, uint64_t pane, float turn)
{
    float *at = (float *)guest(pane + PANE_TURN);
    if (*at == turn)
        return;
    *at = turn;
    written(at, sizeof *at);
    float x = *(float *)guest(pane + PANE_X);
    float y = *(float *)guest(pane + PANE_Y);
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    place(regs, pane, x + 1.0f, y);
    place(regs, pane, x, y);
    restore(regs, kept);
}

static void hide_shown(uint64_t *regs)
{
    for (int i = 0; i < g_nshown; i++)
        call(regs, rt_pane_visible, g_shown[i], 0, 0, 0, 0);
    g_nshown = 0;
}

static void apply_op(uint64_t *regs, const uint8_t *op, int *failed)
{
    char path[OP_PATH_MAX], text[OP_TEXT_MAX];
    copy_text(path, sizeof path, op + OP_PATH, OP_PATH_MAX);
    uint16_t length = *(const uint16_t *)(op + 2);
    if (length >= OP_TEXT_MAX)
        length = OP_TEXT_MAX - 1;
    memcpy(text, op + OP_TEXT, length);
    text[length] = 0;
    float x, y;
    memcpy(&x, op + 4, 4);
    memcpy(&y, op + 8, 4);
    uint64_t owner = 0;
    uint64_t record = page_pane(regs, path, &owner);
    if (!record)
    {
        (*failed)++;
        return;
    }
    char out[TEXT_MAX];
    switch (op[0])
    {
    case OP_TEXT_KIND:
    {
        if (!is_text(record))
        {
            (*failed)++;
            return;
        }
        uint64_t m = pool_message(g_pool, &g_used, POOL_SIZE, text, length);
        if (m)
            call(regs, rt_pane_text, record, m, 0, 0, 0);
        return;
    }
    case OP_SHOW:
        call(regs, rt_pane_visible, record, 1, 0, 0, 0);
        if (g_nshown < SHOWN_MOST)
            g_shown[g_nshown++] = record;
        return;
    case OP_HIDE:
        call(regs, rt_pane_visible, record, 0, 0, 0, 0);
        return;
    case OP_ICON:
    {
        const char *slash = strrchr(path, '/');
        if (!text[0])
            icon_drop(regs, record);
        else if (bind_icon(regs, record, owner, op[1], text, slash ? slash + 1 : path, name, out) != TEST_OK)
        {
            (*failed)++;
            plog("tab: the picture %s did not take %s: %s", path, text, out);
        }
        return;
    }
    case OP_COPY:
    {
        uint64_t from = page_pane(regs, text, NULL);
        if (!from || copy_texture(regs, record, from, out) != TEST_OK)
            (*failed)++;
        return;
    }
    case OP_ALPHA:
        set_alpha(regs, record, x);
        return;
    case OP_PLACE:
        place(regs, record, x, y);
        return;
    case OP_SCALE:
        set_scale(regs, record, x, y);
        return;
    case OP_TURN:
        set_turn(regs, record, x);
        return;
    default:
        (*failed)++;
        return;
    }
}

static void apply(uint64_t *regs, int opening)
{
    if (!block_copy(g_copy))
    {
        g_have_copy = 0;
        g_live = 0;
    }
    else
    {
        g_have_copy = 1;
        g_live = heartbeat_live(g_copy);
        if (!g_live)
            drop_blocks();
    }
    g_used = 0;
    g_applied_tick = GetTickCount64();
    if (!g_live)
    {
        hide_shown(regs);
        g_screen_shown = 0;
        g_nfocus = 0;
        g_focus_index = -1;
        if (g_ring_pane)
            call(regs, rt_pane_visible, g_ring_pane, 0, 0, 0, 0);
        g_title_pane = g_line_pane = g_ring_pane = 0;
        indicator(regs, "Ocarina Notes is not running");
        g_mark = g_used;
        if (opening)
            plog("tab: the page opens with the companion not running; it shows no screen");
        return;
    }
    uint32_t content, screen, nops, nfocus;
    memcpy(&content, g_copy + PB_CONTENT, 4);
    memcpy(&screen, g_copy + PB_SCREEN, 4);
    memcpy(&nops, g_copy + PB_OPS, 4);
    memcpy(&nfocus, g_copy + PB_FOCUS, 4);
    if (nops > OPS_MOST)
        nops = OPS_MOST;
    if (nfocus > FOCUS_MOST)
        nfocus = FOCUS_MOST;
    hide_shown(regs);
    int failed = 0;
    for (uint32_t i = 0; i < nops; i++)
        apply_op(regs, op_entry(i), &failed);
    char indicator_text[PB_INDICATOR_MAX];
    copy_text(indicator_text, sizeof indicator_text, g_copy + PB_INDICATOR, PB_INDICATOR_MAX);
    indicator(regs, indicator_text);
    char title[PB_PATH_MAX], line[PB_PATH_MAX];
    copy_text(title, sizeof title, g_copy + PB_TITLE, PB_PATH_MAX);
    copy_text(line, sizeof line, g_copy + PB_LINE, PB_PATH_MAX);
    g_title_pane = title[0] ? page_pane(regs, title, NULL) : 0;
    g_line_pane = line[0] ? page_pane(regs, line, NULL) : 0;
    char ring[PB_RING_MAX];
    copy_text(ring, sizeof ring, g_copy + PB_RING, PB_RING_MAX);
    g_ring_pane = ring[0] ? page_pane(regs, ring, NULL) : 0;
    g_nfocus = (int)nfocus;
    for (int i = 0; i < g_nfocus; i++)
    {
        char path[FOCUS_PATH_MAX];
        copy_text(path, sizeof path, focus_entry(i) + FOCUS_PATH, FOCUS_PATH_MAX);
        g_focus_records[i] = path[0] ? page_pane(regs, path, NULL) : 0;
    }
    g_mark = g_used;
    g_focus_index = -1;
    for (int i = 0; i < g_nfocus; i++)
        if (g_focused && g_focus_records[i] && peek64(g_focused + PART_PANE) == g_focus_records[i])
            g_focus_index = i;
    g_applied = content;
    g_screen_shown = (int)screen;
    focus_words(regs);
    if (opening || failed)
        plog("tab: the page %s screen %lu, content %lu: %lu writes, %d of them not placed, %d focus parts", opening ? "opens on" : "rewrites", screen, content, nops,
            failed, g_nfocus);
}

static void tab_press(void)
{
    if (!g_open || !g_live)
        return;
    if (g_wait_until)
    {
        plog("tab: a press while the last waits for its answer is dropped");
        return;
    }
    if (g_focus_index < 0)
    {
        plog("tab: a press on no part the companion named (%s)", g_focus_path[0] ? g_focus_path : "nothing");
        return;
    }
    uint8_t *p = press_block();
    if (!p)
    {
        plog("tab: a press, but the companion's press block is not open");
        return;
    }
    g_wait_from = block_u32(PB_ANSWERED);
    __try
    {
        memset(p + PR_PATH, 0, PR_PATH_MAX);
        memcpy(p + PR_PATH, g_focus_path, strnlen(g_focus_path, PR_PATH_MAX - 1));
        *(volatile uint32_t *)(p + PR_CONTENT) = g_applied;
        *(volatile uint32_t *)(p + PR_SCREEN) = (uint32_t)g_screen_shown;
        MemoryBarrier();
        InterlockedIncrement((volatile LONG *)(p + PR_NUMBER));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        drop_blocks();
        return;
    }
    g_presses++;
    copy_text(g_last_press, sizeof g_last_press, (const uint8_t *)g_focus_path, FOCUS_PATH_MAX);
    g_wait_until = GetTickCount64() + ANSWER_WAIT_MS;
    press_signal();
    plog("tab: A on %s is passed to the companion (content %lu)", g_focus_path, g_applied);
}

static uint64_t focused_node(void)
{
    uint64_t head = g_page + SCREEN_FOCUS_LIST;
    uint64_t entry = peek64(head);
    for (int n = 0; n < NODES_MOST && plausible(entry) && entry != head; n++)
    {
        if ((uint32_t)peek64(entry + NODE_FLAGS) & NODE_FOCUSED)
            return entry;
        entry = peek64(entry);
    }
    return 0;
}

static void follow_focus(uint64_t *regs)
{
    uint64_t node = focused_node();
    uint64_t part = node ? peek64(node - NODE_PART) : 0;
    int decided = node && ((uint32_t)peek64(node + NODE_STATE) & 0xffff) == NODE_DECIDED;
    if (part != g_focused)
    {
        g_focused = part;
        g_decided = decided;
        uint64_t record = plausible(part) ? peek64(part + PART_PANE) : 0;
        if (record && peek64(record + PANE_PART) != part - PART_OWN_LAYOUT)
            record = 0;
        int index = -1;
        for (int i = 0; i < g_nfocus; i++)
            if (record && g_focus_records[i] == record)
                index = i;
        g_focus_index = index;
        if (index >= 0)
            copy_text(g_focus_path, sizeof g_focus_path, focus_entry(index) + FOCUS_PATH, FOCUS_PATH_MAX);
        else
            put(g_focus_path, record ? "?" : "");
        plog("tab: the focus moves to %s (part %llx, pane %llx)", g_focus_path[0] ? g_focus_path : "nothing", part, record);
        focus_words(regs);
        return;
    }
    if (decided && !g_decided)
        tab_press();
    g_decided = decided;
}

static uint8_t *test_block(void)
{
    uint8_t *known = g_test;
    if (known || !g_settings.test_controls)
        return known;
    ULONGLONG now = GetTickCount64();
    if (g_test_tried && now - g_test_tried < TEST_OPEN_EVERY_MS)
        return NULL;
    g_test_tried = now;
    HANDLE mapping = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, L"Local\\OcarinaNotes.TestTab");
    if (!mapping)
        return NULL;
    uint8_t *view = (uint8_t *)MapViewOfFile(mapping, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, TEST_SIZE);
    if (!view)
    {
        CloseHandle(mapping);
        return NULL;
    }
    InterlockedExchange((volatile LONG *)(view + TEST_OPENED), 1);
    g_test = view;
    plog("test: the page's command channel is open");
    return view;
}

static uint32_t test_pending(const uint8_t *b)
{
    uint32_t number = (uint32_t)ReadAcquire((volatile const LONG *)(b + TEST_NUMBER));
    uint32_t done = (uint32_t)ReadAcquire((volatile const LONG *)(b + TEST_DONE));
    return number != done ? number : 0;
}

static void test_answer(uint8_t *b, uint32_t number, int result, const char *text)
{
    size_t n = strlen(text);
    if (n >= TEST_ANSWER_MAX)
        n = TEST_ANSWER_MAX - 1;
    memcpy(b + TEST_ANSWER, text, n);
    b[TEST_ANSWER + n] = 0;
    *(volatile int32_t *)(b + TEST_RESULT) = result;
    MemoryBarrier();
    WriteRelease((volatile LONG *)(b + TEST_DONE), (LONG)number);
}

static uint64_t root_layout(int root)
{
    if (root == 0)
        return g_page ? u64at(g_page + SCREEN_LAYOUT) : 0;
    if (root == ROOT_OVERLAY)
        return g_four && g_overlay ? u64at(g_overlay + SCREEN_LAYOUT) : 0;
    return 0;
}

static int journal(int command, int root, uint64_t pane)
{
    if (g_changes >= TEST_JOURNAL)
        return 0;
    change *c = &g_journal[g_changes++];
    memset(c, 0, sizeof *c);
    c->command = command;
    c->root = root;
    c->pane = pane;
    if (pane)
    {
        c->visible = u32at(pane + PANE_FLAGS) & 1;
        c->x = *(float *)guest(pane + PANE_X);
        c->y = *(float *)guest(pane + PANE_Y);
        c->alpha = *(float *)guest(pane + PANE_ALPHA);
        c->sx = *(float *)guest(pane + PANE_SCALE);
        c->sy = *(float *)guest(pane + PANE_SCALE + 4);
        c->turn = *(float *)guest(pane + PANE_TURN);
    }
    return 1;
}

static int undo_one(uint64_t *regs, const change *c, int on_page)
{
    switch (c->command)
    {
    case CMD_SHOW:
    case CMD_HIDE:
        call(regs, rt_pane_visible, c->pane, c->visible, 0, 0, 0);
        return 0;
    case CMD_MOVE:
        place(regs, c->pane, c->x, c->y);
        return 0;
    case CMD_ALPHA:
        set_alpha(regs, c->pane, c->alpha);
        return 0;
    case CMD_SCALE:
        set_scale(regs, c->pane, c->sx, c->sy);
        return 0;
    case CMD_TURN:
        set_turn(regs, c->pane, c->turn);
        return 0;
    case CMD_ICON:
        icon_drop(regs, c->pane);
        return on_page;
    case CMD_GUIDES:
        g_test_guides = 0;
        return on_page;
    default:
        return on_page;
    }
}

static int reset_changes(uint64_t *regs, int on_page)
{
    int undone = g_changes;
    int rewrite = 0;
    while (g_changes > 0)
        rewrite |= undo_one(regs, &g_journal[--g_changes], on_page);
    g_test_guides = 0;
    g_test_used = 0;
    if (rewrite && g_page)
        apply(regs, 0);
    return undone;
}

static int test_guides(uint64_t *regs, const char *spec, char *out)
{
    int button[5], label[5], count = 0;
    const char *text[5];
    size_t length[5];
    const char *at = spec;
    while (*at && count < 5)
    {
        const char *end = strchr(at, '\n');
        size_t n = end ? (size_t)(end - at) : strlen(at);
        char line[160];
        if (n >= sizeof line)
            return TEST_WRONG_KIND;
        memcpy(line, at, n);
        line[n] = 0;
        int consumed = 0;
        if (sscanf_s(line, "%d,%d%n", &button[count], &label[count], &consumed) < 2)
            return TEST_WRONG_KIND;
        if (button[count] < 0 || button[count] > GUIDE_BUTTONS || label[count] < 0 || label[count] > GUIDE_LABELS)
            return TEST_WRONG_KIND;
        text[count] = line[consumed] == ',' ? at + consumed + 1 : NULL;
        length[count] = text[count] ? n - (size_t)consumed - 1 : 0;
        count++;
        at = end ? end + 1 : at + n;
    }
    if (!count || !g_four || !g_overlay)
        return count ? TEST_NO_PANE : TEST_WRONG_KIND;
    uint64_t overlay = g_overlay;
    uint64_t layout = u64at(overlay + SCREEN_LAYOUT);
    uint64_t panes[5] = { 0 }, messages[5] = { 0 };
    for (int g = 0; g < count; g++)
    {
        if (!text[g])
            continue;
        char pane[32];
        _snprintf_s(pane, sizeof pane, _TRUNCATE, "Pa_Guide_%02d/T_Guide_00", g);
        panes[g] = test_name(pane);
        messages[g] = test_message(text[g], length[g]);
        if (!panes[g] || !messages[g])
            return TEST_FULL;
    }
    if (!journal(CMD_GUIDES, ROOT_OVERLAY, 0))
        return TEST_FULL;
    g_test_guides = 1;
    call(regs, rt_guide_count, overlay, count, 0, 0, 0);
    for (int g = 0; g < count; g++)
    {
        call(regs, rt_guide, overlay, g, button[g], label[g], 0);
        if (messages[g])
            call(regs, rt_set_text, layout, panes[g], messages[g], 1, 0);
    }
    put(out, "%d guides", count);
    return TEST_OK;
}

static int test_icon(uint64_t *regs, int root, const char *path, uint64_t record, uint64_t owner, int type, int source_root, const char *texture, char *out)
{
    if (!is_picture(record))
        return TEST_WRONG_KIND;
    icon *ic = icon_of(record);
    if (!texture[0])
    {
        if (!ic)
            return TEST_NO_PANE;
        icon_state(ic, out);
        return TEST_OK;
    }
    if (g_changes >= TEST_JOURNAL)
        return TEST_FULL;
    if (type == -1)
    {
        uint64_t layout = root_layout(source_root);
        int why = TEST_NO_PANE;
        uint64_t from_owner = 0;
        uint64_t from = layout ? pane_at(regs, layout, texture, &why, &from_owner) : 0;
        if (!from)
            return why;
        journal(CMD_ICON, root, record);
        return copy_texture(regs, record, from, out);
    }
    const char *slash = strrchr(path, '/');
    journal(CMD_ICON, root, record);
    return bind_icon(regs, record, owner, type, texture, slash ? slash + 1 : path, test_name, out);
}

static int test_run(uint64_t *regs, const uint8_t *b, char *out, const char **what)
{
    uint32_t command = *(const uint32_t *)(b + TEST_COMMAND);
    int root = *(const int32_t *)(b + TEST_ROOT);
    float f[4];
    int32_t n[4];
    memcpy(f, b + TEST_FLOATS, sizeof f);
    memcpy(n, b + TEST_INTS, sizeof n);
    char path[TEST_PATH_MAX];
    memcpy(path, b + TEST_PATH, TEST_PATH_MAX);
    path[TEST_PATH_MAX - 1] = 0;
    char text[TEST_TEXT_MAX + 1];
    uint32_t length = *(const uint32_t *)(b + TEST_TEXT_LENGTH);
    memcpy(text, b + TEST_TEXT, TEST_TEXT_MAX);
    text[TEST_TEXT_MAX] = 0;
    if (length == 0 || length >= TEST_TEXT_MAX)
        length = (uint32_t)strnlen(text, TEST_TEXT_MAX - 1);
    text[length] = 0;
    static const char *const NAMES[] = { "?", "text", "show", "hide", "move", "frame", "guides", "probe", "icon", "undo", "reset", "state", "alpha", "scale", "turn" };
    *what = command < sizeof NAMES / sizeof NAMES[0] ? NAMES[command] : "?";
    out[0] = 0;
    if (!g_changes)
        g_test_used = 0;

    if (command == CMD_UNDO)
    {
        if (!g_changes)
        {
            put(out, "nothing to undo");
            return TEST_OK;
        }
        if (undo_one(regs, &g_journal[--g_changes], 1))
            apply(regs, 0);
        if (!g_changes)
            g_test_used = 0;
        put(out, "%d changes left", g_changes);
        return TEST_OK;
    }
    if (command == CMD_RESET)
    {
        put(out, "%d changes undone", reset_changes(regs, 1));
        return TEST_OK;
    }
    if (command == CMD_STATE)
    {
        put(out, "screen=%d content=%lu live=%d focus=%s presses=%lu last=%s waiting=%d guides=%d changes=%d openings=%lu", g_screen_shown, g_applied, g_live,
            g_focus_path[0] ? g_focus_path : "-", g_presses, g_last_press[0] ? g_last_press : "-", g_wait_until ? 1 : 0, g_guides_label, g_changes, g_openings);
        return TEST_OK;
    }
    if (command == CMD_FRAME)
        return TEST_NO_PANE;
    if (command == CMD_GUIDES)
        return test_guides(regs, text, out);
    if ((command < CMD_TEXT || command > CMD_ICON) && command != CMD_ALPHA && command != CMD_SCALE && command != CMD_TURN)
        return TEST_UNKNOWN;

    uint64_t layout = root_layout(root);
    if (!layout)
        return TEST_NO_PANE;
    int why = TEST_NO_PANE;
    uint64_t owner = 0;
    uint64_t record = pane_at(regs, layout, path, &why, &owner);
    if (!record)
        return why;
    if (command == CMD_ICON)
        return test_icon(regs, root, path, record, owner, n[0], n[1], text, out);
    uint32_t flags = u32at(record + PANE_FLAGS);
    if (command == CMD_PROBE)
    {
        put(out, "record=%llx object=%llx flags=%08x kind=%s visible=%u x=%g y=%g\nbytes=", record, peek64(record + PANE_PART), flags,
            is_text(record) ? "text" : "other", flags & 1, *(float *)guest(record + PANE_X), *(float *)guest(record + PANE_Y));
        const uint8_t *bytes = (const uint8_t *)guest(record);
        size_t at = strlen(out);
        for (int i = 0; i < PANE_SIZE && at + 3 < TEST_ANSWER_MAX; i++, at += 2)
            _snprintf_s(out + at, TEST_ANSWER_MAX - at, _TRUNCATE, "%02x", bytes[i]);
        return TEST_OK;
    }
    if (command == CMD_TEXT)
    {
        if (!is_text(record) || (root == ROOT_OVERLAY && strncmp(path, "Pa_Guide_", 9) != 0))
            return TEST_WRONG_KIND;
        uint64_t m = test_message(text, length);
        if (!m)
            return TEST_FULL;
        if (!journal(CMD_TEXT, root, 0))
            return TEST_FULL;
        call(regs, rt_pane_text, record, m, 0, 0, 0);
        put(out, "%u bytes", length);
        return TEST_OK;
    }
    if (!journal((int)command, root, record))
        return TEST_FULL;
    if (command == CMD_MOVE)
    {
        place(regs, record, f[0], f[1]);
        put(out, "moved from %g, %g", g_journal[g_changes - 1].x, g_journal[g_changes - 1].y);
        return TEST_OK;
    }
    if (command == CMD_ALPHA)
    {
        set_alpha(regs, record, f[0]);
        put(out, "alpha was %g", g_journal[g_changes - 1].alpha);
        return TEST_OK;
    }
    if (command == CMD_SCALE)
    {
        set_scale(regs, record, f[0], f[1]);
        put(out, "scale was %g, %g", g_journal[g_changes - 1].sx, g_journal[g_changes - 1].sy);
        return TEST_OK;
    }
    if (command == CMD_TURN)
    {
        set_turn(regs, record, f[0]);
        put(out, "turn was %g", g_journal[g_changes - 1].turn);
        return TEST_OK;
    }
    call(regs, rt_pane_visible, record, command == CMD_SHOW ? 1 : 0, 0, 0, 0);
    put(out, "was %s", flags & 1 ? "shown" : "hidden");
    return TEST_OK;
}

static void test_serve(uint64_t *regs)
{
    uint8_t *b = test_block();
    uint32_t number = b ? test_pending(b) : 0;
    if (!number)
        return;
    if (category() != TAB_CATEGORY || !g_open)
    {
        test_answer(b, number, TEST_OFF_PAGE, "the page is not showing");
        plog("test: command %lu refused: the page is not showing", number);
        return;
    }
    if (!g_test_pool)
        g_test_pool = rt_sys_alloc(TEST_POOL, 0x10);
    static char out[TEST_ANSWER_MAX];
    const char *what = "?";
    int result = TEST_FAULTED;
    __try
    {
        result = test_run(regs, b, out, &what);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        result = TEST_FAULTED;
        put(out, "faulted");
    }
    char path[TEST_PATH_MAX];
    memcpy(path, b + TEST_PATH, TEST_PATH_MAX);
    path[TEST_PATH_MAX - 1] = 0;
    int quiet = strcmp(what, "probe") == 0 || strcmp(what, "state") == 0;
    plog("test: %s root %d %s: %d%s%s%s%s", what, *(const int32_t *)(b + TEST_ROOT), path[0] ? path : "-", result,
        result == TEST_FAULTED ? " faulted" : "", result == TEST_FULL ? " (the journal or the test pool is full; send reset)" : "",
        quiet || !out[0] ? "" : ", ", quiet ? "" : out);
    test_answer(b, number, result, out);
}

static void test_reset_off_page(uint64_t *regs, const char *why)
{
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    EnterCriticalSection(&g_writing);
    int undone = 0;
    __try
    {
        undone = reset_changes(regs, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_changes = 0;
        g_test_guides = 0;
        plog("test: undoing the changes faulted");
    }
    LeaveCriticalSection(&g_writing);
    restore(regs, kept);
    if (undone)
        plog("test: reset, %d changes undone: %s", undone, why);
}

static void test_idle(void)
{
    uint8_t *b = test_block();
    if (!b || !test_pending(b) || GetTickCount64() - g_page_tick < TEST_IDLE_MS)
        return;
    EnterCriticalSection(&g_writing);
    uint32_t number = test_pending(b);
    if (number && GetTickCount64() - g_page_tick >= TEST_IDLE_MS)
    {
        test_answer(b, number, TEST_OFF_PAGE, "the page is not showing");
        plog("test: command %lu refused: the page is not showing", number);
    }
    LeaveCriticalSection(&g_writing);
}

static void page_opens(uint64_t *regs)
{
    if (!g_pool)
        g_pool = rt_sys_alloc(POOL_SIZE, 0x10);
    if (!g_heap)
        g_heap = screen_heap(g_page);
    if (g_changes || g_test_guides)
        test_reset_off_page(regs, "the page opens again");
    g_open = 1;
    g_openings++;
    g_focused = 0;
    g_focus_index = -1;
    g_focus_path[0] = 0;
    g_wait_until = 0;
    g_decided = 0;
    apply(regs, 1);
    g_reapply = 1;
    press_bump(PR_OPENING);
}

static void page_closes(const char *why)
{
    g_open = 0;
    g_wait_until = 0;
    press_bump(PR_CLOSING);
    plog("tab: the page closes (%s)", why);
}

static void page_forget(void)
{
    if (g_open)
        page_closes("a save's load made its screen again");
    g_heap = 0;
    g_nshown = 0;
    g_nicons = 0;
    g_nfocus = 0;
    g_focus_index = -1;
    g_focused = 0;
    g_focus_path[0] = 0;
    g_title_pane = g_line_pane = g_ring_pane = 0;
    g_changes = 0;
    g_decided = 0;
}

static void page_frame(uint64_t *regs)
{
    ULONGLONG now = GetTickCount64();
    if (!g_open)
    {
        if (category() != TAB_CATEGORY)
            return;
        page_opens(regs);
    }
    if (g_wait_until)
    {
        uint32_t answered = block_u32(PB_ANSWERED);
        if (answered != g_wait_from || now > g_wait_until)
        {
            if (answered == g_wait_from)
                plog("tab: the companion did not answer the press within %d ms", ANSWER_WAIT_MS);
            g_wait_until = 0;
        }
    }
    uint32_t content = block_u32(PB_CONTENT);
    int stale = g_have_copy && g_live && !heartbeat_live(g_copy) && now - g_applied_tick > OPEN_EVERY_MS;
    if ((content != g_applied || stale || g_reapply || (!g_live && now - g_applied_tick > OPEN_EVERY_MS)) && now - g_applied_tick >= APPLY_EVERY_MS)
    {
        g_reapply = 0;
        apply(regs, 0);
    }
    follow_focus(regs);
    if (g_settings.test_controls && !g_wait_until)
        test_serve(regs);
}

static uint64_t slot_pane(uint64_t slot)
{
    uint64_t part = slot ? u64at(slot + SLOT_LAYOUT) : 0;
    uint64_t pane = part ? u64at(part + PART_PANE) : 0;
    return pane && u64at(pane + PANE_PART) == part - 0x10 ? pane : 0;
}

static uint64_t g_fourth;
static uint64_t g_buttons[2];

static void move(uint64_t *regs, uint64_t pane, float x)
{
    place(regs, pane, x, *(float *)guest(pane + PANE_Y));
}

static uint64_t button(uint64_t fourth, int side)
{
    uint64_t pane = fourth + (uint64_t)(2 + side) * PANE_SIZE;
    float x = *(float *)guest(pane + PANE_X);
    float y = *(float *)guest(pane + PANE_Y);
    return y == BUTTON_Y && (x == GAME_BUTTON_X[side] || x == BUTTON_X[side]) ? pane : 0;
}

static void place_slots(uint64_t *regs, uint64_t slots)
{
    for (int i = 0; i < 4; i++)
    {
        uint64_t pane = slot_pane(u64at(slots + 8ULL * i));
        if (!pane)
            continue;
        move(regs, pane, FOUR_TABS_X[i]);
        if (i < 3)
            continue;
        call(regs, rt_pane_visible, pane, 1, 0, 0, 0);
        g_fourth = pane;
        for (int side = 0; side < 2; side++)
            if ((g_buttons[side] = button(pane, side)) != 0)
                move(regs, g_buttons[side], BUTTON_X[side]);
    }
}

static void unplace_slots(uint64_t *regs)
{
    if (!g_fourth)
        return;
    move(regs, g_fourth, GAME_FOURTH_X);
    for (int side = 0; side < 2; side++)
        if (g_buttons[side])
            move(regs, g_buttons[side], GAME_BUTTON_X[side]);
    g_fourth = 0;
}

static int slots_placed(uint64_t slots)
{
    for (int i = 0; i < 4; i++)
    {
        uint64_t pane = slot_pane(u64at(slots + 8ULL * i));
        if (!pane)
            continue;
        if (*(float *)guest(pane + PANE_X) != FOUR_TABS_X[i] || (i == 3 && !(u32at(pane + PANE_FLAGS) & 1)))
            return 0;
    }
    for (int side = 0; side < 2; side++)
        if (g_buttons[side] && *(float *)guest(g_buttons[side] + PANE_X) != BUTTON_X[side])
            return 0;
    return 1;
}

static void page_step(uint64_t *regs, uint64_t screen)
{
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    EnterCriticalSection(&g_writing);
    __try
    {
        if (screen == g_page)
        {
            g_page_tick = GetTickCount64();
            page_frame(regs);
        }
        else if (g_open && GetTickCount64() - g_page_tick > PAGE_GAP_MS)
            page_closes(category() == TAB_CATEGORY ? "its screen stopped" : "the menu left the page");
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        plog("tab: the page's step faulted; the page is left as the layout draws it for this session");
        g_page = 0;
        g_open = 0;
    }
    LeaveCriticalSection(&g_writing);
    restore(regs, kept);
}

void h_tab_screen(uint64_t *regs, hook *h)
{
    uint64_t screen = regs[0];
    h->original(regs);
    if (g_settings.test_controls)
        test_idle();
    if (screen && screen != g_page && named_page(screen))
    {
        EnterCriticalSection(&g_writing);
        if (g_page)
            page_forget();
        g_page = screen;
        LeaveCriticalSection(&g_writing);
        plog("tab: the page's screen is %llx, known by its row's name", screen);
    }
    if (g_page)
        page_step(regs, screen);
    if (g_overlay && screen == g_overlay)
        g_menu_tick = GetTickCount64();
    if (!g_four || screen != g_overlay)
        return;
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    __try
    {
        uint64_t slots = u64at(screen + OVERLAY_SLOTS);
        if (slots && u32at(screen + OVERLAY_SLOT_COUNT) >= 4 && !slots_placed(slots))
            place_slots(regs, slots);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_four = 0;
        plog("tab: placing the header's slots faulted; the header is left as the game draws it");
    }
    restore(regs, kept);
}

static int minus_preset(uint32_t preset)
{
    switch (preset)
    {
    case 4:
    case 5:
    case 7:
    case 8:
    case 9:
    case 12:
    case 13:
    case 14:
    case 15:
        return 0;
    default:
        return 1;
    }
}

void h_tab_header(uint64_t *regs, hook *h)
{
    uint64_t overlay = regs[0];
    h->original(regs);
    if (g_changes || g_test_guides)
    {
        if (category() != TAB_CATEGORY)
            test_reset_off_page(regs, "the menu left the page");
        else
            g_test_guides = 0;
    }
    uint64_t kept[REG_COUNT];
    save(kept, regs);
    g_four = 0;
    g_guides_shown = 0;
    EnterCriticalSection(&g_writing);
    __try
    {
        uint64_t gd = u64at(GAMEDATA_POINTER);
        if (g_mod_on && overlay && gd && bool_flag(gd, OPENED_FLAG) == 1 && minus_preset(u32at(overlay + OVERLAY_PRESET))
            && u32at(overlay + OVERLAY_SLOT_COUNT) >= 4)
        {
            uint64_t slots = u64at(overlay + OVERLAY_SLOTS);
            uint64_t slot = slots ? u64at(slots + 24) : 0;
            if (slot)
            {
                if (!g_label)
                {
                    uint64_t pool = rt_sys_alloc(0x100, 0x10);
                    uint32_t used = 0;
                    if (pool)
                    {
                        uint64_t m = pool_message(pool, &used, 0x100, "Ocarina Notes", 13);
                        uint64_t pane = pool_message(pool, &used, 0x100, "T_Text_00", 9);
                        uint64_t guide = pool_message(pool, &used, 0x100, "Pa_Guide_00/T_Guide_00", 22);
                        if (m && pane && guide)
                        {
                            g_label = m;
                            g_label_pane = pane + 24;
                            g_guide_pane = guide + 24;
                        }
                    }
                }
                int here = category() == TAB_CATEGORY;
                call(regs, rt_slot_label, slot, MAP_CATEGORY, 1, 0, 0);
                if (g_label)
                    call(regs, rt_set_text, u64at(slot + SLOT_LAYOUT), g_label_pane, g_label, 1, 0);
                call(regs, rt_slot_show, slot, 0, 0, 0, 0);
                if (here)
                    for (int i = 0; i < 3; i++)
                        if (u64at(slots + 8ULL * i))
                            call(regs, rt_slot_focus, u64at(slots + 8ULL * i), 0, 1, 0, 0);
                call(regs, rt_slot_focus, slot, here ? 1 : 0, here ? 0 : 1, 0, 0);
                g_overlay = overlay;
                g_four = 1;
                if (here && u32at(overlay + OVERLAY_PRESET) <= 1 && g_pool)
                {
                    g_used = g_mark;
                    focus_words(regs);
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_four = 0;
        plog("tab: the header's fourth slot could not be set");
    }
    LeaveCriticalSection(&g_writing);
    if (!g_four)
    {
        __try
        {
            unplace_slots(regs);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            g_fourth = 0;
        }
    }
    restore(regs, kept);
}

void tab_start(void)
{
    InitializeCriticalSection(&g_writing);
}

int tab_menu_open(void)
{
    ULONGLONG now = GetTickCount64();
    ULONGLONG menu = g_menu_tick, page = g_page_tick;
    return (menu && now - menu < MENU_QUIET_MS) || (page && now - page < MENU_QUIET_MS);
}

void tab_folder(int placed)
{
    wchar_t exe[MAX_PATH];
    DWORD n = GetModuleFileNameW(NULL, exe, MAX_PATH);
    if (n == 0 || n >= MAX_PATH)
        return;
    wchar_t *slash = wcsrchr(exe, L'\\');
    if (!slash || _wcsicmp(slash + 1, L"Triforce.exe") != 0)
        return;
    *slash = 0;
    wchar_t on[MAX_PATH], off[MAX_PATH];
    _snwprintf_s(on, MAX_PATH, _TRUNCATE, L"%s\\mods\\OcarinaNotes", exe);
    _snwprintf_s(off, MAX_PATH, _TRUNCATE, L"%s\\mods\\_OcarinaNotes", exe);
    DWORD a_on = GetFileAttributesW(on), a_off = GetFileAttributesW(off);
    int has_on = a_on != INVALID_FILE_ATTRIBUTES && (a_on & FILE_ATTRIBUTE_DIRECTORY);
    int has_off = a_off != INVALID_FILE_ATTRIBUTES && (a_off & FILE_ATTRIBUTE_DIRECTORY);
    g_mod_on = placed && (has_on || has_off);
    if (!placed && has_on && !has_off)
    {
        if (MoveFileW(on, off))
            plog("tab: the pause tab's hooks are not placed, so mods\\OcarinaNotes is renamed mods\\_OcarinaNotes and the menu is the game's for this start");
        else
            plog("tab: the pause tab's hooks are not placed, and mods\\OcarinaNotes could not be renamed (%lu)", GetLastError());
    }
    else if (placed && has_off && !has_on)
    {
        if (MoveFileW(off, on))
            plog("tab: the pause tab's hooks are placed, so mods\\_OcarinaNotes is renamed back to mods\\OcarinaNotes");
        else
        {
            g_mod_on = 0;
            plog("tab: mods\\_OcarinaNotes could not be renamed back (%lu)", GetLastError());
        }
    }
    if (placed)
        plog(g_mod_on ? "tab: the pause tab's mod is in place" : "tab: the pause tab's hooks are placed, but no mods\\OcarinaNotes is in place; the header stays the game's");
}
