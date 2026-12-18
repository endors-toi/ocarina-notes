#include <winsock2.h>
#include <string.h>
#include "hooks.h"
#define SECURITY_WIN32
#include <security.h>
#include <schannel.h>
#include <wincrypt.h>

#define SSL_INVALID 0x0000E27Bu
#define SSL_WOULD_BLOCK 0x0001987Bu
#define SSL_UNTRUSTED 0x00019E7Bu

#define SSL_MAX 64
#define FIRST_CALLS 3
#define WAIT_MS 30000
#define BUF_SIZE 0x10000
#define HOST_MAX 255
#define ALPN_MAX 255

#define OPT_DO_NOT_CLOSE_SOCKET 0
#define OPT_SKIP_DEFAULT_VERIFY 2
#define OPT_ENABLE_ALPN 3
#define OPT_COUNT 4

#define VERIFY_PEER_CA 1
#define VERIFY_HOST_NAME 2
#define VERIFY_DATE 4
#define VERIFY_KNOWN (VERIFY_PEER_CA | VERIFY_HOST_NAME | VERIFY_DATE)

#define IO_BLOCKING 1
#define IO_NONBLOCKING 2

#define ALPN_NEGOTIATED 1

#define IGNORE_UNKNOWN_CA 0x00000100
#define IGNORE_CERT_CN_INVALID 0x00001000
#define IGNORE_CERT_DATE_INVALID 0x00002000

#define ISC_FLAGS (ISC_REQ_SEQUENCE_DETECT | ISC_REQ_REPLAY_DETECT | ISC_REQ_CONFIDENTIALITY \
    | ISC_REQ_ALLOCATE_MEMORY | ISC_REQ_STREAM | ISC_REQ_EXTENDED_ERROR | ISC_REQ_MANUAL_CRED_VALIDATION)

#define FIRST(h) (InterlockedIncrement(&(h)->seen) <= FIRST_CALLS)

enum { ST_FRESH, ST_HANDSHAKE, ST_DONE, ST_FAILED };

typedef struct ssl_ctx
{
    int used;
    uint64_t addr;
    uint32_t version;
} ssl_ctx;

typedef struct ssl_conn
{
    uint64_t addr;
    uint64_t ctx;
    int fd;
    char host[HOST_MAX + 1];
    uint32_t verify;
    uint32_t cache_mode;
    uint32_t io_mode;
    uint32_t options[OPT_COUNT];
    uint8_t alpn[ALPN_MAX];
    uint32_t alpn_len;
    uint8_t negotiated[MAX_PROTOCOL_ID_SIZE];
    uint32_t negotiated_len;
    int state;
    uint32_t failure;
    uint32_t verify_error;
    CredHandle cred;
    int have_cred;
    CtxtHandle sec;
    int have_sec;
    SecPkgContext_StreamSizes sizes;
    int need_more;
    int closed;
    uint64_t bytes_read;
    uint64_t bytes_written;
    size_t in_len;
    size_t plain_off;
    size_t plain_len;
    uint8_t in[BUF_SIZE];
    uint8_t plain[BUF_SIZE];
    uint8_t out[BUF_SIZE];
} ssl_conn;

static SRWLOCK g_lock = SRWLOCK_INIT;
static ssl_ctx g_ctxs[SSL_MAX];
static ssl_conn *g_conns[SSL_MAX];

static void put_handle(uint64_t addr, uint64_t handle)
{
    uint64_t *slot = (uint64_t *)guest(addr);
    if (!slot)
        return;
    *slot = handle;
    written(slot, sizeof *slot);
}

static void put_u32(uint64_t addr, uint32_t value)
{
    uint32_t *slot = (uint32_t *)guest(addr);
    if (!slot)
        return;
    *slot = value;
    written(slot, sizeof *slot);
}

static void put_u64(uint64_t addr, uint64_t value)
{
    uint64_t *slot = (uint64_t *)guest(addr);
    if (!slot)
        return;
    *slot = value;
    written(slot, sizeof *slot);
}

static uint64_t handle_of(uint64_t addr)
{
    const uint64_t *slot = (const uint64_t *)guest(addr);
    return slot ? *slot : 0;
}

static uint64_t ctx_find(uint64_t addr)
{
    uint64_t handle = handle_of(addr);
    if (handle == 0 || handle > SSL_MAX)
        return 0;
    AcquireSRWLockShared(&g_lock);
    int live = g_ctxs[handle - 1].used && g_ctxs[handle - 1].addr == addr;
    ReleaseSRWLockShared(&g_lock);
    return live ? handle : 0;
}

static ssl_conn *conn_find(uint64_t addr)
{
    uint64_t handle = handle_of(addr);
    if (handle == 0 || handle > SSL_MAX)
        return NULL;
    AcquireSRWLockShared(&g_lock);
    ssl_conn *c = g_conns[handle - 1];
    if (c && c->addr != addr)
        c = NULL;
    ReleaseSRWLockShared(&g_lock);
    return c;
}

static ssl_conn *conn_get(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_find(regs[0]);
    if (!c)
    {
        plog("system ssl: %s on unknown connection %llx", h->name, regs[0]);
        ret(regs, SSL_INVALID);
    }
    return c;
}

static void ctx_free(uint64_t handle)
{
    AcquireSRWLockExclusive(&g_lock);
    memset(&g_ctxs[handle - 1], 0, sizeof g_ctxs[handle - 1]);
    ReleaseSRWLockExclusive(&g_lock);
}

static void conn_release(ssl_conn *c)
{
    if (c->have_sec)
        DeleteSecurityContext(&c->sec);
    if (c->have_cred)
        FreeCredentialsHandle(&c->cred);
    c->have_sec = 0;
    c->have_cred = 0;
}

static void conn_free(uint64_t handle)
{
    AcquireSRWLockExclusive(&g_lock);
    ssl_conn *c = g_conns[handle - 1];
    g_conns[handle - 1] = NULL;
    ReleaseSRWLockExclusive(&g_lock);
    if (!c)
        return;
    conn_release(c);
    HeapFree(GetProcessHeap(), 0, c);
}

void h_ssl_ctx_ctor(uint64_t *regs, hook *h)
{
    (void)h;
    put_handle(regs[0], 0);
}

void h_ssl_ctx_dtor(uint64_t *regs, hook *h)
{
    (void)regs;
    (void)h;
}

void h_ssl_ctx_create(uint64_t *regs, hook *h)
{
    uint64_t addr = regs[0];
    uint32_t version = (uint32_t)regs[1];
    if (!guest(addr))
    {
        ret(regs, SSL_INVALID);
        return;
    }
    uint64_t stale = ctx_find(addr);
    if (stale)
    {
        plog("system ssl: %s on a live context %llx; replacing it", h->name, addr);
        ctx_free(stale);
    }
    uint64_t handle = 0;
    AcquireSRWLockExclusive(&g_lock);
    for (int i = 0; i < SSL_MAX; i++)
    {
        if (g_ctxs[i].used)
            continue;
        g_ctxs[i].used = 1;
        g_ctxs[i].addr = addr;
        g_ctxs[i].version = version;
        handle = (uint64_t)i + 1;
        break;
    }
    ReleaseSRWLockExclusive(&g_lock);
    if (!handle)
    {
        plog("system ssl: no free context for %llx", addr);
        ret(regs, SSL_INVALID);
        return;
    }
    put_handle(addr, handle);
    plog("system ssl: context %llu created at %llx (version %#lx)", handle, addr, version);
    ret(regs, 0);
}

void h_ssl_ctx_destroy(uint64_t *regs, hook *h)
{
    uint64_t addr = regs[0];
    uint64_t handle = ctx_find(addr);
    if (!handle)
    {
        plog("system ssl: %s on unknown context %llx", h->name, addr);
        ret(regs, SSL_INVALID);
        return;
    }
    ctx_free(handle);
    put_handle(addr, 0);
    plog("system ssl: context %llu destroyed", handle);
    ret(regs, 0);
}

void h_ssl_ctx_id(uint64_t *regs, hook *h)
{
    uint64_t handle = ctx_find(regs[0]);
    if (!handle || FIRST(h))
        plog("system ssl: %s for %llx is %llu", h->name, regs[0], handle);
    put_u64(regs[1], handle);
    ret(regs, 0);
}

void h_ssl_conn_create(uint64_t *regs, hook *h)
{
    uint64_t addr = regs[0];
    uint64_t ctx = ctx_find(regs[1]);
    if (!guest(addr) || !ctx)
    {
        plog("system ssl: %s for %llx refused: context %llx is unknown", h->name, addr, regs[1]);
        ret(regs, SSL_INVALID);
        return;
    }
    ssl_conn *stale = conn_find(addr);
    if (stale)
    {
        plog("system ssl: %s on a live connection %llx; replacing it", h->name, addr);
        conn_free(handle_of(addr));
    }
    ssl_conn *c = (ssl_conn *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof *c);
    if (!c)
    {
        plog("system ssl: cannot allocate a connection");
        ret(regs, SSL_INVALID);
        return;
    }
    c->addr = addr;
    c->ctx = ctx;
    c->fd = -1;
    c->io_mode = IO_BLOCKING;
    uint64_t handle = 0;
    AcquireSRWLockExclusive(&g_lock);
    for (int i = 0; i < SSL_MAX; i++)
    {
        if (g_conns[i])
            continue;
        g_conns[i] = c;
        handle = (uint64_t)i + 1;
        break;
    }
    ReleaseSRWLockExclusive(&g_lock);
    if (!handle)
    {
        HeapFree(GetProcessHeap(), 0, c);
        plog("system ssl: no free connection for %llx", addr);
        ret(regs, SSL_INVALID);
        return;
    }
    put_handle(addr, handle);
    if (FIRST(h))
        plog("system ssl: connection %llu created at %llx on context %llu", handle, addr, ctx);
    ret(regs, 0);
}

void h_ssl_conn_destroy(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    uint64_t handle = handle_of(regs[0]);
    int fd = c->fd;
    int close_socket = !c->options[OPT_DO_NOT_CLOSE_SOCKET] && fd >= 0;
    plog("system ssl: connection %llu to %s destroyed after %llu bytes read and %llu written%s",
        handle, c->host[0] ? c->host : "(no host)", c->bytes_read, c->bytes_written,
        close_socket ? ", closing its socket" : "");
    conn_free(handle);
    put_handle(regs[0], 0);
    if (close_socket)
        net_close(fd);
    ret(regs, 0);
}

void h_ssl_conn_id(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_find(regs[0]);
    if (!c)
    {
        if (FIRST(h))
            plog("system ssl: %s for unknown connection %llx", h->name, regs[0]);
        put_u64(regs[1], 0);
        ret(regs, SSL_INVALID);
        return;
    }
    put_u64(regs[1], handle_of(regs[0]));
    ret(regs, 0);
}

void h_ssl_set_socket(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    int fd = reg_int(regs, 1);
    if (net_socket(fd) == (uintptr_t)INVALID_SOCKET)
    {
        plog("system ssl: %s with fd %d, which is not a socket", h->name, fd);
        ret(regs, SSL_INVALID);
        return;
    }
    c->fd = fd;
    if (FIRST(h))
        plog("system ssl: socket fd %d set", fd);
    ret(regs, 0);
}

void h_ssl_set_host(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    const char *name = (const char *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[2];
    if (!name || len > HOST_MAX)
    {
        plog("system ssl: %s refused (length %lu)", h->name, len);
        ret(regs, SSL_INVALID);
        return;
    }
    memcpy(c->host, name, len);
    c->host[len] = 0;
    if (FIRST(h))
        plog("system ssl: host name %s set", c->host);
    ret(regs, 0);
}

void h_ssl_set_verify(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    c->verify = (uint32_t)regs[1];
    if (FIRST(h) || (c->verify & ~VERIFY_KNOWN))
        plog("system ssl: verify option %#lx set%s", c->verify, (c->verify & ~VERIFY_KNOWN) ? " (unknown bits ignored)" : "");
    ret(regs, 0);
}

void h_ssl_set_cache(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    c->cache_mode = (uint32_t)regs[1];
    if (FIRST(h))
        plog("system ssl: session cache mode %lu recorded", c->cache_mode);
    ret(regs, 0);
}

void h_ssl_set_io_mode(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    uint32_t mode = (uint32_t)regs[1];
    if (mode != IO_BLOCKING && mode != IO_NONBLOCKING)
    {
        plog("system ssl: %s with mode %lu refused", h->name, mode);
        ret(regs, SSL_INVALID);
        return;
    }
    c->io_mode = mode;
    if (FIRST(h))
        plog("system ssl: I/O mode %s", mode == IO_NONBLOCKING ? "non-blocking" : "blocking");
    ret(regs, 0);
}

void h_ssl_set_option(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    uint32_t option = (uint32_t)regs[1];
    uint32_t value = (uint32_t)regs[2] & 0xFF;
    if (option != OPT_DO_NOT_CLOSE_SOCKET && option != OPT_SKIP_DEFAULT_VERIFY && option != OPT_ENABLE_ALPN)
    {
        plog("system ssl: %s with option %lu (value %lu) refused", h->name, option, value);
        ret(regs, SSL_INVALID);
        return;
    }
    c->options[option] = value;
    if (option == OPT_SKIP_DEFAULT_VERIFY && value)
        plog("system ssl: finding: option 2 set on (value %lu); recorded, changes nothing", value);
    else if (FIRST(h))
        plog("system ssl: option %lu = %lu", option, value);
    ret(regs, 0);
}

void h_ssl_set_alpn(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    const uint8_t *list = (const uint8_t *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[2];
    if ((!list && len) || len > ALPN_MAX)
    {
        plog("system ssl: %s refused (length %lu)", h->name, len);
        ret(regs, SSL_INVALID);
        return;
    }
    if (len)
        memcpy(c->alpn, list, len);
    c->alpn_len = len;
    if (FIRST(h))
        plog("system ssl: ALPN list of %lu bytes set", len);
    ret(regs, 0);
}

void h_ssl_get_alpn(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    uint8_t *buf = (uint8_t *)guest(regs[2]);
    uint32_t cap = (uint32_t)regs[4];
    if (c->negotiated_len && (!buf || cap < c->negotiated_len))
    {
        plog("system ssl: %s buffer of %lu bytes cannot hold %lu", h->name, cap, c->negotiated_len);
        ret(regs, SSL_INVALID);
        return;
    }
    if (c->negotiated_len)
    {
        memcpy(buf, c->negotiated, c->negotiated_len);
        written(buf, c->negotiated_len);
    }
    put_u32(regs[1], c->negotiated_len ? ALPN_NEGOTIATED : 0);
    put_u32(regs[3], c->negotiated_len);
    ret(regs, 0);
}

static SOCKET conn_socket(ssl_conn *c)
{
    return c->fd < 0 ? INVALID_SOCKET : (SOCKET)net_socket(c->fd);
}

static int send_all(ssl_conn *c, const uint8_t *data, size_t len)
{
    SOCKET s = conn_socket(c);
    if (s == INVALID_SOCKET)
        return 0;
    ULONGLONG deadline = GetTickCount64() + WAIT_MS;
    while (len)
    {
        rt_vcore_away();
        int r = send(s, (const char *)data, len > 0x7FFFFFFF ? 0x7FFFFFFF : (int)len, 0);
        int e = r < 0 ? WSAGetLastError() : 0;
        rt_vcore_back();
        if (r > 0)
        {
            data += r;
            len -= (size_t)r;
            continue;
        }
        ULONGLONG now = GetTickCount64();
        if (r < 0 && e == WSAEWOULDBLOCK && now < deadline && net_wait((uintptr_t)s, POLLWRNORM, (int)(deadline - now)) > 0)
            continue;
        plog("system ssl: send to %s failed (%d)", c->host, e);
        return 0;
    }
    return 1;
}

enum { RECV_WOULD_BLOCK = -1, RECV_ERROR = -2 };

static int recv_more(ssl_conn *c)
{
    SOCKET s = conn_socket(c);
    if (s == INVALID_SOCKET || c->in_len >= sizeof c->in)
    {
        plog("system ssl: %s has %s", c->host, s == INVALID_SOCKET ? "no socket" : "a full input buffer");
        return RECV_ERROR;
    }
    int ready = net_wait((uintptr_t)s, POLLRDNORM, c->io_mode == IO_BLOCKING ? WAIT_MS : 0);
    if (ready < 0)
    {
        plog("system ssl: poll on %s failed (%d)", c->host, WSAGetLastError());
        return RECV_ERROR;
    }
    if (ready == 0)
    {
        if (c->io_mode == IO_BLOCKING)
        {
            plog("system ssl: %s sent nothing for %d ms", c->host, WAIT_MS);
            return RECV_ERROR;
        }
        return RECV_WOULD_BLOCK;
    }
    int r = recv(s, (char *)c->in + c->in_len, (int)(sizeof c->in - c->in_len), 0);
    if (r < 0)
    {
        int e = WSAGetLastError();
        if (e == WSAEWOULDBLOCK)
            return RECV_WOULD_BLOCK;
        plog("system ssl: recv from %s failed (%d)", c->host, e);
        return RECV_ERROR;
    }
    c->in_len += (size_t)r;
    return r;
}

static void consume_input(ssl_conn *c, const SecBuffer *extra)
{
    if (extra->BufferType == SECBUFFER_EXTRA && extra->cbBuffer && extra->cbBuffer <= c->in_len)
    {
        memmove(c->in, c->in + c->in_len - extra->cbBuffer, extra->cbBuffer);
        c->in_len = extra->cbBuffer;
    }
    else
        c->in_len = 0;
}

static uint32_t conn_fail(ssl_conn *c, uint32_t result)
{
    c->state = ST_FAILED;
    c->failure = result;
    return result;
}

static int host_wide(const ssl_conn *c, wchar_t *out, int cap)
{
    if (!c->host[0])
        return 0;
    return MultiByteToWideChar(CP_UTF8, 0, c->host, -1, out, cap) > 0;
}

static uint32_t verify_peer(ssl_conn *c, DWORD *error)
{
    *error = 0;
    uint32_t flags = c->verify & VERIFY_KNOWN;
    if (!flags)
        return 0;
    PCCERT_CONTEXT cert = NULL;
    SECURITY_STATUS st = QueryContextAttributesW(&c->sec, SECPKG_ATTR_REMOTE_CERT_CONTEXT, &cert);
    if (st != SEC_E_OK || !cert)
    {
        *error = (DWORD)st;
        return SSL_UNTRUSTED;
    }
    uint32_t ca_size;
    const uint8_t *ca = trust_ca(&ca_size);
    HCERTSTORE root = CertOpenStore(CERT_STORE_PROV_MEMORY, 0, 0, 0, NULL);
    HCERTCHAINENGINE engine = NULL;
    PCCERT_CHAIN_CONTEXT chain = NULL;
    uint32_t result = SSL_UNTRUSTED;
    if (!root)
    {
        *error = GetLastError();
        goto done;
    }
    if (ca_size && !CertAddEncodedCertificateToStore(root, X509_ASN_ENCODING, ca, ca_size, CERT_STORE_ADD_ALWAYS, NULL))
    {
        *error = GetLastError();
        goto done;
    }
    CERT_CHAIN_ENGINE_CONFIG config;
    memset(&config, 0, sizeof config);
    config.cbSize = sizeof config;
    config.hExclusiveRoot = root;
    if (!CertCreateCertificateChainEngine(&config, &engine))
    {
        *error = GetLastError();
        goto done;
    }
    CERT_CHAIN_PARA para;
    memset(&para, 0, sizeof para);
    para.cbSize = sizeof para;
    if (!CertGetCertificateChain(engine, cert, NULL, cert->hCertStore, &para, 0, NULL, &chain))
    {
        *error = GetLastError();
        goto done;
    }
    wchar_t host[HOST_MAX + 1];
    int named = (flags & VERIFY_HOST_NAME) && host_wide(c, host, HOST_MAX + 1);
    if ((flags & VERIFY_HOST_NAME) && !named)
    {
        *error = (DWORD)CERT_E_CN_NO_MATCH;
        goto done;
    }
    SSL_EXTRA_CERT_CHAIN_POLICY_PARA ssl;
    memset(&ssl, 0, sizeof ssl);
    ssl.cbSize = sizeof ssl;
    ssl.dwAuthType = AUTHTYPE_SERVER;
    ssl.fdwChecks = ((flags & VERIFY_PEER_CA) ? 0 : IGNORE_UNKNOWN_CA)
        | ((flags & VERIFY_HOST_NAME) ? 0 : IGNORE_CERT_CN_INVALID)
        | ((flags & VERIFY_DATE) ? 0 : IGNORE_CERT_DATE_INVALID);
    ssl.pwszServerName = named ? host : NULL;
    CERT_CHAIN_POLICY_PARA policy;
    memset(&policy, 0, sizeof policy);
    policy.cbSize = sizeof policy;
    policy.dwFlags = ((flags & VERIFY_PEER_CA) ? 0 : CERT_CHAIN_POLICY_ALLOW_UNKNOWN_CA_FLAG)
        | ((flags & VERIFY_DATE) ? 0 : CERT_CHAIN_POLICY_IGNORE_ALL_NOT_TIME_VALID_FLAGS);
    policy.pvExtraPolicyPara = &ssl;
    CERT_CHAIN_POLICY_STATUS status;
    memset(&status, 0, sizeof status);
    status.cbSize = sizeof status;
    if (!CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_SSL, chain, &policy, &status))
    {
        *error = GetLastError();
        goto done;
    }
    *error = status.dwError;
    if (status.dwError == 0)
        result = 0;
done:
    if (chain)
        CertFreeCertificateChain(chain);
    if (engine)
        CertFreeCertificateChainEngine(engine);
    if (root)
        CertCloseStore(root, 0);
    CertFreeCertificateContext(cert);
    return result;
}

static const char *protocol_name(DWORD protocol)
{
    if (protocol & SP_PROT_TLS1_3_CLIENT)
        return "TLS 1.3";
    if (protocol & SP_PROT_TLS1_2_CLIENT)
        return "TLS 1.2";
    if (protocol & SP_PROT_TLS1_1_CLIENT)
        return "TLS 1.1";
    if (protocol & SP_PROT_TLS1_0_CLIENT)
        return "TLS 1.0";
    return "an unknown protocol";
}

static uint32_t handshake_done(ssl_conn *c)
{
    SECURITY_STATUS st = QueryContextAttributesW(&c->sec, SECPKG_ATTR_STREAM_SIZES, &c->sizes);
    if (st != SEC_E_OK || c->sizes.cbHeader + c->sizes.cbMaximumMessage + c->sizes.cbTrailer > sizeof c->out)
    {
        plog("system ssl: handshake with %s gave unusable record sizes (%#lx)", c->host, st);
        return conn_fail(c, SSL_INVALID);
    }
    if (c->options[OPT_ENABLE_ALPN] && c->alpn_len)
    {
        SecPkgContext_ApplicationProtocol alpn;
        memset(&alpn, 0, sizeof alpn);
        if (QueryContextAttributesW(&c->sec, SECPKG_ATTR_APPLICATION_PROTOCOL, &alpn) == SEC_E_OK
            && alpn.ProtoNegoStatus == SecApplicationProtocolNegotiationStatus_Success && alpn.ProtocolIdSize)
        {
            memcpy(c->negotiated, alpn.ProtocolId, alpn.ProtocolIdSize);
            c->negotiated_len = alpn.ProtocolIdSize;
        }
    }
    SecPkgContext_ConnectionInfo info;
    memset(&info, 0, sizeof info);
    QueryContextAttributesW(&c->sec, SECPKG_ATTR_CONNECTION_INFO, &info);
    DWORD error;
    uint32_t verdict = verify_peer(c, &error);
    plog("system ssl: handshake with %s complete: %s, ALPN %.*s, verify %#lx %s",
        c->host[0] ? c->host : "(no host)", protocol_name(info.dwProtocol),
        c->negotiated_len ? (int)c->negotiated_len : 6, c->negotiated_len ? (const char *)c->negotiated : "(none)",
        c->verify, (c->verify & VERIFY_KNOWN) ? (verdict ? "refused" : "trusted") : "not checked");
    if (verdict)
    {
        plog("system ssl: the certificate of %s is not vouched for by the trust store (%#lx)", c->host, error);
        c->verify_error = verdict;
        return conn_fail(c, verdict);
    }
    c->state = ST_DONE;
    return 0;
}

static int send_token(ssl_conn *c, SecBuffer *token)
{
    int ok = 1;
    if (token->pvBuffer && token->cbBuffer)
        ok = send_all(c, (const uint8_t *)token->pvBuffer, token->cbBuffer);
    if (token->pvBuffer)
        FreeContextBuffer(token->pvBuffer);
    token->pvBuffer = NULL;
    return ok;
}

static uint32_t handshake_start(ssl_conn *c)
{
    SCHANNEL_CRED cred;
    memset(&cred, 0, sizeof cred);
    cred.dwVersion = SCHANNEL_CRED_VERSION;
    cred.grbitEnabledProtocols = SP_PROT_TLS1_2_CLIENT;
    cred.dwFlags = SCH_CRED_MANUAL_CRED_VALIDATION | SCH_CRED_NO_DEFAULT_CREDS;
    SECURITY_STATUS st = AcquireCredentialsHandleW(NULL, (LPWSTR)UNISP_NAME_W, SECPKG_CRED_OUTBOUND, NULL, &cred, NULL, NULL, &c->cred, NULL);
    if (st != SEC_E_OK)
    {
        plog("system ssl: AcquireCredentialsHandle failed (%#lx)", st);
        return conn_fail(c, SSL_INVALID);
    }
    c->have_cred = 1;
    uint8_t protocols[sizeof(unsigned long) + sizeof(SEC_APPLICATION_PROTOCOL_NEGOTIATION_EXT) + sizeof(unsigned short) + ALPN_MAX];
    SecBuffer in[1];
    SecBufferDesc in_desc = { SECBUFFER_VERSION, 1, in };
    int alpn = c->options[OPT_ENABLE_ALPN] && c->alpn_len;
    if (alpn)
    {
        unsigned long list_size = (unsigned long)(sizeof(SEC_APPLICATION_PROTOCOL_NEGOTIATION_EXT) + sizeof(unsigned short) + c->alpn_len);
        SEC_APPLICATION_PROTOCOL_NEGOTIATION_EXT ext = SecApplicationProtocolNegotiationExt_ALPN;
        unsigned short len = (unsigned short)c->alpn_len;
        uint8_t *p = protocols;
        memcpy(p, &list_size, sizeof list_size);
        p += sizeof list_size;
        memcpy(p, &ext, sizeof ext);
        p += sizeof ext;
        memcpy(p, &len, sizeof len);
        p += sizeof len;
        memcpy(p, c->alpn, c->alpn_len);
        p += c->alpn_len;
        in[0].BufferType = SECBUFFER_APPLICATION_PROTOCOLS;
        in[0].pvBuffer = protocols;
        in[0].cbBuffer = (unsigned long)(p - protocols);
    }
    SecBuffer out[1] = { { 0, SECBUFFER_TOKEN, NULL } };
    SecBufferDesc out_desc = { SECBUFFER_VERSION, 1, out };
    wchar_t host[HOST_MAX + 1];
    int named = host_wide(c, host, HOST_MAX + 1);
    ULONG attrs = 0;
    st = InitializeSecurityContextW(&c->cred, NULL, named ? host : NULL, ISC_FLAGS, 0, 0,
        alpn ? &in_desc : NULL, 0, &c->sec, &out_desc, &attrs, NULL);
    if (st != SEC_I_CONTINUE_NEEDED)
    {
        if (out[0].pvBuffer)
            FreeContextBuffer(out[0].pvBuffer);
        plog("system ssl: handshake with %s could not start (%#lx)", c->host, st);
        return conn_fail(c, SSL_INVALID);
    }
    c->have_sec = 1;
    c->state = ST_HANDSHAKE;
    if (!send_token(c, &out[0]))
        return conn_fail(c, SSL_INVALID);
    return 0;
}

static uint32_t handshake_step(ssl_conn *c)
{
    if (c->state == ST_DONE)
        return 0;
    if (c->state == ST_FAILED)
        return c->failure;
    if (c->fd < 0)
    {
        plog("system ssl: handshake without a socket");
        return conn_fail(c, SSL_INVALID);
    }
    if (c->state == ST_FRESH)
    {
        uint32_t r = handshake_start(c);
        if (r)
            return r;
        c->need_more = 1;
    }
    wchar_t host[HOST_MAX + 1];
    int named = host_wide(c, host, HOST_MAX + 1);
    for (;;)
    {
        if (c->need_more || c->in_len == 0)
        {
            int r = recv_more(c);
            if (r == RECV_WOULD_BLOCK)
                return SSL_WOULD_BLOCK;
            if (r == 0)
            {
                plog("system ssl: %s closed the connection during the handshake", c->host);
                return conn_fail(c, SSL_INVALID);
            }
            if (r < 0)
                return conn_fail(c, SSL_INVALID);
            c->need_more = 0;
        }
        SecBuffer in[2] = { { (unsigned long)c->in_len, SECBUFFER_TOKEN, c->in }, { 0, SECBUFFER_EMPTY, NULL } };
        SecBufferDesc in_desc = { SECBUFFER_VERSION, 2, in };
        SecBuffer out[2] = { { 0, SECBUFFER_TOKEN, NULL }, { 0, SECBUFFER_ALERT, NULL } };
        SecBufferDesc out_desc = { SECBUFFER_VERSION, 2, out };
        ULONG attrs = 0;
        SECURITY_STATUS st = InitializeSecurityContextW(&c->cred, &c->sec, named ? host : NULL, ISC_FLAGS, 0, 0,
            &in_desc, 0, NULL, &out_desc, &attrs, NULL);
        if (out[1].pvBuffer)
            FreeContextBuffer(out[1].pvBuffer);
        if (st == SEC_E_INCOMPLETE_MESSAGE)
        {
            if (out[0].pvBuffer)
                FreeContextBuffer(out[0].pvBuffer);
            c->need_more = 1;
            continue;
        }
        int sent = send_token(c, &out[0]);
        if (st != SEC_E_OK && st != SEC_I_CONTINUE_NEEDED)
        {
            plog("system ssl: handshake with %s failed (%#lx)", c->host, st);
            return conn_fail(c, SSL_INVALID);
        }
        if (!sent)
            return conn_fail(c, SSL_INVALID);
        consume_input(c, &in[1]);
        if (st == SEC_E_OK)
            return handshake_done(c);
    }
}

void h_ssl_handshake(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    if (c->state == ST_FRESH && FIRST(h))
        plog("system ssl: handshake with %s begins (verify %#lx, ALPN %s, %s)", c->host[0] ? c->host : "(no host)",
            c->verify, c->options[OPT_ENABLE_ALPN] && c->alpn_len ? "offered" : "off",
            c->io_mode == IO_NONBLOCKING ? "non-blocking" : "blocking");
    uint32_t r = handshake_step(c);
    if (r == 0)
    {
        put_u32(regs[1], 0);
        put_u32(regs[2], 0);
    }
    ret(regs, r);
}

void h_ssl_verify_error(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    plog("system ssl: %s for %s is %#lx", h->name, c->host, c->verify_error);
    put_u32(regs[1], c->verify_error);
    ret(regs, 0);
}

enum { DECRYPT_NEED_MORE, DECRYPT_DATA, DECRYPT_CLOSED, DECRYPT_ERROR };

static int decrypt_one(ssl_conn *c)
{
    if (c->in_len == 0)
        return DECRYPT_NEED_MORE;
    SecBuffer b[4] = {
        { (unsigned long)c->in_len, SECBUFFER_DATA, c->in },
        { 0, SECBUFFER_EMPTY, NULL },
        { 0, SECBUFFER_EMPTY, NULL },
        { 0, SECBUFFER_EMPTY, NULL },
    };
    SecBufferDesc desc = { SECBUFFER_VERSION, 4, b };
    SECURITY_STATUS st = DecryptMessage(&c->sec, &desc, 0, NULL);
    if (st == SEC_E_INCOMPLETE_MESSAGE)
        return DECRYPT_NEED_MORE;
    if (st == SEC_I_CONTEXT_EXPIRED)
    {
        c->closed = 1;
        return DECRYPT_CLOSED;
    }
    if (st != SEC_E_OK)
    {
        plog("system ssl: decrypting from %s failed (%#lx)", c->host, st);
        return DECRYPT_ERROR;
    }
    SecBuffer *data = NULL, *extra = NULL;
    for (int i = 1; i < 4; i++)
    {
        if (b[i].BufferType == SECBUFFER_DATA && !data)
            data = &b[i];
        else if (b[i].BufferType == SECBUFFER_EXTRA && !extra)
            extra = &b[i];
    }
    c->plain_off = 0;
    c->plain_len = 0;
    if (data && data->cbBuffer)
    {
        memcpy(c->plain, data->pvBuffer, data->cbBuffer);
        c->plain_len = data->cbBuffer;
    }
    if (extra)
        consume_input(c, extra);
    else
        c->in_len = 0;
    return DECRYPT_DATA;
}

static int decrypt_buffered(ssl_conn *c)
{
    while (c->plain_off == c->plain_len && !c->closed)
    {
        int r = decrypt_one(c);
        if (r != DECRYPT_DATA)
            return r;
    }
    return DECRYPT_DATA;
}

static uint32_t fill(ssl_conn *c)
{
    if (c->state != ST_DONE)
        return c->state == ST_FAILED ? c->failure : SSL_INVALID;
    while (c->plain_off == c->plain_len && !c->closed)
    {
        int d = decrypt_buffered(c);
        if (d == DECRYPT_ERROR)
            return conn_fail(c, SSL_INVALID);
        if (d != DECRYPT_NEED_MORE)
            continue;
        int r = recv_more(c);
        if (r == RECV_WOULD_BLOCK)
            return SSL_WOULD_BLOCK;
        if (r == 0)
        {
            c->closed = 1;
            break;
        }
        if (r < 0)
            return conn_fail(c, SSL_INVALID);
    }
    return 0;
}

static void take(ssl_conn *c, uint64_t *regs, int consume)
{
    uint8_t *buf = (uint8_t *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[3];
    size_t avail = c->plain_len - c->plain_off;
    size_t n = avail < len ? avail : len;
    if (n && buf)
    {
        memcpy(buf, c->plain + c->plain_off, n);
        written(buf, n);
    }
    if (consume)
    {
        c->plain_off += n;
        c->bytes_read += n;
    }
    put_u32(regs[2], (uint32_t)n);
}

void h_ssl_read(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    if (!guest(regs[1]) && regs[3])
    {
        ret(regs, SSL_INVALID);
        return;
    }
    uint32_t r = fill(c);
    if (r)
    {
        if (r != SSL_WOULD_BLOCK)
            plog("system ssl: read from %s failed (%#lx)", c->host, r);
        ret(regs, r);
        return;
    }
    take(c, regs, 1);
    if (c->closed && c->plain_off == c->plain_len && FIRST(h))
        plog("system ssl: %s reached the end of its stream", c->host);
    ret(regs, 0);
}

void h_ssl_peek(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    uint32_t r = fill(c);
    if (r)
    {
        if (r != SSL_WOULD_BLOCK)
            plog("system ssl: peek at %s failed (%#lx)", c->host, r);
        ret(regs, r);
        return;
    }
    take(c, regs, 0);
    ret(regs, 0);
}

void h_ssl_pending(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    if (c->state == ST_DONE && decrypt_buffered(c) == DECRYPT_ERROR)
        conn_fail(c, SSL_INVALID);
    uint32_t pending = (uint32_t)(c->plain_len - c->plain_off);
    put_u32(regs[1], pending);
    ret(regs, 0);
}

void h_ssl_write(uint64_t *regs, hook *h)
{
    ssl_conn *c = conn_get(regs, h);
    if (!c)
        return;
    const uint8_t *buf = (const uint8_t *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[3];
    if (c->state != ST_DONE)
    {
        plog("system ssl: %s before the handshake completed", h->name);
        ret(regs, c->state == ST_FAILED ? c->failure : SSL_INVALID);
        return;
    }
    if (!buf && len)
    {
        ret(regs, SSL_INVALID);
        return;
    }
    if (len == 0)
    {
        put_u32(regs[2], 0);
        ret(regs, 0);
        return;
    }
    SOCKET s = conn_socket(c);
    if (s == INVALID_SOCKET)
    {
        ret(regs, conn_fail(c, SSL_INVALID));
        return;
    }
    if (c->io_mode == IO_NONBLOCKING && net_wait((uintptr_t)s, POLLWRNORM, 0) == 0)
    {
        ret(regs, SSL_WOULD_BLOCK);
        return;
    }
    uint32_t chunk = len < c->sizes.cbMaximumMessage ? len : c->sizes.cbMaximumMessage;
    memcpy(c->out + c->sizes.cbHeader, buf, chunk);
    SecBuffer b[4] = {
        { c->sizes.cbHeader, SECBUFFER_STREAM_HEADER, c->out },
        { chunk, SECBUFFER_DATA, c->out + c->sizes.cbHeader },
        { c->sizes.cbTrailer, SECBUFFER_STREAM_TRAILER, c->out + c->sizes.cbHeader + chunk },
        { 0, SECBUFFER_EMPTY, NULL },
    };
    SecBufferDesc desc = { SECBUFFER_VERSION, 4, b };
    SECURITY_STATUS st = EncryptMessage(&c->sec, 0, &desc, 0);
    if (st != SEC_E_OK)
    {
        plog("system ssl: encrypting for %s failed (%#lx)", c->host, st);
        ret(regs, conn_fail(c, SSL_INVALID));
        return;
    }
    if (!send_all(c, c->out, (size_t)b[0].cbBuffer + b[1].cbBuffer + b[2].cbBuffer))
    {
        ret(regs, conn_fail(c, SSL_INVALID));
        return;
    }
    c->bytes_written += chunk;
    put_u32(regs[2], chunk);
    ret(regs, 0);
}
