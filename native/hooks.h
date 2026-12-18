#pragma once

#include <stdint.h>
#include "proxy.h"

typedef struct hook hook;
typedef void (*handler_fn)(uint64_t *regs, hook *h);

enum { KIND_IMPORT = 1, KIND_FUNCTION = 2, KIND_HELPER = 3, KIND_HOST = 4, KIND_NATIVE = 5 };
enum { GROUP_NONE = 0, GROUP_READER = 1, GROUP_TAB = 2, GROUP_PHOTO = 3, GROUP_SAVES = 4, GROUPS = 5 };

struct hook
{
    const char *name;
    handler_fn fn;
    int kind;
    int unverified;
    uint32_t rva;
    uint32_t extent;
    uint16_t type;
    int16_t section;
    int found;
    int duplicate;
    volatile LONG seen;
    const char *symbol;
    char resolved[24];
    int through;
    int optional;
    int repair;
    int skipped;
    uint32_t moved;
    void (*original)(uint64_t *regs);
    const void *native;
    int triforce;
    int group;
};

#define GUEST_BASE 0x100000000000ULL
#define REG_TPIDRRO (0x318 / 8)
#define REG_S0 (0x110 / 8)
#define ERRNO_OFFSET 0x1d8
#define TP_SLOT 0x1f0
#define VK_SET_OPTION 0xe8
#define GAME_MODULE_OFFSET 0x40
#define GAME_MODULE_SIZE 32

static __inline void *guest(uint64_t address)
{
    return address ? (void *)(GUEST_BASE + address) : NULL;
}

static __inline int reg_int(uint64_t *regs, int n)
{
    return (int)(uint32_t)regs[n];
}

static __inline void ret(uint64_t *regs, int64_t value)
{
    regs[0] = (uint64_t)value;
}

extern int (*rt_vcore_away)(void);
extern void (*rt_vcore_back)(void);
extern void (*rt_mark_written)(void *host, size_t len);
extern uint64_t (*rt_sys_alloc)(uint64_t size, uint64_t align);
extern void (*rt_create_system_event)(uint64_t *regs);
extern void (*rt_signal_system_event)(uint64_t *regs);

void hooks_install(HINSTANCE self);
int hooks_prepare(const wchar_t *path, const uint8_t *base);
void hooks_report(int installed);
int guest_known_game(const wchar_t *runtime);
int coff_resolve(const wchar_t *path, hook *wanted, size_t count);
int coff_guest_functions(const wchar_t *path, uint64_t **out, size_t *count);
int guest_resolve(const wchar_t *runtime, hook *wanted, size_t count);

int net_wait(uintptr_t s, short events, int timeout);
uintptr_t net_socket(int fd);
int net_close(int fd);
const uint8_t *trust_ca(uint32_t *size);

void guest_errno_set(uint64_t *regs, int value);
int guest_errno_get(uint64_t *regs);
void written(void *host, size_t len);

void h_ok(uint64_t *regs, hook *h);
void h_true(uint64_t *regs, hook *h);
void h_nifm_submit(uint64_t *regs, hook *h);
void h_account_token(uint64_t *regs, hook *h);
void h_trust_size(uint64_t *regs, hook *h);
void h_trust_certs(uint64_t *regs, hook *h);
void h_ssl_fail(uint64_t *regs, hook *h);

void h_ssl_ctx_ctor(uint64_t *regs, hook *h);
void h_ssl_ctx_dtor(uint64_t *regs, hook *h);
void h_ssl_ctx_create(uint64_t *regs, hook *h);
void h_ssl_ctx_destroy(uint64_t *regs, hook *h);
void h_ssl_ctx_id(uint64_t *regs, hook *h);
void h_ssl_conn_create(uint64_t *regs, hook *h);
void h_ssl_conn_destroy(uint64_t *regs, hook *h);
void h_ssl_conn_id(uint64_t *regs, hook *h);
void h_ssl_set_socket(uint64_t *regs, hook *h);
void h_ssl_set_host(uint64_t *regs, hook *h);
void h_ssl_set_verify(uint64_t *regs, hook *h);
void h_ssl_set_cache(uint64_t *regs, hook *h);
void h_ssl_set_io_mode(uint64_t *regs, hook *h);
void h_ssl_set_option(uint64_t *regs, hook *h);
void h_ssl_set_alpn(uint64_t *regs, hook *h);
void h_ssl_get_alpn(uint64_t *regs, hook *h);
void h_ssl_handshake(uint64_t *regs, hook *h);
void h_ssl_verify_error(uint64_t *regs, hook *h);
void h_ssl_read(uint64_t *regs, hook *h);
void h_ssl_peek(uint64_t *regs, hook *h);
void h_ssl_pending(uint64_t *regs, hook *h);
void h_ssl_write(uint64_t *regs, hook *h);

void h_sock_init(uint64_t *regs, hook *h);
void h_eventfd(uint64_t *regs, hook *h);
void h_eventfd_read(uint64_t *regs, hook *h);
void h_eventfd_write(uint64_t *regs, hook *h);
void h_socket(uint64_t *regs, hook *h);
void h_close(uint64_t *regs, hook *h);
void h_connect(uint64_t *regs, hook *h);
void h_shutdown(uint64_t *regs, hook *h);
void h_bind(uint64_t *regs, hook *h);
void h_listen(uint64_t *regs, hook *h);
void h_accept(uint64_t *regs, hook *h);
void h_poll(uint64_t *regs, hook *h);
void h_send(uint64_t *regs, hook *h);
void h_recv(uint64_t *regs, hook *h);
void h_sendmsg(uint64_t *regs, hook *h);
void h_recvmsg(uint64_t *regs, hook *h);
void h_fcntl(uint64_t *regs, hook *h);
void h_setsockopt(uint64_t *regs, hook *h);
void h_getsockopt(uint64_t *regs, hook *h);
void h_getsockname(uint64_t *regs, hook *h);
void h_getpeername(uint64_t *regs, hook *h);
void h_get_errno(uint64_t *regs, hook *h);
void h_set_errno(uint64_t *regs, hook *h);

void h_account_ensure(uint64_t *regs, hook *h);
void h_account_id(uint64_t *regs, hook *h);
void h_account_token_async(uint64_t *regs, hook *h);
void h_async_get_event(uint64_t *regs, hook *h);
void h_async_result(uint64_t *regs, hook *h);
void h_async_done(uint64_t *regs, hook *h);
void h_clock_init(uint64_t *regs, hook *h);
void h_clock_start(uint64_t *regs, hook *h);
void h_clock_result(uint64_t *regs, hook *h);
void h_clock_now(uint64_t *regs, hook *h);

void h_getaddrinfo(uint64_t *regs, hook *h);
void h_freeaddrinfo(uint64_t *regs, hook *h);
void h_resolve_ex(uint64_t *regs, hook *h);

void h_random(uint64_t *regs, hook *h);

void h_photo_update(uint64_t *regs, hook *h);

void h_save_open(uint64_t *regs, hook *h);

extern void (*rt_set_text)(uint64_t *regs);
extern void (*rt_anim_frame)(uint64_t *regs);
extern void (*rt_slot_label)(uint64_t *regs);
extern void (*rt_slot_show)(uint64_t *regs);
extern void (*rt_slot_focus)(uint64_t *regs);
extern void (*rt_pane_move)(uint64_t *regs);
extern void (*rt_pane_visible)(uint64_t *regs);
extern void (*rt_guide_count)(uint64_t *regs);
extern void (*rt_guide)(uint64_t *regs);
extern void (*rt_pane_text)(uint64_t *regs);
extern void (*rt_pane_named)(uint64_t *regs);
extern void (*rt_game_new)(uint64_t *regs);
extern void (*rt_icon_make)(uint64_t *regs);
extern void (*rt_icon_name)(uint64_t *regs);
extern void (*rt_icon_drop)(uint64_t *regs);
extern void (*rt_pane_alpha)(uint64_t *regs);
extern void (*rt_pane_scale)(uint64_t *regs);
void tab_start(void);
void testpad_start(void);
void tab_folder(int placed);
int tab_menu_open(void);
int hooks_tab_placed(void);
void h_tab_header(uint64_t *regs, hook *h);
void h_tab_screen(uint64_t *regs, hook *h);

extern int (*rt_rx_option)(int id, int fallback);
extern uint8_t *const *rt_vk;
int h_rx_option(int id, int fallback);
uint64_t h_rx_option_set(uint64_t id, uint64_t value, uint64_t third, uint64_t fourth);

extern void (*rt_curl_free)(uint64_t *regs);
extern void (*rt_curl_setstropt)(uint64_t *regs);
extern void (*rt_curl_url_copy)(uint64_t *regs);
void h_curl_setopt(uint64_t *regs, hook *h);
void h_curl_multi_init(uint64_t *regs, hook *h);
void h_curl_multi_wait(uint64_t *regs, hook *h);
void h_curl_base64url_encode(uint64_t *regs, hook *h);
void h_curl_format_int(uint64_t *regs, hook *h);
void h_curl_release(uint64_t *regs, hook *h);

