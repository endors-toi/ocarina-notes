#include <string.h>
#include "hooks.h"

#define PATH_BYTES 64
#define OPEN_WRITE 2

static int save_path(uint64_t address, char *out)
{
    const char *path = (const char *)guest(address);
    if (!path)
        return 0;
    __try
    {
        if (path[0] != 's' || path[1] != 'a' || path[2] != 'v')
            return 0;
        size_t n = strnlen(path, PATH_BYTES);
        if (n >= PATH_BYTES)
            return 0;
        memcpy(out, path, n);
        out[n] = 0;
        return 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

static const char *progress_of(const char *path, char name[12])
{
    static const char slot[] = "save:/slot_";
    static const char progress[] = "/progress.sav";
    static const char temporary[] = "savt:/";
    size_t s = sizeof slot - 1;
    if (strncmp(path, slot, s) == 0)
    {
        if (path[s] < '0' || path[s] > '9' || path[s + 1] < '0' || path[s + 1] > '9' || strcmp(path + s + 2, progress) != 0)
            return NULL;
        memcpy(name, path + s - 5, 7);
        name[7] = 0;
        return name;
    }
    if (strncmp(path, temporary, sizeof temporary - 1) == 0 && strstr(path, "TemporaryGame.sav"))
        return "temporary";
    return NULL;
}

void h_save_open(uint64_t *regs, hook *h)
{
    char path[PATH_BYTES];
    char name[12];
    const char *what = save_path(regs[1], path) ? progress_of(path, name) : NULL;
    int write = (regs[2] & OPEN_WRITE) != 0;
    h->original(regs);
    if (what && (uint32_t)regs[0] == 0)
        plog("save: %s %s", what, write ? "written" : "read");
}
