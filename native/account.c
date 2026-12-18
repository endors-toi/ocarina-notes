#include <string.h>
#include "hooks.h"

#define PLACEHOLDER_NSA_ID 0x0CA71A4E4F544501ULL
#define EVENT_STATE_OFFSET 0x28
#define EVENT_STATE_INITIALIZED 1
#define EVENT_CLEAR_MANUAL 0

void (*rt_create_system_event)(uint64_t *regs);
void (*rt_signal_system_event)(uint64_t *regs);

static volatile LONG g_noted_sequence;

void h_account_ensure(uint64_t *regs, hook *h)
{
    (void)h;
    if (InterlockedExchange(&g_noted_sequence, 1) == 0)
        plog("account: the game asked whether a network service account is available; answering yes");
    ret(regs, 0);
}

void h_account_id(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t *out = (uint64_t *)guest(regs[0]);
    if (!out)
    {
        ret(regs, 0x7c7c);
        return;
    }
    *out = PLACEHOLDER_NSA_ID;
    written(out, sizeof *out);
    ret(regs, 0);
}

void h_account_token_async(uint64_t *regs, hook *h)
{
    (void)h;
    plog("account: token cache requested, completing at once");
    ret(regs, 0);
}

void h_async_get_event(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t ev = regs[1];
    uint8_t *state = (uint8_t *)guest(ev ? ev + EVENT_STATE_OFFSET : 0);
    if (!state)
    {
        ret(regs, 0x7c7c);
        return;
    }
    regs[0] = ev;
    regs[1] = EVENT_CLEAR_MANUAL;
    regs[2] = 0;
    rt_create_system_event(regs);
    if ((uint32_t)regs[0] != 0)
    {
        plog("account: the runtime refused to create the completion event (%llx)", regs[0]);
        ret(regs, 0x7c7c);
        return;
    }
    regs[0] = ev;
    rt_signal_system_event(regs);
    *state = EVENT_STATE_INITIALIZED;
    written(state, 1);
    ret(regs, 0);
}

void h_async_result(uint64_t *regs, hook *h)
{
    (void)h;
    ret(regs, 0);
}

void h_async_done(uint64_t *regs, hook *h)
{
    (void)h;
    uint8_t *out = (uint8_t *)guest(regs[1]);
    if (out)
    {
        *out = 1;
        written(out, 1);
    }
    ret(regs, 0);
}
