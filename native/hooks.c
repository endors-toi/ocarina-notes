#include <stdio.h>
#include <string.h>
#include "hooks.h"

int (*rt_vcore_away)(void);
void (*rt_vcore_back)(void);
void (*rt_mark_written)(void *host, size_t len);
uint64_t (*rt_sys_alloc)(uint64_t size, uint64_t align);

#define I(name, fn) { "imp_" name, fn, KIND_IMPORT, 0 }
#define IU(name, fn) { "imp_" name, fn, KIND_IMPORT, 1 }
#define F(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0 }
#define FU(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 1 }
#define IH(name, fn) { "imp_" name, fn, KIND_HOST, 0 }
#define IHO(name, fn) { "imp_" name, fn, KIND_HOST, 0, .through = 1, .optional = 1, .group = GROUP_SAVES }
#define H(name) { name, NULL, KIND_HELPER, 0 }
#define FT(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0, .through = 1 }
#define FTO(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0, .through = 1, .optional = 1, .group = GROUP_PHOTO }
#define FR(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0, .repair = 1 }
#define FTR(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0, .through = 1, .repair = 1 }
#define NR(name, fn, pass) { name, NULL, KIND_NATIVE, 0, .native = (const void *)(fn), .through = pass, .optional = 1, .triforce = 1, .group = GROUP_READER }
#define HR(name) { name, NULL, KIND_HELPER, 0, .optional = 1, .triforce = 1, .group = GROUP_READER }
#define TB(addr, fn) { "f_" addr, fn, KIND_FUNCTION, 0, .through = 1, .optional = 1, .triforce = 1, .group = GROUP_TAB }
#define HT(addr) { "f_" addr, NULL, KIND_HELPER, 0, .optional = 1, .triforce = 1, .group = GROUP_TAB }

static hook g_hooks[] = {
    I("_ZN2nn4nifm10InitializeEv", h_ok),
    I("_ZN2nn4nifm27SubmitNetworkRequestAndWaitEv", h_nifm_submit),
    I("_ZN2nn4nifm20CancelNetworkRequestEv", h_ok),
    I("_ZN2nn4nifm18IsNetworkAvailableEv", h_true),
    I("_ZN2nn4nifm31HandleNetworkRequestErrorResultEv", h_ok),
    I("_ZN2nn4nifm22GetCurrentProxySettingEPNS0_12ProxySettingE", h_ok),
    I("_ZN2nn6socket10InitializeERKNS0_6ConfigE", h_sock_init),
    I("_ZN2nn6socket8FinalizeEv", h_ok),
    I("_ZN2nn6socket13IsInitializedEv", h_true),
    I("_ZN2nn6socket7EventFdEmNS0_12EventFdFlagsE", h_eventfd),
    I("_ZN2nn6socket11EventFdReadEiPm", h_eventfd_read),
    I("_ZN2nn6socket12EventFdWriteEim", h_eventfd_write),
    I("_ZN2nn6socket10SetSockOptEiNS0_5LevelENS0_6OptionEPKvj", h_setsockopt),
    I("_ZN2nn6socket5CloseEi", h_close),
    IU("_ZN2nn6socket6SelectEiPNS0_5FdSetES2_S2_PNS0_7TimeValE", h_ok),
    I("_ZN2nn6socket12GetLastErrorEv", h_get_errno),
    I("_ZN2nn3ssl10InitializeEv", h_ok),
    I("_ZN2nn3ssl8FinalizeEv", h_ok),
    I("_ZN2nn7account37LoadNetworkServiceAccountIdTokenCacheEPmPcmRKNS0_10UserHandleE", h_account_token),

    F("85122490", h_socket),
    F("851224c0", h_close),
    F("85122410", h_connect),
    F("85122480", h_shutdown),
    F("85122400", h_bind),
    F("85122450", h_listen),
    F("851223f0", h_accept),
    F("851224e0", h_poll),
    F("851223d0", h_send),
    F("851223b0", h_recv),
    FU("85122670", h_sendmsg),
    FU("85122660", h_recvmsg),
    F("851224f0", h_fcntl),
    F("85122460", h_setsockopt),
    F("85122440", h_getsockopt),
    F("85122430", h_getsockname),
    F("85122420", h_getpeername),
    F("85122640", h_get_errno),
    F("85122650", h_set_errno),
    F("851226e0", h_getaddrinfo),
    FU("851226f0", h_getaddrinfo),
    F("85122780", h_freeaddrinfo),
    F("851227b0", h_ok),
    F("851227e0", h_ok),
    F("855352b0", h_resolve_ex),
    F("855684c0", h_trust_size),
    F("85568320", h_trust_certs),

    F("8556b010", h_ssl_ctx_ctor),
    F("8556b020", h_ssl_ctx_dtor),
    F("8556b030", h_ssl_ctx_create),
    F("8556b170", h_ssl_ctx_destroy),
    F("8556b3e0", h_ssl_fail),
    F("8556b490", h_ssl_fail),
    F("8556b7e0", h_ssl_fail),
    F("85567b60", h_ok),
    F("85567ba0", h_ok),
    F("85567c10", h_ssl_ctx_destroy),
    F("85567c70", h_ssl_ctx_id),
    F("85567cb0", h_ssl_conn_create),
    F("85567d00", h_ssl_conn_destroy),
    F("85567d60", h_ssl_set_socket),
    F("85567d90", h_ssl_set_host),
    F("85567dc0", h_ssl_set_verify),
    F("85567df0", h_ssl_fail),
    F("85567e20", h_ssl_set_io_mode),
    F("85567e50", h_ssl_set_cache),
    F("85567f70", h_ssl_handshake),
    F("85567fd0", h_ssl_fail),
    F("855680a0", h_ssl_read),
    F("855680d0", h_ssl_write),
    F("85568100", h_ssl_pending),
    F("85568130", h_ssl_peek),
    F("85568190", h_ssl_verify_error),
    F("855681f0", h_ssl_conn_id),
    F("85568220", h_ssl_set_option),
    F("85568280", h_ssl_set_alpn),
    F("855682b0", h_ssl_get_alpn),

    IH("_ZN2nn7account36EnsureNetworkServiceAccountAvailableERKNS0_10UserHandleE", h_account_ensure),
    IH("_ZN2nn7account26GetNetworkServiceAccountIdEPNS0_23NetworkServiceAccountIdERKNS0_10UserHandleE", h_account_id),
    IH("_ZN2nn7account44EnsureNetworkServiceAccountIdTokenCacheAsyncEPNS0_12AsyncContextERKNS0_10UserHandleE", h_account_token_async),
    F("8514d0b0", h_async_get_event),
    F("8514d190", h_async_result),
    F("8514d170", h_async_done),

    F("85577390", h_clock_init),
    F("855773d0", h_clock_start),
    F("855773e0", h_clock_result),

    F("85058170", h_random),
    F("85578490", h_clock_now),

    FR("824f43dc", h_curl_setopt),
    FTR("824d5de0", h_curl_base64url_encode),
    FTR("824c4704", h_curl_format_int),
    FTR("824ea5d8", h_curl_release),
    FTR("824c686c", h_curl_multi_init),
    FTR("824c7a9c", h_curl_multi_wait),

    FTO("832518e0", h_photo_update),

    IHO("_ZN2nn2fs8OpenFileEPNS0_10FileHandleEPKci", h_save_open),

    NR("rx_option", h_rx_option, 1),
    NR("rx_option_set", h_rx_option_set, 0),
    HR("vk"),

    TB("80a89220", h_tab_header),
    { "gameplay_hud_update_game", h_tab_screen, KIND_FUNCTION, 0, .through = 1, .optional = 1, .triforce = 1, .group = GROUP_TAB },
    HT("80a87d30"),
    HT("802f2d90"),
    HT("80a8ab50"),
    HT("80228350"),
    HT("802ecf60"),
    HT("8022a3e0"),
    HT("8022aea0"),
    HT("80a88f60"),
    HT("80a8acb0"),
    HT("80459520"),
    HT("8045e300"),
    HT("8005ebe0"),
    HT("80a574d0"),
    HT("80a93920"),
    HT("83be60b0"),
    HT("802f8ac0"),
    HT("80b49b20"),
    HT("85754bf0"),

    H("hos_guest_base"),
    H("f_85055cf0"),
    H("hos_vcore_away"),
    H("hos_vcore_back"),
    H("hos_mark_written"),
    H("hos_sys_alloc"),
    H("a64_unimplemented"),
    H("imp__ZN2nn2os17CreateSystemEventEPNS0_15SystemEventTypeENS0_14EventClearModeEb"),
    H("imp__ZN2nn2os17SignalSystemEventEPNS0_15SystemEventTypeE"),
    H("f_824c2200"),
    H("f_824f4380"),
    H("f_824e60f0"),
};

#define HOOK_COUNT (sizeof g_hooks / sizeof g_hooks[0])
#define PATCH_SIZE 14
#define THUNK_SIZE 32
#define TRAMPOLINE_SIZE 64
#define NEAR_JUMP 6
#define REACH 0x7F000000ULL

static int g_tab_placed;

int hooks_tab_placed(void)
{
    return g_tab_placed;
}

static hook *helper(const char *name)
{
    for (size_t i = 0; i < HOOK_COUNT; i++)
        if (g_hooks[i].kind == KIND_HELPER && strcmp(g_hooks[i].name, name) == 0)
            return &g_hooks[i];
    return NULL;
}

static void dispatch(uint64_t *regs, hook *h)
{
    if (h->unverified && InterlockedExchange(&h->seen, 1) == 0)
        plog("first call of unverified %s: x0=%llx x1=%llx x2=%llx x3=%llx x4=%llx x5=%llx",
            h->name, regs[0], regs[1], regs[2], regs[3], regs[4], regs[5]);
    h->fn(regs, h);
}

void written(void *host, size_t len)
{
    if (host && len)
        rt_mark_written(host, len);
}

void guest_errno_set(uint64_t *regs, int value)
{
    int *slot = (int *)guest(regs[REG_TPIDRRO] ? regs[REG_TPIDRRO] + ERRNO_OFFSET : 0);
    if (!slot)
        return;
    *slot = value;
    written(slot, sizeof *slot);
}

int guest_errno_get(uint64_t *regs)
{
    int *slot = (int *)guest(regs[REG_TPIDRRO] ? regs[REG_TPIDRRO] + ERRNO_OFFSET : 0);
    return slot ? *slot : 0;
}

static const IMAGE_RUNTIME_FUNCTION_ENTRY *pdata_containing(const uint8_t *base, uint32_t rva)
{
    const IMAGE_NT_HEADERS64 *nt = (const IMAGE_NT_HEADERS64 *)(base + ((const IMAGE_DOS_HEADER *)base)->e_lfanew);
    const IMAGE_DATA_DIRECTORY *dir = &nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_EXCEPTION];
    const IMAGE_RUNTIME_FUNCTION_ENTRY *table = (const IMAGE_RUNTIME_FUNCTION_ENTRY *)(base + dir->VirtualAddress);
    size_t lo = 0, hi = dir->Size / sizeof *table;
    while (lo < hi)
    {
        size_t mid = (lo + hi) / 2;
        if (table[mid].BeginAddress <= rva)
            lo = mid + 1;
        else
            hi = mid;
    }
    if (lo == 0 || rva >= table[lo - 1].EndAddress)
        return NULL;
    return &table[lo - 1];
}

static int short_jump(const uint8_t *p)
{
    return (p[0] & 0xF0) == 0x70;
}

static int instruction_length(const uint8_t *p, int *relative)
{
    *relative = 0;
    if (short_jump(p))
        return 2;
    int n = 0;
    int wide = 0;
    if ((p[n] & 0xF0) == 0x40)
        wide = p[n++] & 8;
    uint8_t op = p[n++];
    if (op >= 0x50 && op <= 0x5F)
        return n;
    if (op >= 0xB8 && op <= 0xBF)
        return n + (wide ? 8 : 4);
    int immediate;
    switch (op)
    {
    case 0x01:
    case 0x03:
    case 0x29:
    case 0x2B:
    case 0x31:
    case 0x33:
    case 0x39:
    case 0x3B:
    case 0x85:
    case 0x89:
    case 0x8B:
    case 0x8D:
        immediate = 0;
        break;
    case 0x83:
        immediate = 1;
        break;
    case 0x81:
    case 0xC7:
        immediate = 4;
        break;
    default:
        return 0;
    }
    uint8_t modrm = p[n++];
    if (op == 0xC7 && (modrm >> 3 & 7) != 0)
        return 0;
    int mod = modrm >> 6;
    int rm = modrm & 7;
    if (mod != 3)
    {
        if (rm == 4)
        {
            uint8_t sib = p[n++];
            if (mod == 0 && (sib & 7) == 5)
                n += 4;
        }
        else if (mod == 0 && rm == 5)
        {
            *relative = n;
            n += 4;
        }
        if (mod == 1)
            n += 1;
        else if (mod == 2)
            n += 4;
    }
    return n + immediate;
}

static uint32_t movable_prologue(const uint8_t *code)
{
    uint32_t n = 0;
    uint32_t grown = 0;
    int relative;
    while (n < PATCH_SIZE)
    {
        int length = instruction_length(code + n, &relative);
        if (!length)
            return 0;
        grown += short_jump(code + n) ? NEAR_JUMP : (uint32_t)length;
        n += (uint32_t)length;
    }
    if (grown > TRAMPOLINE_SIZE - PATCH_SIZE)
        return 0;
    for (uint32_t at = 0; at < n; at += (uint32_t)instruction_length(code + at, &relative))
    {
        int64_t target = (int64_t)at + 2 + (int8_t)code[at + 1];
        if (short_jump(code + at) && target >= 0 && target < n)
            return 0;
    }
    return n;
}

static int near_displacement(uint8_t *at, const uint8_t *target, const uint8_t *next)
{
    int64_t reach = (int64_t)(target - next);
    int32_t displacement = (int32_t)reach;
    memcpy(at, &displacement, sizeof displacement);
    return reach == displacement;
}

static uint32_t move_prologue(uint8_t *to, const uint8_t *code, uint32_t moved)
{
    uint32_t out = 0;
    for (uint32_t n = 0; n < moved;)
    {
        int relative;
        int length = instruction_length(code + n, &relative);
        const uint8_t *next = code + n + length;
        if (short_jump(code + n))
        {
            to[out] = 0x0F;
            to[out + 1] = (uint8_t)(code[n] + 0x10);
            if (!near_displacement(to + out + 2, next + (int8_t)code[n + 1], to + out + NEAR_JUMP))
                return 0;
            out += NEAR_JUMP;
        }
        else
        {
            memcpy(to + out, code + n, (size_t)length);
            if (relative)
            {
                int32_t displacement;
                memcpy(&displacement, code + n + relative, sizeof displacement);
                if (!near_displacement(to + out + relative, next + displacement, to + out + length))
                    return 0;
            }
            out += (uint32_t)length;
        }
        n += (uint32_t)length;
    }
    return out;
}

static uint8_t *allocate_near(const uint8_t *base, size_t size)
{
    const IMAGE_NT_HEADERS64 *nt = (const IMAGE_NT_HEADERS64 *)(base + ((const IMAGE_DOS_HEADER *)base)->e_lfanew);
    uint64_t end = (uint64_t)base + nt->OptionalHeader.SizeOfImage;
    uint64_t limit = (uint64_t)base + REACH;
    SYSTEM_INFO system;
    GetSystemInfo(&system);
    uint64_t grain = system.dwAllocationGranularity;
    MEMORY_BASIC_INFORMATION found;
    for (uint64_t at = end; at < limit && VirtualQuery((const void *)at, &found, sizeof found); at = (uint64_t)found.BaseAddress + found.RegionSize)
    {
        uint64_t start = ((uint64_t)found.BaseAddress + grain - 1) & ~(grain - 1);
        if (found.State != MEM_FREE || start + size > (uint64_t)found.BaseAddress + found.RegionSize || start + size > limit)
            continue;
        uint8_t *memory = (uint8_t *)VirtualAlloc((void *)start, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (memory)
            return memory;
    }
    return (uint8_t *)VirtualAlloc(NULL, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
}

static int check(const uint8_t *base, hook *h, uint32_t unimplemented)
{
    if (!h->found)
    {
        plog("check failed: %s is missing", h->name);
        return 0;
    }
    if (h->duplicate)
    {
        plog("check failed: %s is defined more than once", h->name);
        return 0;
    }
    const uint8_t *code = base + h->rva;
    if (h->kind == KIND_IMPORT)
    {
        int shape = code[0] == 0x48 && code[1] == 0x8D && code[2] == 0x15
            && code[7] == 0x4C && code[8] == 0x8D && code[9] == 0x05 && code[14] == 0xE9;
        if (shape)
        {
            int32_t rel = *(const int32_t *)(code + 15);
            shape = (uint32_t)((int64_t)h->rva + 19 + rel) == unimplemented;
            for (int i = 19; shape && i < 32; i++)
                shape = code[i] == 0xCC;
        }
        if (!shape)
        {
            plog("check failed: %s is not an unimplemented-import stub", h->name);
            return 0;
        }
    }
    else if (h->kind == KIND_FUNCTION || h->kind == KIND_HOST || h->kind == KIND_NATIVE)
    {
        if ((h->type >> 4) != 2)
        {
            plog("check failed: %s is not a function symbol", h->name);
            return 0;
        }
        const IMAGE_RUNTIME_FUNCTION_ENTRY *fn = pdata_containing(base, h->rva);
        if (fn && fn->BeginAddress != h->rva)
        {
            plog("check failed: %s lies inside another function", h->name);
            return 0;
        }
        uint32_t extent = h->extent;
        if (fn && (extent == 0 || fn->EndAddress - fn->BeginAddress < extent))
            extent = fn->EndAddress - fn->BeginAddress;
        if (extent < PATCH_SIZE)
        {
            plog("check failed: %s is shorter than the patch (%lu bytes)", h->name, extent);
            return 0;
        }
        if (h->through)
        {
            h->moved = movable_prologue(code);
            if (!h->moved)
            {
                plog("check failed: %s begins with an instruction the trampoline cannot move", h->name);
                return 0;
            }
            if (h->moved > extent)
            {
                plog("check failed: %s is shorter than its moved prologue (%lu bytes)", h->name, h->moved);
                return 0;
            }
        }
    }
    return 1;
}

static int write_code(uint8_t *target, const uint8_t *bytes)
{
    DWORD old;
    if (!VirtualProtect(target, PATCH_SIZE, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    memcpy(target, bytes, PATCH_SIZE);
    VirtualProtect(target, PATCH_SIZE, old, &old);
    FlushInstructionCache(GetCurrentProcess(), target, PATCH_SIZE);
    return 1;
}

static int patch(uint8_t *target, const uint8_t *thunk)
{
    uint8_t jump[PATCH_SIZE] = { 0xFF, 0x25, 0, 0, 0, 0 };
    *(uint64_t *)(jump + 6) = (uint64_t)thunk;
    return write_code(target, jump);
}

static int patched(const hook *h)
{
    return h->kind != KIND_HELPER && !h->skipped;
}

static const wchar_t *g_runtime;
static int g_triforce;
static const char *g_left_out[GROUPS];

static void leave_out(int group, const char *entry)
{
    for (size_t j = 0; j < HOOK_COUNT; j++)
        if (g_hooks[j].group == group)
            g_hooks[j].skipped = 1;
    if (!g_left_out[group])
        g_left_out[group] = entry;
}

static int shaped(const uint8_t *code, const uint8_t *pattern, const uint8_t *mask, size_t n)
{
    for (size_t i = 0; i < n; i++)
        if ((code[i] & mask[i]) != (pattern[i] & mask[i]))
            return 0;
    return 1;
}

static int guest_base_holds(const uint8_t *base)
{
    uint8_t pattern[11] = { 0x48, 0xB8 };
    static const uint8_t mask[11] = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
    uint64_t value = GUEST_BASE;
    memcpy(pattern + 2, &value, sizeof value);
    pattern[10] = 0xC3;
    return shaped(base + helper("hos_guest_base")->rva, pattern, mask, sizeof pattern);
}

static int register_file_holds(const uint8_t *base)
{
    uint8_t pattern[] = {
        0x48, 0x8B, 0x81, 0, 0, 0, 0,
        0x48, 0x89, 0x41, 8 * 8,
        0x48, 0xB8, 0, 0, 0, 0, 0, 0, 0, 0,
        0x48, 0x8B, 0x04, 0x10,
        0x48, 0x89, 0x01,
        0xC3,
    };
    static const uint8_t mask[] = {
        0xFB, 0xFF, 0xC7, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFB, 0xFF, 0xC7, 0xFF,
        0xFE, 0xF8, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
        0xF8, 0xFF, 0xC7, 0x00,
        0xFB, 0xFF, 0xC7,
        0xFF,
    };
    uint32_t tpidrro = REG_TPIDRRO * 8;
    uint64_t slot = GUEST_BASE + TP_SLOT;
    memcpy(pattern + 3, &tpidrro, sizeof tpidrro);
    memcpy(pattern + 13, &slot, sizeof slot);
    return shaped(base + helper("f_85055cf0")->rva, pattern, mask, sizeof pattern);
}

static int float_register_holds(const uint8_t *base)
{
    uint8_t pattern[] = {
        0xC5, 0xF8, 0x57, 0xC0,
        0xB8, 0xFF, 0xFF, 0xFF, 0x7F,
        0x23, 0x81, 0, 0, 0, 0,
        0xC5, 0xF8, 0x11, 0x81, 0, 0, 0, 0,
        0x89, 0x81, 0, 0, 0, 0,
        0xC3,
    };
    static const uint8_t mask[] = {
        0xFF, 0x07, 0xFF, 0xC0,
        0xF8, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xC7, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0x07, 0xFF, 0xC7, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF, 0xC7, 0xFF, 0xFF, 0xFF, 0xFF,
        0xFF,
    };
    uint32_t s0 = REG_S0 * 8;
    memcpy(pattern + 11, &s0, sizeof s0);
    memcpy(pattern + 19, &s0, sizeof s0);
    memcpy(pattern + 25, &s0, sizeof s0);
    return shaped(base + helper("f_85754bf0")->rva, pattern, mask, sizeof pattern);
}

static int reader_slot_holds(const uint8_t *base, const hook *set, const hook *vk)
{
    uint8_t pattern[] = {
        0x48, 0x8B, 0x05, 0, 0, 0, 0,
        0x48, 0x85, 0xC0,
        0x74, 0,
        0x48, 0x8B, 0x80, 0, 0, 0, 0,
    };
    static const uint8_t mask[] = {
        0xFB, 0xFF, 0xC7, 0, 0, 0, 0,
        0xFF, 0xFF, 0xC0,
        0xFF, 0,
        0xFB, 0xFF, 0xC0, 0xFF, 0xFF, 0xFF, 0xFF,
    };
    uint32_t slot = VK_SET_OPTION;
    memcpy(pattern + 15, &slot, sizeof slot);
    const uint8_t *code = base + set->rva;
    if (!shaped(code, pattern, mask, sizeof pattern))
        return 0;
    int32_t rel;
    memcpy(&rel, code + 3, sizeof rel);
    return (uint32_t)((int64_t)set->rva + 7 + rel) == vk->rva;
}

static hook *entry(const char *name)
{
    for (size_t i = 0; i < HOOK_COUNT; i++)
        if (g_hooks[i].name && strcmp(g_hooks[i].name, name) == 0)
            return &g_hooks[i];
    return NULL;
}

static int port_holds(const uint8_t *base)
{
    if (!guest_base_holds(base))
    {
        plog("standing down: GUEST_BASE does not hold on this port");
        return 0;
    }
    if (!register_file_holds(base))
    {
        plog("standing down: REG_TPIDRRO does not hold on this port");
        return 0;
    }
    hook *fabs = helper("f_85754bf0");
    if (fabs && !fabs->skipped && !float_register_holds(base))
    {
        leave_out(GROUP_TAB, "REG_S0");
        plog("REG_S0 does not hold on this port; the pause tab is left out, and the others are installed without it");
    }
    hook *set = entry("rx_option_set");
    hook *vk = helper("vk");
    if (set && vk && !set->skipped && !vk->skipped && !reader_slot_holds(base, set, vk))
    {
        leave_out(GROUP_READER, "VK_SET_OPTION");
        plog("VK_SET_OPTION does not hold on this port; the card reader is left out, and the others are installed without it");
    }
    return 1;
}

static void runtime_version(const wchar_t *runtime, char *out, size_t size)
{
    out[0] = 0;
    const wchar_t *slash = wcsrchr(runtime, L'\\');
    if (!slash)
        return;
    const wchar_t *exe = slash + 1;
    const wchar_t *dot = wcsrchr(exe, L'.');
    int stem = (int)(dot ? dot - exe : (ptrdiff_t)wcslen(exe));
    if (stem > 5 && _wcsnicmp(exe + stem - 5, L"-game", 5) == 0)
        stem -= 5;
    if (stem == 9 && _wcsnicmp(exe, L"HeyListen", 9) == 0)
    {
        exe = L"hookshot";
        stem = 8;
    }
    wchar_t dir[MAX_PATH];
    if (wcsncpy_s(dir, MAX_PATH, runtime, (size_t)(slash - runtime)) != 0)
        return;
    for (int up = 0; up < 2; up++)
    {
        wchar_t file[MAX_PATH];
        if (swprintf_s(file, MAX_PATH, L"%s\\%.*s_version.txt", dir, stem, exe) < 0)
            return;
        HANDLE h = CreateFileW(file, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
        if (h != INVALID_HANDLE_VALUE)
        {
            char text[1024];
            DWORD got = 0;
            if (!ReadFile(h, text, sizeof text - 1, &got, NULL))
                got = 0;
            CloseHandle(h);
            text[got] = 0;
            for (const char *line = text; line && *line; line = strchr(line, '\n') ? strchr(line, '\n') + 1 : NULL)
            {
                if (strncmp(line, "version=", 8) != 0)
                    continue;
                size_t n = strcspn(line + 8, "\r\n");
                if (n >= size)
                    n = size - 1;
                memcpy(out, line + 8, n);
                out[n] = 0;
                return;
            }
            return;
        }
        wchar_t *parent = wcsrchr(dir, L'\\');
        if (!parent)
            return;
        *parent = 0;
    }
}

void hooks_report(int installed)
{
    static const char *const names[GROUPS] = { "core", "reader", "tab", "photo", "saves" };
    static const int order[] = { GROUP_PHOTO, GROUP_SAVES, GROUP_READER, GROUP_TAB };
    if (g_runtime)
    {
        char version[64];
        runtime_version(g_runtime, version, sizeof version);
        const wchar_t *slash = wcsrchr(g_runtime, L'\\');
        plog("groups of %ls %s", slash ? slash + 1 : g_runtime, version[0] ? version : "(no version file)");
    }
    plog("group core: %s", installed ? "installed" : "standing down");
    for (size_t k = 0; k < sizeof order / sizeof order[0]; k++)
    {
        int g = order[k];
        if (g != GROUP_PHOTO && g != GROUP_SAVES && g_runtime && !g_triforce)
            plog("group %s: not this port", names[g]);
        else if (!installed)
            plog("group %s: standing down", names[g]);
        else if (g_left_out[g])
            plog("group %s: left out (%s)", names[g], g_left_out[g]);
        else
            plog("group %s: installed", names[g]);
    }
}

int hooks_prepare(const wchar_t *path, const uint8_t *base)
{
    g_runtime = path;
    g_triforce = runtime_is_triforce(path);
    if (!guest_known_game(path))
        return 0;
    if (!coff_resolve(path, g_hooks, HOOK_COUNT))
    {
        plog("standing down: symbol table unreadable");
        return 0;
    }

    size_t resolved = 0;
    for (size_t i = 0; i < HOOK_COUNT; i++)
        resolved += g_hooks[i].found;
    plog("resolved %zu of %zu symbols", resolved, HOOK_COUNT);

    if (g_triforce)
    {
        int repairs = 0;
        for (size_t i = 0; i < HOOK_COUNT; i++)
            if (g_hooks[i].repair)
            {
                g_hooks[i].skipped = 1;
                repairs++;
            }
        plog("this port compiles libcurl's entries and option dispatcher itself; its %d repairs are left out", repairs);
        if (!g_settings.tab)
        {
            leave_out(GROUP_TAB, "tab=0");
            plog("the pause tab is not offered (tab=0); its hooks are left out, and the others are installed without them");
        }
    }
    else
    {
        for (size_t i = 0; i < HOOK_COUNT; i++)
            if (g_hooks[i].triforce)
                g_hooks[i].skipped = 1;
        plog("Triforce's own groups, the amiibo reader and the pause tab, are left out; this runtime is not Triforce");
    }

    hook *unimplemented = helper("a64_unimplemented");
    uint32_t unimplemented_rva = unimplemented && unimplemented->found ? unimplemented->rva : 0;
    int failures = 0;
    for (size_t i = 0; i < HOOK_COUNT; i++)
    {
        if (g_hooks[i].skipped)
            continue;
        if (check(base, &g_hooks[i], unimplemented_rva))
            continue;
        if (g_hooks[i].optional && g_hooks[i].group)
        {
            leave_out(g_hooks[i].group, g_hooks[i].name);
            plog("%s is left out, and with it the rest of its group; the others are installed without them", g_hooks[i].name);
            continue;
        }
        failures++;
    }
    if (failures)
    {
        plog("standing down: %d checks failed, no hooks installed", failures);
        return 0;
    }
    return port_holds(base);
}

static int install(void)
{
    static wchar_t path[32768];
    DWORD n = GetModuleFileNameW(NULL, path, 32768);
    if (n == 0 || n >= 32768)
    {
        plog("standing down: cannot read the runtime's path");
        return 0;
    }
    uint8_t *base = (uint8_t *)GetModuleHandleW(NULL);
    if (!hooks_prepare(path, base))
        return 0;

    rt_vcore_away = (int (*)(void))(base + helper("hos_vcore_away")->rva);
    rt_vcore_back = (void (*)(void))(base + helper("hos_vcore_back")->rva);
    rt_mark_written = (void (*)(void *, size_t))(base + helper("hos_mark_written")->rva);
    rt_sys_alloc = (uint64_t (*)(uint64_t, uint64_t))(base + helper("hos_sys_alloc")->rva);
    rt_create_system_event = (void (*)(uint64_t *))(base + helper("imp__ZN2nn2os17CreateSystemEventEPNS0_15SystemEventTypeENS0_14EventClearModeEb")->rva);
    rt_signal_system_event = (void (*)(uint64_t *))(base + helper("imp__ZN2nn2os17SignalSystemEventEPNS0_15SystemEventTypeE")->rva);
    rt_curl_free = (void (*)(uint64_t *))(base + helper("f_824c2200")->rva);
    rt_curl_setstropt = (void (*)(uint64_t *))(base + helper("f_824f4380")->rva);
    rt_curl_url_copy = (void (*)(uint64_t *))(base + helper("f_824e60f0")->rva);

    size_t region = HOOK_COUNT * (THUNK_SIZE + TRAMPOLINE_SIZE);
    uint8_t *thunks = allocate_near(base, region);
    if (!thunks)
    {
        plog("standing down: cannot allocate thunks (%lu)", GetLastError());
        return 0;
    }
    for (size_t i = 0; i < HOOK_COUNT; i++)
    {
        if (!g_hooks[i].through || g_hooks[i].skipped)
            continue;
        uint8_t *tr = thunks + HOOK_COUNT * THUNK_SIZE + i * TRAMPOLINE_SIZE;
        memset(tr, 0xCC, TRAMPOLINE_SIZE);
        uint32_t moved = move_prologue(tr, base + g_hooks[i].rva, g_hooks[i].moved);
        if (!moved)
        {
            if (!g_hooks[i].optional || !g_hooks[i].group)
            {
                plog("standing down: %s begins with an address its trampoline cannot reach", g_hooks[i].name);
                VirtualFree(thunks, 0, MEM_RELEASE);
                return 0;
            }
            leave_out(g_hooks[i].group, g_hooks[i].name);
            plog("%s begins with an address its trampoline cannot reach; its group is left out, and the others are installed without it", g_hooks[i].name);
            continue;
        }
        tr[moved] = 0xFF;
        tr[moved + 1] = 0x25;
        memset(tr + moved + 2, 0, 4);
        *(uint64_t *)(tr + moved + 6) = (uint64_t)(base + g_hooks[i].rva + g_hooks[i].moved);
        g_hooks[i].original = (void (*)(uint64_t *))tr;
    }
    for (size_t i = 0; i < HOOK_COUNT; i++)
    {
        uint8_t *t = thunks + i * THUNK_SIZE;
        memset(t, 0xCC, THUNK_SIZE);
        t[0] = 0x48;
        t[1] = 0xBA;
        *(uint64_t *)(t + 2) = (uint64_t)&g_hooks[i];
        t[10] = 0xFF;
        t[11] = 0x25;
        memset(t + 12, 0, 4);
        *(uint64_t *)(t + 16) = (uint64_t)&dispatch;
    }
    DWORD old;
    if (!VirtualProtect(thunks, region, PAGE_EXECUTE_READ, &old))
    {
        plog("standing down: cannot protect thunks (%lu)", GetLastError());
        VirtualFree(thunks, 0, MEM_RELEASE);
        return 0;
    }
    FlushInstructionCache(GetCurrentProcess(), thunks, region);

    static uint8_t original[HOOK_COUNT][PATCH_SIZE];
    size_t installed = 0;
    hook *reader = NULL;
    for (size_t i = 0; i < HOOK_COUNT; i++)
        if (g_hooks[i].kind == KIND_NATIVE && g_hooks[i].through && !g_hooks[i].skipped)
            reader = &g_hooks[i];
    hook *vk = helper("vk");
    if (reader && vk && !vk->skipped)
    {
        rt_rx_option = (int (*)(int, int))(uintptr_t)reader->original;
        rt_vk = (uint8_t *const *)(base + vk->rva);
    }
    hook *set_text = helper("f_80a87d30");
    int tab = set_text && !set_text->skipped && set_text->found;
    if (tab)
    {
        rt_set_text = (void (*)(uint64_t *))(base + set_text->rva);
        rt_anim_frame = (void (*)(uint64_t *))(base + helper("f_802f2d90")->rva);
        rt_slot_label = (void (*)(uint64_t *))(base + helper("f_80a8ab50")->rva);
        rt_slot_show = (void (*)(uint64_t *))(base + helper("f_80228350")->rva);
        rt_slot_focus = (void (*)(uint64_t *))(base + helper("f_802ecf60")->rva);
        rt_pane_move = (void (*)(uint64_t *))(base + helper("f_8022a3e0")->rva);
        rt_pane_visible = (void (*)(uint64_t *))(base + helper("f_8022aea0")->rva);
        rt_guide_count = (void (*)(uint64_t *))(base + helper("f_80a88f60")->rva);
        rt_guide = (void (*)(uint64_t *))(base + helper("f_80a8acb0")->rva);
        rt_pane_text = (void (*)(uint64_t *))(base + helper("f_80459520")->rva);
        rt_pane_named = (void (*)(uint64_t *))(base + helper("f_8045e300")->rva);
        rt_game_new = (void (*)(uint64_t *))(base + helper("f_8005ebe0")->rva);
        rt_icon_make = (void (*)(uint64_t *))(base + helper("f_80a574d0")->rva);
        rt_icon_name = (void (*)(uint64_t *))(base + helper("f_80a93920")->rva);
        rt_icon_drop = (void (*)(uint64_t *))(base + helper("f_83be60b0")->rva);
        rt_pane_alpha = (void (*)(uint64_t *))(base + helper("f_802f8ac0")->rva);
        rt_pane_scale = (void (*)(uint64_t *))(base + helper("f_80b49b20")->rva);
    }
    for (size_t i = 0; i < HOOK_COUNT; i++)
    {
        if (!patched(&g_hooks[i]))
            continue;
        memcpy(original[i], base + g_hooks[i].rva, PATCH_SIZE);
        const uint8_t *to = g_hooks[i].kind == KIND_NATIVE ? (const uint8_t *)g_hooks[i].native : thunks + i * THUNK_SIZE;
        if (!patch(base + g_hooks[i].rva, to))
        {
            plog("cannot patch %s (%lu)", g_hooks[i].name, GetLastError());
            for (size_t j = 0; j < i; j++)
                if (patched(&g_hooks[j]))
                    write_code(base + g_hooks[j].rva, original[j]);
            plog("standing down: patching failed, %zu hooks restored", installed);
            return 0;
        }
        installed++;
    }
    plog("installed %zu hooks", installed);
    if (rt_rx_option && rt_vk)
        plog("amiibo: the reader hooks are placed on rx_option (moved %lu bytes) and rx_option_set; they pass every call through until the companion's reader block exists",
            reader->moved);
    else if (g_triforce)
        plog("amiibo: the reader hooks are not placed; Triforce's reader runs as upstream");
    g_tab_placed = tab;
    if (tab)
        plog("tab: the pause tab's 2 hooks are placed, with its 18 helpers");
    else if (g_triforce)
        plog("tab: the pause tab's hooks are not placed; the menu is the game's");
    return 1;
}

void hooks_install(HINSTANCE self)
{
    (void)self;
    hooks_report(install());
}
