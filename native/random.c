#define _CRT_RAND_S
#include <stdlib.h>
#include "hooks.h"
#include <bcrypt.h>

#define CHUNK 0x40000000ULL

static void fallback(uint8_t *out, uint64_t size)
{
    for (uint64_t i = 0; i < size; i += 4)
    {
        unsigned int value = 0;
        rand_s(&value);
        for (uint64_t j = 0; j < 4 && i + j < size; j++)
            out[i + j] = (uint8_t)(value >> (8 * j));
    }
}

void h_random(uint64_t *regs, hook *h)
{
    uint8_t *out = (uint8_t *)guest(regs[0]);
    uint64_t size = regs[1];
    if (!out || size == 0)
        return;
    if (InterlockedExchange(&h->seen, 1) == 0)
        plog("random: the game asked for %llu cryptographically random bytes; answering from the host", size);
    for (uint64_t done = 0; done < size;)
    {
        ULONG part = (ULONG)(size - done < CHUNK ? size - done : CHUNK);
        if (!BCRYPT_SUCCESS(BCryptGenRandom(NULL, out + done, part, BCRYPT_USE_SYSTEM_PREFERRED_RNG)))
        {
            plog("random: the host generator refused %lu bytes; using the CRT generator", part);
            fallback(out + done, part);
        }
        done += part;
    }
    written(out, (size_t)size);
}
