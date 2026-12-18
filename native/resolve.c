#include <string.h>
#include "hooks.h"

#define POOL_SIZE 0x10000
#define SLOT_SIZE 0x40
#define SLOT_COUNT (POOL_SIZE / SLOT_SIZE)
#define FQDN_SIZE 256

static INIT_ONCE g_pool_once = INIT_ONCE_STATIC_INIT;
static uint64_t g_pool;
static SRWLOCK g_pool_lock = SRWLOCK_INIT;
static uint8_t g_used[SLOT_COUNT];
static uint32_t g_next;

static BOOL CALLBACK pool_alloc(PINIT_ONCE once, PVOID param, PVOID *context)
{
    (void)once;
    (void)param;
    (void)context;
    g_pool = rt_sys_alloc(POOL_SIZE, 0x10);
    plog("resolver: result pool of %u entries at guest %llx", SLOT_COUNT, g_pool);
    return TRUE;
}

static void copy_text(char *out, size_t size, const char *in)
{
    size_t i = 0;
    if (in)
        for (; i + 1 < size && in[i]; i++)
            out[i] = in[i] >= 0x20 && in[i] < 0x7F ? in[i] : '?';
    out[i] = 0;
}

static uint16_t service_port(const char *service)
{
    if (!service)
        return 0;
    if (strcmp(service, "https") == 0)
        return 443;
    if (strcmp(service, "http") == 0)
        return 80;
    uint32_t port = 0;
    for (const char *p = service; *p; p++)
    {
        if (*p < '0' || *p > '9' || port > 65535)
            return 0;
        port = port * 10 + (uint32_t)(*p - '0');
    }
    return port > 65535 ? 0 : (uint16_t)port;
}

void h_getaddrinfo(uint64_t *regs, hook *h)
{
    (void)h;
    char node[256], service[64];
    copy_text(node, sizeof node, (const char *)guest(regs[0]));
    copy_text(service, sizeof service, (const char *)guest(regs[1]));
    const uint8_t *hints = (const uint8_t *)guest(regs[2]);
    uint64_t *res = (uint64_t *)guest(regs[3]);
    InitOnceExecuteOnce(&g_pool_once, pool_alloc, NULL, NULL);

    uint32_t slot;
    int recycled = 1;
    AcquireSRWLockExclusive(&g_pool_lock);
    slot = g_next;
    for (uint32_t i = 0; i < SLOT_COUNT; i++)
    {
        uint32_t s = (g_next + i) % SLOT_COUNT;
        if (!g_used[s])
        {
            slot = s;
            recycled = 0;
            break;
        }
    }
    g_used[slot] = 1;
    g_next = (slot + 1) % SLOT_COUNT;
    ReleaseSRWLockExclusive(&g_pool_lock);
    if (recycled)
        plog("resolver: result pool exhausted, reusing an entry");

    uint64_t ai_guest = g_pool + (uint64_t)slot * SLOT_SIZE;
    uint64_t sa_guest = ai_guest + 0x30;
    uint8_t *ai = (uint8_t *)guest(ai_guest);
    uint8_t *sa = ai + 0x30;
    uint16_t port = service_port((const char *)guest(regs[1]));
    int socktype = hints ? *(const int *)(hints + 8) : 0;
    int protocol = hints ? *(const int *)(hints + 0xC) : 0;
    memset(ai, 0, SLOT_SIZE);
    *(int *)(ai + 0x04) = 2;
    *(int *)(ai + 0x08) = socktype ? socktype : 1;
    *(int *)(ai + 0x0C) = protocol ? protocol : 6;
    *(uint32_t *)(ai + 0x10) = 16;
    *(uint64_t *)(ai + 0x20) = sa_guest;
    sa[0] = 16;
    sa[1] = 2;
    sa[2] = (uint8_t)(port >> 8);
    sa[3] = (uint8_t)port;
    sa[4] = 127;
    sa[5] = 78;
    sa[6] = 79;
    sa[7] = 1;
    written(ai, SLOT_SIZE);
    if (res)
    {
        *res = ai_guest;
        written(res, sizeof *res);
    }
    plog("resolver: %s port %s -> 127.78.79.1:%u", node[0] ? node : "(null)", service[0] ? service : "(null)", port);
    ret(regs, 0);
}

void h_freeaddrinfo(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t ai = regs[0];
    if (g_pool && ai >= g_pool && ai < g_pool + POOL_SIZE && (ai - g_pool) % SLOT_SIZE == 0)
    {
        AcquireSRWLockExclusive(&g_pool_lock);
        g_used[(ai - g_pool) / SLOT_SIZE] = 0;
        ReleaseSRWLockExclusive(&g_pool_lock);
    }
    else if (ai)
    {
        plog("resolver: freeing %llx, which is not one of ours; ignored", ai);
    }
    ret(regs, 0);
}

void h_resolve_ex(uint64_t *regs, hook *h)
{
    (void)h;
    char *out = (char *)guest(regs[0]);
    const char *in = (const char *)guest(regs[1]);
    if (!out || !in)
    {
        plog("nsd: ResolveEx with a null name");
        ret(regs, 0);
        return;
    }
    char result[FQDN_SIZE];
    size_t n = 0;
    for (size_t i = 0; i < FQDN_SIZE - 1 && in[i] && n < FQDN_SIZE - 1; i++)
    {
        if (in[i] == '%')
        {
            for (const char *s = "lp1"; *s && n < FQDN_SIZE - 1; s++)
                result[n++] = *s;
        }
        else
        {
            result[n++] = in[i];
        }
    }
    result[n] = 0;
    char shown[FQDN_SIZE];
    copy_text(shown, sizeof shown, in);
    memcpy(out, result, n + 1);
    written(out, n + 1);
    plog("nsd: %s -> %s", shown, result);
    ret(regs, 0);
}
