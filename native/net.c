#include <winsock2.h>
#include <ws2tcpip.h>
#include <limits.h>
#include <stdio.h>
#include <string.h>
#include "hooks.h"

#define E_INTR 4
#define E_IO 5
#define E_BADF 9
#define E_AGAIN 11
#define E_ACCES 13
#define E_FAULT 14
#define E_INVAL 22
#define E_MFILE 24
#define E_NOTSOCK 88
#define E_DESTADDRREQ 89
#define E_MSGSIZE 90
#define E_PROTOTYPE 91
#define E_NOPROTOOPT 92
#define E_PROTONOSUPPORT 93
#define E_OPNOTSUPP 95
#define E_AFNOSUPPORT 97
#define E_ADDRINUSE 98
#define E_ADDRNOTAVAIL 99
#define E_NETDOWN 100
#define E_NETUNREACH 101
#define E_NETRESET 102
#define E_CONNABORTED 103
#define E_CONNRESET 104
#define E_NOBUFS 105
#define E_ISCONN 106
#define E_NOTCONN 107
#define E_SHUTDOWN 108
#define E_TIMEDOUT 110
#define E_CONNREFUSED 111
#define E_HOSTUNREACH 113
#define E_ALREADY 114
#define E_INPROGRESS 115

#define G_AF_INET 2
#define G_AF_INET6 0x1C
#define G_SOL_SOCKET 0xFFFF
#define G_IPPROTO_TCP 6
#define G_SOCK_NONBLOCK 0x20000000
#define G_SOCK_FLAGS 0x30000000
#define G_F_GETFD 1
#define G_F_SETFD 2
#define G_F_GETFL 3
#define G_F_SETFL 4
#define G_O_RDWR 2
#define G_O_NONBLOCK 0x800
#define G_MSG_OOB 0x1
#define G_MSG_PEEK 0x2
#define G_MSG_DONTROUTE 0x4
#define G_MSG_WAITALL 0x40
#define G_MSG_DONTWAIT 0x80
#define G_MSG_NOSIGNAL 0x20000
#define G_POLLIN 0x1
#define G_POLLPRI 0x2
#define G_POLLOUT 0x4
#define G_POLLERR 0x8
#define G_POLLHUP 0x10
#define G_POLLNVAL 0x20
#define G_POLLRDNORM 0x40
#define G_POLLRDBAND 0x80
#define G_POLLWRNORM 0x100
#define G_EFD_SEMAPHORE 0x1
#define G_EFD_NONBLOCK 0x4

#define MARKER_ADDR 0x7F4E4F01u
#define MARKER_PORT 443
#define FD_BASE 3
#define FD_MAX 1024
#define POLL_STACK 64
#define HOLD_MAX_MS 150000ULL
#define HOLD_SLICE_MS 100

enum { FD_FREE, FD_SOCKET, FD_EVENT };

typedef struct gfd
{
    int type;
    SOCKET s;
    SOCKET w;
    int nonblock;
    int semaphore;
    int signaled;
    uint64_t counter;
    SRWLOCK lock;
    int rerouted;
    int held;
    int refused;
    ULONGLONG held_since;
    uint8_t peer[16];
} gfd;

static gfd g_fds[FD_MAX];
static SRWLOCK g_fds_lock = SRWLOCK_INIT;
static INIT_ONCE g_wsa_once = INIT_ONCE_STATIC_INIT;
static int g_wsa_ok;

static SRWLOCK g_noted_lock = SRWLOCK_INIT;
static uint32_t g_noted[128];
static int g_noted_count;

static BOOL CALLBACK wsa_start(PINIT_ONCE once, PVOID param, PVOID *context)
{
    (void)once;
    (void)param;
    (void)context;
    WSADATA data;
    int r = WSAStartup(MAKEWORD(2, 2), &data);
    g_wsa_ok = r == 0;
    plog(g_wsa_ok ? "sockets: Winsock started" : "sockets: WSAStartup failed (%d)", r);
    return TRUE;
}

static int wsa(void)
{
    InitOnceExecuteOnce(&g_wsa_once, wsa_start, NULL, NULL);
    return g_wsa_ok;
}

static int note_once(uint32_t key)
{
    int first = 1;
    AcquireSRWLockExclusive(&g_noted_lock);
    for (int i = 0; i < g_noted_count; i++)
        if (g_noted[i] == key)
            first = 0;
    if (first && g_noted_count < (int)(sizeof g_noted / sizeof g_noted[0]))
        g_noted[g_noted_count++] = key;
    ReleaseSRWLockExclusive(&g_noted_lock);
    return first;
}

static int map_wsa(int e)
{
    switch (e)
    {
    case 0: return 0;
    case WSAEINTR: return E_INTR;
    case WSAEBADF: return E_BADF;
    case WSAEACCES: return E_ACCES;
    case WSAEFAULT: return E_FAULT;
    case WSAEINVAL: return E_INVAL;
    case WSAEMFILE: return E_MFILE;
    case WSAEWOULDBLOCK: return E_AGAIN;
    case WSAEINPROGRESS: return E_INPROGRESS;
    case WSAEALREADY: return E_ALREADY;
    case WSAENOTSOCK: return E_NOTSOCK;
    case WSAEDESTADDRREQ: return E_DESTADDRREQ;
    case WSAEMSGSIZE: return E_MSGSIZE;
    case WSAEPROTOTYPE: return E_PROTOTYPE;
    case WSAENOPROTOOPT: return E_NOPROTOOPT;
    case WSAEPROTONOSUPPORT: return E_PROTONOSUPPORT;
    case WSAEOPNOTSUPP: return E_OPNOTSUPP;
    case WSAEAFNOSUPPORT: return E_AFNOSUPPORT;
    case WSAEADDRINUSE: return E_ADDRINUSE;
    case WSAEADDRNOTAVAIL: return E_ADDRNOTAVAIL;
    case WSAENETDOWN: return E_NETDOWN;
    case WSAENETUNREACH: return E_NETUNREACH;
    case WSAENETRESET: return E_NETRESET;
    case WSAECONNABORTED: return E_CONNABORTED;
    case WSAECONNRESET: return E_CONNRESET;
    case WSAENOBUFS: return E_NOBUFS;
    case WSAEISCONN: return E_ISCONN;
    case WSAENOTCONN: return E_NOTCONN;
    case WSAESHUTDOWN: return E_SHUTDOWN;
    case WSAETIMEDOUT: return E_TIMEDOUT;
    case WSAECONNREFUSED: return E_CONNREFUSED;
    case WSAEHOSTUNREACH: return E_HOSTUNREACH;
    default: return E_IO;
    }
}

static void fail(uint64_t *regs, int e)
{
    guest_errno_set(regs, e);
    ret(regs, -1);
}

static void fail_wsa(uint64_t *regs)
{
    fail(regs, map_wsa(WSAGetLastError()));
}

static int fd_alloc(int type, SOCKET s, SOCKET w, int nonblock)
{
    int fd = -1;
    AcquireSRWLockExclusive(&g_fds_lock);
    for (int i = 0; i < FD_MAX; i++)
    {
        if (g_fds[i].type != FD_FREE)
            continue;
        gfd *f = &g_fds[i];
        memset(f, 0, sizeof *f);
        f->type = type;
        f->s = s;
        f->w = w;
        f->nonblock = nonblock;
        fd = i + FD_BASE;
        break;
    }
    ReleaseSRWLockExclusive(&g_fds_lock);
    return fd;
}

static gfd *fd_get(int fd)
{
    if (fd < FD_BASE || fd >= FD_BASE + FD_MAX)
        return NULL;
    gfd *f = &g_fds[fd - FD_BASE];
    return f->type == FD_FREE ? NULL : f;
}

static gfd *sock_get(uint64_t *regs, int fd)
{
    gfd *f = fd_get(fd);
    if (!f)
    {
        fail(regs, E_BADF);
        return NULL;
    }
    if (f->type != FD_SOCKET)
    {
        fail(regs, E_NOTSOCK);
        return NULL;
    }
    return f;
}

static void to_bsd(const struct sockaddr_in *in, uint8_t out[16])
{
    memset(out, 0, 16);
    out[0] = 16;
    out[1] = G_AF_INET;
    memcpy(out + 2, &in->sin_port, 2);
    memcpy(out + 4, &in->sin_addr, 4);
}

static void put_addr(uint64_t addr_guest, uint64_t len_guest, const uint8_t bsd[16])
{
    uint8_t *addr = (uint8_t *)guest(addr_guest);
    uint32_t *len = (uint32_t *)guest(len_guest);
    if (!addr || !len)
        return;
    uint32_t n = *len < 16 ? *len : 16;
    memcpy(addr, bsd, n);
    written(addr, n);
    *len = 16;
    written(len, sizeof *len);
}

static int set_nonblock(SOCKET s, int on)
{
    u_long mode = on ? 1 : 0;
    return ioctlsocket(s, FIONBIO, &mode) == 0;
}

static int wait_socket(SOCKET s, short events, int timeout)
{
    WSAPOLLFD p = { s, events, 0 };
    int away = timeout != 0;
    if (away)
        rt_vcore_away();
    int r = WSAPoll(&p, 1, timeout);
    if (away)
        rt_vcore_back();
    return r;
}

int net_wait(uintptr_t s, short events, int timeout)
{
    return wait_socket((SOCKET)s, events, timeout);
}

uintptr_t net_socket(int fd)
{
    AcquireSRWLockShared(&g_fds_lock);
    gfd *f = fd_get(fd);
    SOCKET s = f && f->type == FD_SOCKET ? f->s : INVALID_SOCKET;
    ReleaseSRWLockShared(&g_fds_lock);
    return (uintptr_t)s;
}

int net_close(int fd)
{
    AcquireSRWLockExclusive(&g_fds_lock);
    gfd *f = fd_get(fd);
    SOCKET s = INVALID_SOCKET, w = INVALID_SOCKET;
    int held = 0;
    ULONGLONG since = 0;
    if (f)
    {
        s = f->s;
        w = f->w;
        held = f->held;
        since = f->held_since;
        f->type = FD_FREE;
    }
    ReleaseSRWLockExclusive(&g_fds_lock);
    if (!f)
        return 0;
    if (held)
        plog("route: fd %d closed while held (%llu ms)", fd, GetTickCount64() - since);
    closesocket(s);
    if (w != INVALID_SOCKET)
        closesocket(w);
    return 1;
}

void h_sock_init(uint64_t *regs, hook *h)
{
    (void)h;
    wsa();
    ret(regs, 0);
}

static int loopback_pair(SOCKET *r, SOCKET *w)
{
    SOCKET listener = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (listener == INVALID_SOCKET)
        return 0;
    struct sockaddr_in a = { 0 };
    a.sin_family = AF_INET;
    a.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    int alen = sizeof a;
    SOCKET c = INVALID_SOCKET, s = INVALID_SOCKET;
    if (bind(listener, (struct sockaddr *)&a, sizeof a) || listen(listener, 1)
        || getsockname(listener, (struct sockaddr *)&a, &alen))
        goto fail;
    c = WSASocketW(AF_INET, SOCK_STREAM, IPPROTO_TCP, NULL, 0, WSA_FLAG_OVERLAPPED | WSA_FLAG_NO_HANDLE_INHERIT);
    if (c == INVALID_SOCKET || connect(c, (struct sockaddr *)&a, sizeof a))
        goto fail;
    s = accept(listener, NULL, NULL);
    if (s == INVALID_SOCKET)
        goto fail;
    closesocket(listener);
    BOOL on = TRUE;
    setsockopt(c, IPPROTO_TCP, TCP_NODELAY, (const char *)&on, sizeof on);
    set_nonblock(s, 1);
    *r = s;
    *w = c;
    return 1;
fail:
    if (c != INVALID_SOCKET)
        closesocket(c);
    closesocket(listener);
    return 0;
}

void h_eventfd(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t initval = regs[0];
    uint32_t flags = (uint32_t)regs[1];
    SOCKET r, w;
    if (!wsa() || !loopback_pair(&r, &w))
    {
        plog("eventfd: cannot create the loopback pair (%d)", WSAGetLastError());
        fail(regs, E_MFILE);
        return;
    }
    int fd = fd_alloc(FD_EVENT, r, w, (flags & G_EFD_NONBLOCK) != 0);
    if (fd < 0)
    {
        closesocket(r);
        closesocket(w);
        fail(regs, E_MFILE);
        return;
    }
    gfd *f = fd_get(fd);
    f->semaphore = (flags & G_EFD_SEMAPHORE) != 0;
    f->counter = initval;
    if (initval)
    {
        send(w, "x", 1, 0);
        f->signaled = 1;
    }
    if (flags & ~(G_EFD_SEMAPHORE | G_EFD_NONBLOCK | 0x2u))
        plog("eventfd: unrecognised flags %#x", flags);
    ret(regs, fd);
}

static void drain(SOCKET s)
{
    char sink[64];
    while (recv(s, sink, sizeof sink, 0) > 0)
    {
    }
}

void h_eventfd_read(uint64_t *regs, hook *h)
{
    (void)h;
    int fd = reg_int(regs, 0);
    uint64_t *value = (uint64_t *)guest(regs[1]);
    gfd *f = fd_get(fd);
    if (!f || f->type != FD_EVENT)
    {
        fail(regs, E_BADF);
        return;
    }
    if (!value)
    {
        fail(regs, E_FAULT);
        return;
    }
    for (;;)
    {
        AcquireSRWLockExclusive(&f->lock);
        if (f->counter)
        {
            uint64_t v = f->semaphore ? 1 : f->counter;
            f->counter -= v;
            if (!f->counter && f->signaled)
            {
                drain(f->s);
                f->signaled = 0;
            }
            ReleaseSRWLockExclusive(&f->lock);
            *value = v;
            written(value, sizeof *value);
            ret(regs, 0);
            return;
        }
        int nonblock = f->nonblock;
        ReleaseSRWLockExclusive(&f->lock);
        if (nonblock)
        {
            fail(regs, E_AGAIN);
            return;
        }
        if (wait_socket(f->s, POLLRDNORM, -1) < 0)
        {
            fail_wsa(regs);
            return;
        }
    }
}

void h_eventfd_write(uint64_t *regs, hook *h)
{
    (void)h;
    int fd = reg_int(regs, 0);
    uint64_t v = regs[1];
    gfd *f = fd_get(fd);
    if (!f || f->type != FD_EVENT)
    {
        fail(regs, E_BADF);
        return;
    }
    if (v == UINT64_MAX)
    {
        fail(regs, E_INVAL);
        return;
    }
    AcquireSRWLockExclusive(&f->lock);
    f->counter += v;
    if (f->counter && !f->signaled)
    {
        send(f->w, "x", 1, 0);
        f->signaled = 1;
    }
    ReleaseSRWLockExclusive(&f->lock);
    ret(regs, 0);
}

void h_socket(uint64_t *regs, hook *h)
{
    (void)h;
    int domain = reg_int(regs, 0);
    int type = reg_int(regs, 1);
    int protocol = reg_int(regs, 2);
    if (domain != G_AF_INET)
    {
        if (domain != G_AF_INET6 && note_once(0x10000000u | (uint32_t)domain))
            plog("sockets: address family %d refused", domain);
        fail(regs, E_AFNOSUPPORT);
        return;
    }
    int base = type & ~G_SOCK_FLAGS;
    if (base != SOCK_STREAM && base != SOCK_DGRAM)
    {
        plog("sockets: socket type %#x refused", type);
        fail(regs, E_PROTONOSUPPORT);
        return;
    }
    if (!wsa())
    {
        fail(regs, E_NETDOWN);
        return;
    }
    SOCKET s = WSASocketW(AF_INET, base, protocol, NULL, 0, WSA_FLAG_OVERLAPPED | WSA_FLAG_NO_HANDLE_INHERIT);
    if (s == INVALID_SOCKET)
    {
        fail_wsa(regs);
        return;
    }
    int nonblock = (type & G_SOCK_NONBLOCK) != 0;
    if (nonblock)
        set_nonblock(s, 1);
    int fd = fd_alloc(FD_SOCKET, s, INVALID_SOCKET, nonblock);
    if (fd < 0)
    {
        closesocket(s);
        fail(regs, E_MFILE);
        return;
    }
    ret(regs, fd);
}

void h_close(uint64_t *regs, hook *h)
{
    (void)h;
    if (!net_close(reg_int(regs, 0)))
    {
        fail(regs, E_BADF);
        return;
    }
    ret(regs, 0);
}

static int standin_listening(void)
{
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\OcarinaNotes.Standin.%d", g_settings.standin_port);
    HANDLE e = OpenEventW(SYNCHRONIZE, FALSE, name);
    if (e)
    {
        CloseHandle(e);
        return 1;
    }
    DWORD error = GetLastError();
    if (error == ERROR_FILE_NOT_FOUND)
        return 0;
    if (note_once(0x50000000u | (error & 0x0FFFFFFFu)))
        plog("route: cannot tell whether the stand-in is listening (%lu); connecting as usual", error);
    return -1;
}

static struct sockaddr_in standin_addr(void)
{
    struct sockaddr_in to = { 0 };
    to.sin_family = AF_INET;
    to.sin_port = htons((u_short)g_settings.standin_port);
    to.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    return to;
}

static void hold_release(int fd, gfd *f, ULONGLONG now)
{
    struct sockaddr_in to = standin_addr();
    int r = connect(f->s, (struct sockaddr *)&to, sizeof to);
    int e = r ? WSAGetLastError() : 0;
    f->held = 0;
    plog("route: fd %d released: the stand-in is listening (held %llu ms)", fd, now - f->held_since);
    if (r && e != WSAEWOULDBLOCK)
    {
        plog("route: fd %d connect failed (%d)", fd, e);
        f->refused = map_wsa(e);
    }
}

static int holds_update(const uint8_t *fds, uint64_t nfds)
{
    int any = 0;
    AcquireSRWLockShared(&g_fds_lock);
    for (uint64_t i = 0; i < nfds && !any; i++)
    {
        gfd *f = fd_get(*(const int *)(fds + i * 8));
        any = f && f->held;
    }
    ReleaseSRWLockShared(&g_fds_lock);
    if (!any)
        return 0;
    int listening = standin_listening() != 0;
    ULONGLONG now = GetTickCount64();
    int held = 0;
    AcquireSRWLockExclusive(&g_fds_lock);
    for (uint64_t i = 0; i < nfds; i++)
    {
        int fd = *(const int *)(fds + i * 8);
        gfd *f = fd_get(fd);
        if (!f || f->type != FD_SOCKET || !f->held)
            continue;
        if (listening)
            hold_release(fd, f, now);
        else if (now - f->held_since >= HOLD_MAX_MS)
        {
            f->held = 0;
            f->refused = E_CONNREFUSED;
            plog("route: fd %d refused: held %llu s with the stand-in not listening", fd, HOLD_MAX_MS / 1000);
        }
        else
            held++;
    }
    ReleaseSRWLockExclusive(&g_fds_lock);
    return held;
}

void h_connect(uint64_t *regs, hook *h)
{
    (void)h;
    int fd = reg_int(regs, 0);
    const uint8_t *addr = (const uint8_t *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[2];
    gfd *f = sock_get(regs, fd);
    if (!f)
        return;
    if (!addr || len < 8)
    {
        fail(regs, E_INVAL);
        return;
    }
    uint16_t port = (uint16_t)(addr[2] << 8 | addr[3]);
    uint32_t ip = (uint32_t)addr[4] << 24 | (uint32_t)addr[5] << 16 | (uint32_t)addr[6] << 8 | addr[7];
    if (addr[1] != G_AF_INET || ip != MARKER_ADDR || port != MARKER_PORT || g_settings.standin_port <= 0)
    {
        plog("route: fd %d to %u.%u.%u.%u:%u (family %u) refused", fd, addr[4], addr[5], addr[6], addr[7], port, addr[1]);
        fail(regs, E_CONNREFUSED);
        return;
    }
    if (f->held)
    {
        fail(regs, E_ALREADY);
        return;
    }
    struct sockaddr_in to = standin_addr();
    memcpy(f->peer, addr, 16 <= len ? 16 : len);
    f->peer[0] = 16;
    f->rerouted = 1;
    f->refused = 0;
    plog("route: fd %d to 127.78.79.1:443 rerouted to 127.0.0.1:%d", fd, g_settings.standin_port);
    if (f->nonblock && standin_listening() == 0)
    {
        AcquireSRWLockExclusive(&g_fds_lock);
        f->held = 1;
        f->held_since = GetTickCount64();
        ReleaseSRWLockExclusive(&g_fds_lock);
        plog("route: fd %d held: the stand-in is not listening", fd);
        fail(regs, E_INPROGRESS);
        return;
    }
    int away = !f->nonblock;
    if (away)
        rt_vcore_away();
    int r = connect(f->s, (struct sockaddr *)&to, sizeof to);
    int e = r ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (r == 0)
    {
        ret(regs, 0);
        return;
    }
    if (e != WSAEWOULDBLOCK)
        plog("route: fd %d connect failed (%d)", fd, e);
    fail(regs, e == WSAEWOULDBLOCK ? E_INPROGRESS : map_wsa(e));
}

void h_shutdown(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    if (shutdown(f->s, reg_int(regs, 1)))
        fail_wsa(regs);
    else
        ret(regs, 0);
}

void h_bind(uint64_t *regs, hook *h)
{
    (void)h;
    int fd = reg_int(regs, 0);
    const uint8_t *addr = (const uint8_t *)guest(regs[1]);
    uint32_t len = (uint32_t)regs[2];
    gfd *f = sock_get(regs, fd);
    if (!f)
        return;
    if (!addr || len < 8)
    {
        fail(regs, E_INVAL);
        return;
    }
    if (addr[1] != G_AF_INET)
    {
        fail(regs, E_AFNOSUPPORT);
        return;
    }
    struct sockaddr_in local = { 0 };
    local.sin_family = AF_INET;
    memcpy(&local.sin_port, addr + 2, 2);
    local.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    plog("route: fd %d bind %u.%u.%u.%u:%u confined to 127.0.0.1", fd, addr[4], addr[5], addr[6], addr[7],
        (unsigned)(addr[2] << 8 | addr[3]));
    if (bind(f->s, (struct sockaddr *)&local, sizeof local))
        fail_wsa(regs);
    else
        ret(regs, 0);
}

void h_listen(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    if (listen(f->s, reg_int(regs, 1)))
        fail_wsa(regs);
    else
        ret(regs, 0);
}

void h_accept(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    struct sockaddr_in from;
    int flen = sizeof from;
    int away = !f->nonblock;
    if (away)
        rt_vcore_away();
    SOCKET s = accept(f->s, (struct sockaddr *)&from, &flen);
    int e = s == INVALID_SOCKET ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (s == INVALID_SOCKET)
    {
        fail(regs, map_wsa(e));
        return;
    }
    set_nonblock(s, 0);
    int fd = fd_alloc(FD_SOCKET, s, INVALID_SOCKET, 0);
    if (fd < 0)
    {
        closesocket(s);
        fail(regs, E_MFILE);
        return;
    }
    uint8_t bsd[16];
    to_bsd(&from, bsd);
    put_addr(regs[1], regs[2], bsd);
    ret(regs, fd);
}

static short poll_to_host(short g)
{
    short e = 0;
    if (g & (G_POLLIN | G_POLLRDNORM))
        e |= POLLRDNORM;
    if (g & G_POLLRDBAND)
        e |= POLLRDBAND;
    if (g & (G_POLLOUT | G_POLLWRNORM))
        e |= POLLWRNORM;
    return e;
}

static short poll_to_guest(short host, short asked)
{
    short g = 0;
    if (host & POLLRDNORM)
        g |= (asked & (G_POLLIN | G_POLLRDNORM)) ? (asked & (G_POLLIN | G_POLLRDNORM)) : G_POLLIN;
    if (host & POLLRDBAND)
        g |= G_POLLRDBAND;
    if (host & POLLWRNORM)
        g |= (asked & (G_POLLOUT | G_POLLWRNORM)) ? (asked & (G_POLLOUT | G_POLLWRNORM)) : G_POLLOUT;
    if (host & POLLERR)
        g |= G_POLLERR;
    if (host & POLLHUP)
        g |= G_POLLHUP;
    if (host & POLLNVAL)
        g |= G_POLLNVAL;
    return g;
}

void h_poll(uint64_t *regs, hook *h)
{
    (void)h;
    uint8_t *fds = (uint8_t *)guest(regs[0]);
    uint64_t nfds = regs[1];
    int timeout = reg_int(regs, 2);
    if (nfds > 4096 || (nfds && !fds))
    {
        fail(regs, E_INVAL);
        return;
    }
    WSAPOLLFD stack[POLL_STACK];
    WSAPOLLFD *host = nfds <= POLL_STACK ? stack : (WSAPOLLFD *)HeapAlloc(GetProcessHeap(), 0, nfds * sizeof *host);
    if (!host)
    {
        fail(regs, E_NOBUFS);
        return;
    }
    ULONGLONG start = GetTickCount64();
    int held = holds_update(fds, nfds);
    int valid, invalid, refused;
    for (;;)
    {
        valid = 0;
        invalid = 0;
        refused = 0;
        for (uint64_t i = 0; i < nfds; i++)
        {
            int gfdn = *(int *)(fds + i * 8);
            short asked = *(short *)(fds + i * 8 + 4);
            host[i].fd = INVALID_SOCKET;
            host[i].events = 0;
            host[i].revents = 0;
            if (gfdn < 0)
                continue;
            gfd *f = fd_get(gfdn);
            if (!f)
            {
                invalid++;
                continue;
            }
            if (f->held)
                continue;
            if (f->refused)
            {
                refused++;
                continue;
            }
            host[i].fd = f->s;
            host[i].events = poll_to_host(asked);
            valid++;
        }
        ULONGLONG elapsed = GetTickCount64() - start;
        int remaining = timeout < 0 ? -1 : elapsed >= (ULONGLONG)timeout ? 0 : timeout - (int)elapsed;
        int wait = invalid || refused ? 0 : remaining;
        if (held && (wait < 0 || wait > HOLD_SLICE_MS))
            wait = HOLD_SLICE_MS;
        int r = 0;
        if (valid)
        {
            int away = wait != 0;
            if (away)
                rt_vcore_away();
            r = WSAPoll(host, (ULONG)nfds, wait);
            int e = r < 0 ? WSAGetLastError() : 0;
            if (away)
                rt_vcore_back();
            if (r < 0)
            {
                if (host != stack)
                    HeapFree(GetProcessHeap(), 0, host);
                fail(regs, map_wsa(e));
                return;
            }
        }
        else if (wait != 0)
        {
            rt_vcore_away();
            Sleep(wait < 0 ? INFINITE : (DWORD)wait);
            rt_vcore_back();
        }
        if (r > 0 || invalid || refused || !held || remaining == 0)
            break;
        if (timeout >= 0 && GetTickCount64() - start >= (ULONGLONG)timeout)
            break;
        held = holds_update(fds, nfds);
    }
    int ready = 0;
    for (uint64_t i = 0; i < nfds; i++)
    {
        int gfdn = *(int *)(fds + i * 8);
        short asked = *(short *)(fds + i * 8 + 4);
        short *revents = (short *)(fds + i * 8 + 6);
        gfd *f = gfdn >= 0 ? fd_get(gfdn) : NULL;
        if (gfdn < 0)
            *revents = 0;
        else if (!f)
            *revents = G_POLLNVAL;
        else if (f->held && host[i].fd == INVALID_SOCKET)
            *revents = 0;
        else if (f->refused && host[i].fd == INVALID_SOCKET)
            *revents = (short)(G_POLLERR | ((asked & (G_POLLOUT | G_POLLWRNORM)) ? (asked & (G_POLLOUT | G_POLLWRNORM)) : G_POLLOUT));
        else if (host[i].fd == INVALID_SOCKET)
            *revents = 0;
        else
            *revents = host[i].revents ? poll_to_guest(host[i].revents, asked) : 0;
        ready += *revents != 0;
    }
    if (nfds)
        written(fds, (size_t)nfds * 8);
    if (host != stack)
        HeapFree(GetProcessHeap(), 0, host);
    ret(regs, ready);
}

static int msg_flags(int g, int *dontwait)
{
    int w = 0;
    *dontwait = (g & G_MSG_DONTWAIT) != 0;
    if (g & G_MSG_OOB)
        w |= MSG_OOB;
    if (g & G_MSG_PEEK)
        w |= MSG_PEEK;
    if (g & G_MSG_DONTROUTE)
        w |= MSG_DONTROUTE;
    if (g & G_MSG_WAITALL)
        w |= MSG_WAITALL;
    int known = G_MSG_OOB | G_MSG_PEEK | G_MSG_DONTROUTE | G_MSG_WAITALL | G_MSG_DONTWAIT | G_MSG_NOSIGNAL;
    if ((g & ~known) && note_once(0x20000000u | (uint32_t)(g & ~known)))
        plog("sockets: ignoring message flags %#x", g & ~known);
    return w;
}

static int io_begin(uint64_t *regs, gfd *f, int dontwait, short events)
{
    if (dontwait && !f->nonblock)
    {
        int r = wait_socket(f->s, events, 0);
        if (r == 0)
        {
            fail(regs, E_AGAIN);
            return -1;
        }
        return 0;
    }
    if (f->nonblock)
        return 0;
    rt_vcore_away();
    return 1;
}

void h_send(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    const char *buf = (const char *)guest(regs[1]);
    uint64_t len = regs[2];
    int dontwait;
    int flags = msg_flags(reg_int(regs, 3), &dontwait);
    if (len > INT_MAX)
        len = INT_MAX;
    int away = io_begin(regs, f, dontwait, POLLWRNORM);
    if (away < 0)
        return;
    int r = send(f->s, buf, (int)len, flags);
    int e = r < 0 ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (r < 0)
        fail(regs, map_wsa(e));
    else
        ret(regs, r);
}

void h_recv(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    char *buf = (char *)guest(regs[1]);
    uint64_t len = regs[2];
    int dontwait;
    int flags = msg_flags(reg_int(regs, 3), &dontwait);
    if (len > INT_MAX)
        len = INT_MAX;
    int away = io_begin(regs, f, dontwait, POLLRDNORM);
    if (away < 0)
        return;
    int r = recv(f->s, buf, (int)len, flags);
    int e = r < 0 ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (r < 0)
    {
        fail(regs, map_wsa(e));
        return;
    }
    written(buf, (size_t)r);
    ret(regs, r);
}

#define MSG_IOV_MAX 64

static int gather(uint8_t *msg, WSABUF *bufs)
{
    const uint8_t *iov = (const uint8_t *)guest(*(uint64_t *)(msg + 0x10));
    int count = *(int *)(msg + 0x18);
    if (count < 0 || count > MSG_IOV_MAX || (count && !iov))
        return -1;
    for (int i = 0; i < count; i++)
    {
        uint64_t len = *(const uint64_t *)(iov + i * 16 + 8);
        bufs[i].buf = (char *)guest(*(const uint64_t *)(iov + i * 16));
        bufs[i].len = len > ULONG_MAX ? ULONG_MAX : (ULONG)len;
    }
    return count;
}

void h_sendmsg(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    uint8_t *msg = (uint8_t *)guest(regs[1]);
    WSABUF bufs[MSG_IOV_MAX];
    int count = msg ? gather(msg, bufs) : -1;
    if (count < 0)
    {
        fail(regs, E_INVAL);
        return;
    }
    int dontwait;
    int flags = msg_flags(reg_int(regs, 2), &dontwait);
    int away = io_begin(regs, f, dontwait, POLLWRNORM);
    if (away < 0)
        return;
    DWORD sent = 0;
    int r = WSASend(f->s, bufs, (DWORD)count, &sent, (DWORD)flags, NULL, NULL);
    int e = r ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (r)
        fail(regs, map_wsa(e));
    else
        ret(regs, sent);
}

void h_recvmsg(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    uint8_t *msg = (uint8_t *)guest(regs[1]);
    WSABUF bufs[MSG_IOV_MAX];
    int count = msg ? gather(msg, bufs) : -1;
    if (count < 0)
    {
        fail(regs, E_INVAL);
        return;
    }
    int dontwait;
    DWORD flags = (DWORD)msg_flags(reg_int(regs, 2), &dontwait);
    int away = io_begin(regs, f, dontwait, POLLRDNORM);
    if (away < 0)
        return;
    DWORD got = 0;
    int r = WSARecv(f->s, bufs, (DWORD)count, &got, &flags, NULL, NULL);
    int e = r ? WSAGetLastError() : 0;
    if (away)
        rt_vcore_back();
    if (r)
    {
        fail(regs, map_wsa(e));
        return;
    }
    DWORD left = got;
    for (int i = 0; i < count && left; i++)
    {
        DWORD n = bufs[i].len < left ? bufs[i].len : left;
        written(bufs[i].buf, n);
        left -= n;
    }
    *(uint32_t *)(msg + 0x08) = 0;
    *(uint32_t *)(msg + 0x28) = 0;
    *(int *)(msg + 0x2C) = 0;
    written(msg, 0x30);
    ret(regs, got);
}

void h_fcntl(uint64_t *regs, hook *h)
{
    (void)h;
    int fd = reg_int(regs, 0);
    int cmd = reg_int(regs, 1);
    int arg = reg_int(regs, 2);
    gfd *f = fd_get(fd);
    if (!f)
    {
        fail(regs, E_BADF);
        return;
    }
    switch (cmd)
    {
    case G_F_GETFL:
        ret(regs, G_O_RDWR | (f->nonblock ? G_O_NONBLOCK : 0));
        return;
    case G_F_SETFL:
    {
        int on = (arg & G_O_NONBLOCK) != 0;
        if (f->type == FD_SOCKET && !set_nonblock(f->s, on))
        {
            fail_wsa(regs);
            return;
        }
        f->nonblock = on;
        ret(regs, 0);
        return;
    }
    case G_F_GETFD:
    case G_F_SETFD:
        ret(regs, 0);
        return;
    default:
        if (note_once(0x30000000u | (uint32_t)cmd))
            plog("sockets: fcntl command %d accepted as a no-op", cmd);
        ret(regs, 0);
    }
}

static int timeval_ms(const uint8_t *val, uint32_t len, DWORD *ms)
{
    int64_t sec, usec;
    if (len >= 16)
    {
        sec = *(const int64_t *)val;
        usec = *(const int64_t *)(val + 8);
    }
    else if (len >= 8)
    {
        sec = *(const int32_t *)val;
        usec = *(const int32_t *)(val + 4);
    }
    else
        return 0;
    int64_t total = sec * 1000 + usec / 1000;
    *ms = total < 0 ? 0 : total > 0x7FFFFFFF ? 0x7FFFFFFF : (DWORD)total;
    return 1;
}

static void noop_option(uint64_t *regs, int level, int opt, const char *verb)
{
    if (note_once(0x40000000u ^ ((uint32_t)level << 16) ^ (uint32_t)opt))
        plog("sockets: %s option level %#x option %#x accepted as a no-op", verb, level, opt);
    ret(regs, 0);
}

void h_setsockopt(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = fd_get(reg_int(regs, 0));
    int level = reg_int(regs, 1);
    int opt = reg_int(regs, 2);
    const uint8_t *val = (const uint8_t *)guest(regs[3]);
    uint32_t len = (uint32_t)regs[4];
    if (!f)
    {
        fail(regs, E_BADF);
        return;
    }
    if (f->type != FD_SOCKET)
    {
        noop_option(regs, level, opt, "eventfd set");
        return;
    }
    int r;
    if (level == G_SOL_SOCKET)
    {
        switch (opt)
        {
        case SO_REUSEADDR:
        case SO_KEEPALIVE:
        case SO_BROADCAST:
        case SO_OOBINLINE:
        case SO_SNDBUF:
        case SO_RCVBUF:
            if (!val || len < 4)
            {
                fail(regs, E_INVAL);
                return;
            }
            r = setsockopt(f->s, SOL_SOCKET, opt, (const char *)val, 4);
            break;
        case SO_LINGER:
        {
            if (!val || len < 8)
            {
                fail(regs, E_INVAL);
                return;
            }
            struct linger l;
            l.l_onoff = (u_short)(*(const int *)val != 0);
            l.l_linger = (u_short)*(const int *)(val + 4);
            r = setsockopt(f->s, SOL_SOCKET, SO_LINGER, (const char *)&l, sizeof l);
            break;
        }
        case SO_SNDTIMEO:
        case SO_RCVTIMEO:
        {
            DWORD ms;
            if (!val || !timeval_ms(val, len, &ms))
            {
                fail(regs, E_INVAL);
                return;
            }
            r = setsockopt(f->s, SOL_SOCKET, opt, (const char *)&ms, sizeof ms);
            break;
        }
        default:
            noop_option(regs, level, opt, "set");
            return;
        }
    }
    else if (level == G_IPPROTO_TCP)
    {
        int host;
        switch (opt)
        {
        case 0x1: host = TCP_NODELAY; break;
        case 0x100: host = TCP_KEEPALIVE; break;
        case 0x200: host = TCP_KEEPINTVL; break;
        case 0x400: host = TCP_KEEPCNT; break;
        default:
            noop_option(regs, level, opt, "set");
            return;
        }
        if (!val || len < 4)
        {
            fail(regs, E_INVAL);
            return;
        }
        r = setsockopt(f->s, IPPROTO_TCP, host, (const char *)val, 4);
    }
    else
    {
        noop_option(regs, level, opt, "set");
        return;
    }
    if (r)
        fail_wsa(regs);
    else
        ret(regs, 0);
}

void h_getsockopt(uint64_t *regs, hook *h)
{
    (void)h;
    gfd *f = fd_get(reg_int(regs, 0));
    int level = reg_int(regs, 1);
    int opt = reg_int(regs, 2);
    uint8_t *val = (uint8_t *)guest(regs[3]);
    uint32_t *len = (uint32_t *)guest(regs[4]);
    if (!f)
    {
        fail(regs, E_BADF);
        return;
    }
    if (!val || !len || *len < 4)
    {
        fail(regs, E_INVAL);
        return;
    }
    int value = 0;
    int passed = 0;
    if (f->type == FD_SOCKET && level == G_SOL_SOCKET && opt == SO_ERROR && (f->held || f->refused))
    {
        value = f->held ? 0 : f->refused;
        passed = 1;
    }
    else if (f->type == FD_SOCKET && level == G_SOL_SOCKET)
    {
        switch (opt)
        {
        case SO_ERROR:
        case SO_TYPE:
        case SO_REUSEADDR:
        case SO_KEEPALIVE:
        case SO_SNDBUF:
        case SO_RCVBUF:
        {
            int n = sizeof value;
            if (getsockopt(f->s, SOL_SOCKET, opt, (char *)&value, &n))
            {
                fail_wsa(regs);
                return;
            }
            if (opt == SO_ERROR)
                value = map_wsa(value);
            passed = 1;
            break;
        }
        }
    }
    else if (f->type == FD_SOCKET && level == G_IPPROTO_TCP && opt == 0x1)
    {
        int n = sizeof value;
        if (getsockopt(f->s, IPPROTO_TCP, TCP_NODELAY, (char *)&value, &n))
        {
            fail_wsa(regs);
            return;
        }
        passed = 1;
    }
    if (!passed)
    {
        uint32_t n = *len < 64 ? *len : 64;
        memset(val, 0, n);
        written(val, n);
        *len = n;
        written(len, sizeof *len);
        noop_option(regs, level, opt, "get");
        return;
    }
    memcpy(val, &value, 4);
    written(val, 4);
    *len = 4;
    written(len, sizeof *len);
    ret(regs, 0);
}

static void name_common(uint64_t *regs, int peer)
{
    gfd *f = sock_get(regs, reg_int(regs, 0));
    if (!f)
        return;
    uint8_t bsd[16];
    if (peer && f->rerouted)
    {
        memcpy(bsd, f->peer, 16);
    }
    else
    {
        struct sockaddr_in a;
        int n = sizeof a;
        int r = peer ? getpeername(f->s, (struct sockaddr *)&a, &n) : getsockname(f->s, (struct sockaddr *)&a, &n);
        if (r)
        {
            fail_wsa(regs);
            return;
        }
        to_bsd(&a, bsd);
    }
    put_addr(regs[1], regs[2], bsd);
    ret(regs, 0);
}

void h_getsockname(uint64_t *regs, hook *h)
{
    (void)h;
    name_common(regs, 0);
}

void h_getpeername(uint64_t *regs, hook *h)
{
    (void)h;
    name_common(regs, 1);
}

void h_get_errno(uint64_t *regs, hook *h)
{
    (void)h;
    ret(regs, guest_errno_get(regs));
}

void h_set_errno(uint64_t *regs, hook *h)
{
    (void)h;
    guest_errno_set(regs, reg_int(regs, 0));
    ret(regs, 0);
}
