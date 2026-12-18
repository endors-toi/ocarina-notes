#include <string.h>
#include "hooks.h"

#define SSL_INVALID 0x0000E27B
#define CERT_ENTRY 0x18
#define CERT_ALL 0xFFFFFFFFu
#define CERT_DER_MAX 0x10000

static const char g_token[] = "eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJpc3MiOiJvY2FyaW5hLW5vdGVzIn0.";

static INIT_ONCE g_ca_once = INIT_ONCE_STATIC_INIT;
static uint8_t g_ca[CERT_DER_MAX];
static uint32_t g_ca_size;

void h_ok(uint64_t *regs, hook *h)
{
    (void)h;
    ret(regs, 0);
}

void h_true(uint64_t *regs, hook *h)
{
    (void)h;
    ret(regs, 1);
}

void h_nifm_submit(uint64_t *regs, hook *h)
{
    (void)h;
    plog("nifm: network request submitted, network available");
    ret(regs, 0);
}

void h_account_token(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t *out_size = (uint64_t *)guest(regs[0]);
    char *buf = (char *)guest(regs[1]);
    uint64_t buf_size = regs[2];
    size_t len = sizeof g_token - 1;
    if (!buf || buf_size < len + 1)
    {
        plog("account: token buffer too small (%llu)", buf_size);
        ret(regs, 0);
        return;
    }
    memcpy(buf, g_token, len + 1);
    written(buf, len + 1);
    if (out_size)
    {
        *out_size = len;
        written(out_size, sizeof *out_size);
    }
    plog("account: placeholder token handed to the game");
    ret(regs, 0);
}

static BOOL CALLBACK load_ca(PINIT_ONCE once, PVOID param, PVOID *context)
{
    (void)once;
    (void)param;
    (void)context;
    HANDLE f = CreateFileW(g_settings.ca_der, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE)
    {
        plog("trust store: cannot open the CA certificate (%lu); handing an empty store", GetLastError());
        return TRUE;
    }
    DWORD got = 0;
    if (!ReadFile(f, g_ca, CERT_DER_MAX, &got, NULL) || got == 0 || got == CERT_DER_MAX)
    {
        plog("trust store: cannot read the CA certificate; handing an empty store");
        got = 0;
    }
    CloseHandle(f);
    g_ca_size = got;
    if (got)
        plog("trust store: loaded the CA certificate (%lu bytes)", got);
    return TRUE;
}

static uint32_t cert_entries(uint32_t count)
{
    InitOnceExecuteOnce(&g_ca_once, load_ca, NULL, NULL);
    if (!g_ca_size)
        return 0;
    return count == CERT_ALL ? 1 : count;
}

const uint8_t *trust_ca(uint32_t *size)
{
    InitOnceExecuteOnce(&g_ca_once, load_ca, NULL, NULL);
    *size = g_ca_size;
    return g_ca;
}

static uint64_t cert_layout_size(uint32_t entries)
{
    return (uint64_t)(entries + 1) * CERT_ENTRY + (entries ? ((g_ca_size + 7) & ~7u) : 0);
}

void h_trust_size(uint64_t *regs, hook *h)
{
    (void)h;
    uint32_t *out = (uint32_t *)guest(regs[0]);
    uint32_t entries = cert_entries((uint32_t)regs[2]);
    if (out)
    {
        *out = (uint32_t)cert_layout_size(entries);
        written(out, sizeof *out);
    }
    ret(regs, 0);
}

void h_trust_certs(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t *out = (uint64_t *)guest(regs[0]);
    uint64_t buf_guest = regs[1];
    uint8_t *buf = (uint8_t *)guest(buf_guest);
    uint32_t buf_size = (uint32_t)regs[2];
    const uint32_t *ids = (const uint32_t *)guest(regs[3]);
    uint32_t count = (uint32_t)regs[4];
    uint32_t entries = cert_entries(count);
    uint64_t need = cert_layout_size(entries);
    if (!buf || !out || buf_size < need || (count != CERT_ALL && entries && !ids))
    {
        plog("trust store: buffer of %lu bytes cannot hold %llu", buf_size, need);
        ret(regs, SSL_INVALID);
        return;
    }
    uint64_t der_guest = buf_guest + (uint64_t)(entries + 1) * CERT_ENTRY;
    for (uint32_t i = 0; i <= entries; i++)
    {
        uint8_t *e = buf + (size_t)i * CERT_ENTRY;
        memset(e, 0, CERT_ENTRY);
        if (i == entries)
        {
            *(uint32_t *)e = 0xFFFFFFFFu;
            continue;
        }
        *(uint32_t *)e = count == CERT_ALL ? 1 : ids[i];
        *(uint32_t *)(e + 4) = 1;
        *(uint64_t *)(e + 8) = g_ca_size;
        *(uint64_t *)(e + 0x10) = der_guest;
    }
    if (entries)
        memcpy(guest(der_guest), g_ca, g_ca_size);
    written(buf, (size_t)need);
    *out = buf_guest;
    written(out, sizeof *out);
    if (count == CERT_ALL)
        plog("trust store: handed %lu certificate(s) for a request for all", entries);
    else
        plog("trust store: handed %lu certificate(s) for %lu requested id(s)", entries, count);
    ret(regs, 0);
}

void h_ssl_fail(uint64_t *regs, hook *h)
{
    plog("system ssl: %s called, failing fast", h->name);
    ret(regs, SSL_INVALID);
}
