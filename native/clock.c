#include "hooks.h"

#define TASK_EVENT_OFFSET 0x8
#define TASK_EVENT_STATE_OFFSET 0x30
#define TASK_INITIALIZED_OFFSET 0x90
#define EVENT_STATE_INITIALIZED 1
#define TIME_RESULT_INVALID 0x0000A4F4
#define FILETIME_UNIX_EPOCH 116444736000000000ULL
#define FILETIME_PER_SECOND 10000000ULL

void h_clock_init(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t task = regs[0];
    uint8_t *object = (uint8_t *)guest(task);
    if (!object)
    {
        ret(regs, TIME_RESULT_INVALID);
        return;
    }
    uint64_t clear_mode = regs[1];
    regs[0] = task + TASK_EVENT_OFFSET;
    regs[1] = clear_mode;
    regs[2] = 0;
    rt_create_system_event(regs);
    if ((uint32_t)regs[0] != 0)
    {
        plog("clock: the runtime refused to create the finish event (%llx)", regs[0]);
        ret(regs, TIME_RESULT_INVALID);
        return;
    }
    *(uint64_t *)object = 0;
    object[TASK_EVENT_STATE_OFFSET] = EVENT_STATE_INITIALIZED;
    object[TASK_INITIALIZED_OFFSET] = 1;
    written(object, TASK_INITIALIZED_OFFSET + 1);
    plog("clock: network clock availability task initialised; answering available");
    ret(regs, 0);
}

void h_clock_start(uint64_t *regs, hook *h)
{
    (void)h;
    uint64_t task = regs[0];
    if (!guest(task))
    {
        ret(regs, TIME_RESULT_INVALID);
        return;
    }
    regs[0] = task + TASK_EVENT_OFFSET;
    rt_signal_system_event(regs);
    ret(regs, 0);
}

void h_clock_result(uint64_t *regs, hook *h)
{
    (void)h;
    ret(regs, 0);
}

void h_clock_now(uint64_t *regs, hook *h)
{
    FILETIME now;
    GetSystemTimeAsFileTime(&now);
    ULARGE_INTEGER ticks;
    ticks.LowPart = now.dwLowDateTime;
    ticks.HighPart = now.dwHighDateTime;
    int64_t seconds = (int64_t)((ticks.QuadPart - FILETIME_UNIX_EPOCH) / FILETIME_PER_SECOND);
    if (InterlockedExchange(&h->seen, 1) == 0)
        plog("clock: the game read the network clock; answering the host's UTC time (%lld)", seconds);
    ret(regs, seconds);
}
