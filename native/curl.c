#include <string.h>
#include "hooks.h"

#define REG_LR 30
#define REG_SP 31
#define FRAME 0x130
#define CURL_LINES 64

#define CURLE_OK 0
#define CURLE_UNSUPPORTED_PROTOCOL 1
#define CURLE_NOT_BUILT_IN 4
#define CURLE_OUT_OF_MEMORY 27
#define CURLE_BAD_FUNCTION_ARGUMENT 43

#define SET_LOW_SPEED_LIMIT 0x7e0
#define SET_LOW_SPEED_TIME 0x7e8
#define SET_INFILESIZE 0x7d8
#define SET_IN 0x690
#define SET_DEBUGDATA 0x698
#define SET_DEBUGFUNCTION 0x710
#define SET_FREAD 0x720
#define SET_SOCKOPTFUNCTION 0x748
#define SET_HEADERS 0x808
#define SET_HTTPREQ 0xa38
#define SET_HTTPVERSION 0xa40
#define SET_OPTION_10502 0xa98
#define SET_UPLOAD_BUFFER_SIZE 0xc38
#define SET_STR_URL 0xd68
#define SET_ALLOWED_PROTOCOLS 0xe98
#define SET_REDIR_PROTOCOLS 0xea0
#define SET_BITS 0xf60
#define CHANGE_URL 0xf68
#define CHANGE_URL_ALLOC 0xf88
#define SET_URL_FLAG 0x6c1
#define UPLOAD_BUFFER 0x1158

#define BIT_FREAD_SET 0x1ULL
#define BIT_OPT_NO_BODY 0x1000000ULL
#define BIT_UPLOAD 0x2000000ULL
#define BIT_VERBOSE 0x4000000ULL

#define HTTPREQ_GET 1
#define HTTPREQ_PUT 5
#define HTTP_VERSION_DEFAULT 4
#define UPLOAD_BUFFER_MIN 0x4000
#define UPLOAD_BUFFER_MAX 0x200000

#define GUEST_FREAD 0x824c5a18ULL
#define RET_URL_FREE 0x824f4f1cULL
#define RET_URL_SETSTROPT 0x824f8830ULL
#define RET_URL_COPY 0x824f884cULL
#define RET_URL_COPY_SETSTROPT 0x824f8860ULL
#define RET_URL_COPY_FREE 0x824f886cULL
#define RET_BUFFER_FREE 0x824f756cULL

void (*rt_curl_free)(uint64_t *regs);
void (*rt_curl_setstropt)(uint64_t *regs);
void (*rt_curl_url_copy)(uint64_t *regs);

static volatile LONG g_curl_lines;

static uint64_t get64(uint64_t address)
{
    return *(uint64_t *)guest(address);
}

static uint32_t get32(uint64_t address)
{
    return *(uint32_t *)guest(address);
}

static uint8_t get8(uint64_t address)
{
    return *(uint8_t *)guest(address);
}

static void put64(uint64_t address, uint64_t value)
{
    *(uint64_t *)guest(address) = value;
    written(guest(address), sizeof value);
}

static void put32(uint64_t address, uint32_t value)
{
    *(uint32_t *)guest(address) = value;
    written(guest(address), sizeof value);
}

static void put8(uint64_t address, uint8_t value)
{
    *(uint8_t *)guest(address) = value;
    written(guest(address), sizeof value);
}

static uint64_t call(uint64_t *regs, void (*fn)(uint64_t *), uint64_t lr, uint64_t x0, uint64_t x1)
{
    regs[0] = x0;
    regs[1] = x1;
    regs[REG_LR] = lr;
    fn(regs);
    return regs[0];
}

static void set_bit(uint64_t data, uint64_t bit, uint64_t value)
{
    put64(data + SET_BITS, (get64(data + SET_BITS) & ~bit) | (value ? bit : 0));
}

static uint32_t set_url(uint64_t *regs, uint64_t data, uint64_t value)
{
    if (get8(data + CHANGE_URL_ALLOC) & 1)
    {
        call(regs, rt_curl_free, RET_URL_FREE, get64(data + CHANGE_URL), 0);
        put64(data + CHANGE_URL, 0);
        put8(data + CHANGE_URL_ALLOC, get8(data + CHANGE_URL_ALLOC) & 0xfe);
    }
    uint32_t result;
    if (get8(data + SET_URL_FLAG) & 1)
    {
        uint64_t copy = call(regs, rt_curl_url_copy, RET_URL_COPY, value, 0);
        if (!copy)
            return CURLE_OUT_OF_MEMORY;
        result = (uint32_t)call(regs, rt_curl_setstropt, RET_URL_COPY_SETSTROPT, data + SET_STR_URL, copy);
        call(regs, rt_curl_free, RET_URL_COPY_FREE, copy, 0);
    }
    else
        result = (uint32_t)call(regs, rt_curl_setstropt, RET_URL_SETSTROPT, data + SET_STR_URL, value);
    put64(data + CHANGE_URL, get64(data + SET_STR_URL));
    return result;
}

static uint32_t set_upload_buffer(uint64_t *regs, uint64_t data, int64_t value)
{
    if (!(value > UPLOAD_BUFFER_MIN))
        value = UPLOAD_BUFFER_MIN;
    if (!(value < UPLOAD_BUFFER_MAX))
        value = UPLOAD_BUFFER_MAX;
    uint64_t old = get64(data + UPLOAD_BUFFER);
    put64(data + SET_UPLOAD_BUFFER_SIZE, (uint64_t)value);
    call(regs, rt_curl_free, RET_BUFFER_FREE, old, 0);
    put64(data + UPLOAD_BUFFER, 0);
    return CURLE_OK;
}

static uint32_t set_upload(uint64_t data, uint64_t value)
{
    set_bit(data, BIT_UPLOAD, value);
    if (!value)
    {
        put32(data + SET_HTTPREQ, HTTPREQ_GET);
        return CURLE_OK;
    }
    put32(data + SET_HTTPREQ, HTTPREQ_PUT);
    put64(data + SET_BITS, get64(data + SET_BITS) & ~BIT_OPT_NO_BODY);
    return CURLE_OK;
}

static uint32_t set_read_function(uint64_t data, uint64_t value)
{
    put64(data + SET_FREAD, value);
    if (value)
    {
        put64(data + SET_BITS, get64(data + SET_BITS) | BIT_FREAD_SET);
        return CURLE_OK;
    }
    put64(data + SET_BITS, get64(data + SET_BITS) & ~BIT_FREAD_SET);
    put64(data + SET_FREAD, GUEST_FREAD);
    return CURLE_OK;
}

static uint32_t store(uint64_t data, uint32_t field, uint64_t value)
{
    put64(data + field, value);
    return CURLE_OK;
}

static uint32_t apply(uint64_t *regs, uint64_t data, int option, uint64_t value)
{
    int64_t signed_value = (int64_t)value;
    switch (option)
    {
    case 19:
        return signed_value < 0 ? CURLE_BAD_FUNCTION_ARGUMENT : store(data, SET_LOW_SPEED_LIMIT, value);
    case 20:
        return signed_value < 0 ? CURLE_BAD_FUNCTION_ARGUMENT : store(data, SET_LOW_SPEED_TIME, value);
    case 41:
        set_bit(data, BIT_VERBOSE, value);
        return CURLE_OK;
    case 46:
        return set_upload(data, value);
    case 84:
        if (signed_value < 0)
            return CURLE_BAD_FUNCTION_ARGUMENT;
        if (value > 5)
            return CURLE_UNSUPPORTED_PROTOCOL;
        return store(data, SET_HTTPVERSION, value ? value : HTTP_VERSION_DEFAULT);
    case 181:
        return store(data, SET_ALLOWED_PROTOCOLS, value);
    case 182:
        return store(data, SET_REDIR_PROTOCOLS, value);
    case 280:
        return set_upload_buffer(regs, data, signed_value);
    case 10002:
        return set_url(regs, data, value);
    case 10009:
        return store(data, SET_IN, value);
    case 10023:
        return store(data, SET_HEADERS, value);
    case 10029:
        return store(data, SET_DEBUGDATA, value);
    case 10502:
        return store(data, SET_OPTION_10502, value);
    case 20012:
        return set_read_function(data, value);
    case 20079:
        return store(data, SET_DEBUGFUNCTION, value);
    case 20148:
        return store(data, SET_SOCKOPTFUNCTION, value);
    case 30115:
        return signed_value < -1 ? CURLE_BAD_FUNCTION_ARGUMENT : store(data, SET_INFILESIZE, value);
    default:
        return CURLE_NOT_BUILT_IN;
    }
}

void h_curl_setopt(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t data = regs[0];
    int option = reg_int(regs, 1);
    uint64_t value = regs[2];
    if (!data)
    {
        ret(regs, CURLE_BAD_FUNCTION_ARGUMENT);
        return;
    }
    uint64_t saved[13];
    memcpy(saved, regs + 19, sizeof saved);
    regs[REG_SP] -= FRAME;
    uint32_t result = apply(regs, data, option, value);
    memcpy(regs + 19, saved, sizeof saved);
    ret(regs, result);

    if (InterlockedIncrement(&g_curl_lines) <= CURL_LINES || result == CURLE_NOT_BUILT_IN)
        plog("curl: the game set option %d on handle %llx; answered %u%s", option, data, result,
            result == CURLE_NOT_BUILT_IN ? " (not one the game was seen to use; answering as the port does)" : "");
}

#define MULTI_SOCKET_HASH_SIZE 911
#define MULTI_CONNECTION_HASH_SIZE 97
#define TABLE64_URL 0x83f002ddULL

static int first_call(hook *h)
{
    return InterlockedExchange(&h->seen, 1) == 0;
}

void h_curl_multi_init(uint64_t *regs, hook *h)
{
    regs[0] = MULTI_SOCKET_HASH_SIZE;
    regs[1] = MULTI_CONNECTION_HASH_SIZE;
    h->original(regs);
    if (first_call(h))
        plog("curl: curl_multi_init given its hash sizes %d and %d; returned %llx",
            MULTI_SOCKET_HASH_SIZE, MULTI_CONNECTION_HASH_SIZE, regs[0]);
}

void h_curl_multi_wait(uint64_t *regs, hook *h)
{
    regs[5] = 0;
    h->original(regs);
    if (first_call(h))
        plog("curl: curl_multi_wait given its false sixth argument; returned %d", reg_int(regs, 0));
}

void h_curl_base64url_encode(uint64_t *regs, hook *h)
{
    regs[0] = TABLE64_URL;
    h->original(regs);
    if (first_call(h))
        plog("curl: Curl_base64url_encode given its alphabet; returned %d", reg_int(regs, 0));
}

#define FORMAT_VTO 0x5b8
#define FORMAT_END_SLOT 0x20
#define FORMAT_REG2_SLOT 0x28
#define FORMAT_REG1_SLOT 0x30
#define FORMAT_REG18_SLOT 0x38
#define FORMAT_CURSOR_SLOT 0x50
#define FORMAT_LOCALS 0x70
#define FORMAT_ENTRY_SIZE_SHIFT 5
#define FORMAT_TYPE_INT 3
#define FORMAT_TYPE_INTPTR 9
#define FORMAT_FLAG_WIDTHPARAM (1u << 14)
#define FORMAT_FLAG_PRECPARAM (1u << 16)
#define FORMAT_SKIP_CHAR 1

static void format_param_entry(uint64_t vto, uint64_t entry, uint32_t field, uint64_t index)
{
    uint64_t param = index - 1;
    put64(entry + field, param);
    uint64_t slot = vto + (param << FORMAT_ENTRY_SIZE_SHIFT);
    put32(slot, FORMAT_TYPE_INTPTR);
    put64(slot + 4, 0);
    put64(slot + 0xc, 0);
    put32(slot + 0x14, 0);
}

void h_curl_format_int(uint64_t *regs, hook *h)
{
    uint64_t sp = regs[REG_SP];
    uint64_t vto = sp + FORMAT_VTO;
    uint64_t entry = vto + (regs[8] << FORMAT_ENTRY_SIZE_SHIFT);
    uint32_t flags = (uint32_t)regs[19];
    uint64_t width = regs[22];
    uint64_t precision = regs[21];
    put32(entry, FORMAT_TYPE_INT);
    put32(entry + 4, flags);
    put64(entry + 8, width);
    put64(entry + 0x10, precision);
    if (flags & FORMAT_FLAG_WIDTHPARAM)
        format_param_entry(vto, entry, 8, width);
    if (flags & FORMAT_FLAG_PRECPARAM)
        format_param_entry(vto, entry, 0x10, precision);
    uint64_t end = get64(sp + FORMAT_END_SLOT);
    uint64_t cursor = get64(sp + FORMAT_CURSOR_SLOT);
    put64(end, regs[0] + 1);
    regs[9] = end + 8;
    regs[10] = FORMAT_TYPE_INTPTR;
    regs[11] = vto;
    regs[1] = get64(sp + FORMAT_REG1_SLOT);
    regs[18] = get64(sp + FORMAT_REG18_SLOT);
    regs[22] = sp + FORMAT_LOCALS;
    regs[2] = get32(sp + FORMAT_REG2_SLOT);
    uint8_t next = get8(cursor);
    if (next)
    {
        regs[0] = cursor;
        regs[8] = next;
    }
    else
    {
        regs[0] = cursor - 1;
        regs[8] = FORMAT_SKIP_CHAR;
    }
    h->original(regs);
    if (first_call(h))
        plog("curl: the formatter's integer conversion given its case; returned %d", reg_int(regs, 0));
}

#define RELEASE_COUNT 0x20
#define RELEASE_PERMANENT 0xffffffffu

static int release(uint64_t *regs, hook *h, uint64_t object)
{
    if (!object)
        return 0;
    uint32_t count = get32(object + RELEASE_COUNT);
    regs[1] = object;
    regs[8] = count;
    if (count == RELEASE_PERMANENT)
        return 0;
    count--;
    put32(object + RELEASE_COUNT, count);
    regs[8] = count;
    if (count)
        return 0;
    regs[2] = get64(object);
    regs[0] = get64(object + 8);
    h->original(regs);
    return 1;
}

void h_curl_release(uint64_t *regs, hook *h)
{
    uint64_t lr = regs[REG_LR];
    uint64_t object = regs[0];
    int destroyed = release(regs, h, object);
    if (first_call(h))
        plog("curl: reference-counted release of %llx from %llx given its count check; %s",
            object, lr, destroyed ? "count reached zero, destructor ran" : "still referenced");
}
