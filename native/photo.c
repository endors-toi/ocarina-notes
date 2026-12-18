#include <stdio.h>
#include "hooks.h"

#define MANAGER_POINTER 0x84e64598ULL
#define MANAGER_STATE 0x388
#define MANAGER_FLAGS 0x262a
#define MANAGER_LAST_PHOTO 0x2658
#define STATE_RUNNING 0xff
#define STATE_MASK 0x1ff
#define STATE_CONNECTED 0x104
#define FLAG_RESTART_TAKEN 0x4
#define REGULAR_INTERVAL 601
#define OPEN_EVERY_MS 1000

static HANDLE volatile g_request;
static volatile LONG64 g_tried;
static volatile LONG64 g_first;
static volatile LONG64 g_updates;

static HANDLE request_event(ULONGLONG now)
{
    HANDLE known = g_request;
    if (known)
        return known;
    LONG64 tried = g_tried;
    if (tried && now - (ULONGLONG)tried < OPEN_EVERY_MS)
        return NULL;
    if (InterlockedCompareExchange64(&g_tried, (LONG64)now, tried) != tried)
        return NULL;
    wchar_t name[64];
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\OcarinaNotes.Photo.%d", g_settings.standin_port);
    HANDLE opened = OpenEventW(SYNCHRONIZE | EVENT_MODIFY_STATE, FALSE, name);
    if (!opened)
        return NULL;
    if (InterlockedCompareExchangePointer((PVOID volatile *)&g_request, opened, NULL) != NULL)
    {
        CloseHandle(opened);
        return g_request;
    }
    plog("photo: the companion's photo request event is open");
    return opened;
}

static const char *refusal(uint64_t object, uint8_t **manager)
{
    uint64_t named = *(uint64_t *)guest(MANAGER_POINTER);
    if (!named)
        return "the ZELDA NOTES manager is not created";
    if (object != named)
        return "the update's object is not the ZELDA NOTES manager";
    uint8_t *m = (uint8_t *)guest(named);
    uint32_t state = *(uint32_t *)(m + MANAGER_STATE);
    if (!(state & STATE_RUNNING))
        return "the manager is not running";
    if ((state & STATE_MASK) != STATE_CONNECTED)
        return "the manager is not connected with ZELDA NOTES on";
    if (!(m[MANAGER_FLAGS] & FLAG_RESTART_TAKEN))
        return "the session's restart photo has not been taken yet";
    *manager = m;
    return NULL;
}

void h_photo_update(uint64_t *regs, hook *h)
{
    ULONGLONG now = GetTickCount64();
    LONG64 count = InterlockedIncrement64(&g_updates);
    if (InterlockedExchange(&h->seen, 1) == 0)
    {
        InterlockedExchange64(&g_first, (LONG64)now);
        uint64_t named = *(uint64_t *)guest(MANAGER_POINTER);
        plog("photo: the ZELDA NOTES manager's update runs; x0=%llx, the manager pointer names %llx (%s)",
            regs[0], named, regs[0] == named ? "the same object" : "another object");
    }
    HANDLE request = request_event(now);
    if (request && WaitForSingleObject(request, 0) == WAIT_OBJECT_0)
    {
        double seconds = (double)(now - (ULONGLONG)g_first) / 1000.0;
        double rate = seconds > 0 ? (double)count / seconds : 0;
        uint8_t *manager = NULL;
        const char *why = refusal(regs[0], &manager);
        if (why)
            plog("photo: request not carried out: %s (the update has run %lld times in %.0f s, %.1f per second)", why, count, seconds, rate);
        else
        {
            uint64_t *last = (uint64_t *)(manager + MANAGER_LAST_PHOTO);
            uint64_t before = *last;
            *last = before - REGULAR_INTERVAL;
            written(last, sizeof *last);
            plog("photo: request carried out: the regular photo clock moved from %llu to %llu s (the update has run %lld times in %.0f s, %.1f per second)",
                before, *last, count, seconds, rate);
        }
    }
    h->original(regs);
}
