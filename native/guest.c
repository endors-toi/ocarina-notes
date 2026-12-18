#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "hooks.h"

#define NSO_MAGIC 0x304F534E
#define DT_NULL 0
#define DT_STRTAB 5
#define DT_SYMTAB 6
#define DT_STRSZ 10
#define STT_FUNC 2
#define ANCHORS 32
#define ANCHOR_MIN_SIZE 0x20
#define PAGE_MASK 0xFFFULL

typedef struct module
{
    wchar_t name[64];
    uint8_t *image;
    size_t size;
    const uint8_t *symtab;
    size_t nsyms;
    const char *strtab;
    size_t strsz;
    int calibrated;
    uint64_t base;
} module;

static int lz4_block(const uint8_t *src, size_t srclen, uint8_t *dst, size_t dstlen)
{
    size_t s = 0, d = 0;
    while (s < srclen)
    {
        uint8_t token = src[s++];
        size_t lit = token >> 4;
        if (lit == 15)
        {
            uint8_t b;
            do
            {
                if (s >= srclen)
                    return 0;
                b = src[s++];
                lit += b;
            } while (b == 255);
        }
        if (lit > srclen - s || lit > dstlen - d)
            return 0;
        memcpy(dst + d, src + s, lit);
        s += lit;
        d += lit;
        if (s >= srclen)
            break;
        if (srclen - s < 2)
            return 0;
        size_t off = (size_t)src[s] | ((size_t)src[s + 1] << 8);
        s += 2;
        if (off == 0 || off > d)
            return 0;
        size_t match = token & 15;
        if (match == 15)
        {
            uint8_t b;
            do
            {
                if (s >= srclen)
                    return 0;
                b = src[s++];
                match += b;
            } while (b == 255);
        }
        match += 4;
        if (match > dstlen - d)
            return 0;
        for (size_t i = 0; i < match; i++, d++)
            dst[d] = dst[d - off];
    }
    return d == dstlen;
}

static uint8_t *read_file(const wchar_t *path, size_t *size)
{
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (file == INVALID_HANDLE_VALUE)
        return NULL;
    LARGE_INTEGER len;
    uint8_t *data = NULL;
    if (GetFileSizeEx(file, &len) && len.QuadPart >= 0x100 && len.QuadPart < 0x40000000)
    {
        data = (uint8_t *)malloc((size_t)len.QuadPart);
        DWORD got = 0;
        if (data && (!ReadFile(file, data, (DWORD)len.QuadPart, &got, NULL) || got != (DWORD)len.QuadPart))
        {
            free(data);
            data = NULL;
        }
        *size = (size_t)len.QuadPart;
    }
    CloseHandle(file);
    return data;
}

static int load_module(const wchar_t *path, module *m)
{
    size_t fsize = 0;
    uint8_t *file = read_file(path, &fsize);
    if (!file)
        return 0;
    int ok = 0;
    if (*(const uint32_t *)file != NSO_MAGIC)
        goto done;
    uint32_t flags = *(const uint32_t *)(file + 0xC);
    size_t total = 0;
    for (int i = 0; i < 3; i++)
    {
        const uint32_t *seg = (const uint32_t *)(file + 0x10 + i * 0x10);
        size_t end = (size_t)seg[1] + seg[2];
        if (end > total)
            total = end;
    }
    if (total == 0 || total > 0x20000000)
        goto done;
    m->image = (uint8_t *)calloc(1, total);
    if (!m->image)
        goto done;
    m->size = total;
    for (int i = 0; i < 3; i++)
    {
        const uint32_t *seg = (const uint32_t *)(file + 0x10 + i * 0x10);
        uint32_t foff = seg[0], moff = seg[1], size = seg[2];
        uint32_t csize = *(const uint32_t *)(file + 0x60 + i * 4);
        if ((uint64_t)foff + csize > fsize)
            goto done;
        if (flags & (1u << i))
        {
            if (!lz4_block(file + foff, csize, m->image + moff, size))
                goto done;
        }
        else
        {
            if (csize < size)
                goto done;
            memcpy(m->image + moff, file + foff, size);
        }
    }
    if (m->size < 8)
        goto done;
    uint32_t mod0 = *(const uint32_t *)(m->image + 4);
    if ((uint64_t)mod0 + 8 > m->size || memcmp(m->image + mod0, "MOD0", 4) != 0)
        goto done;
    int64_t dyn = (int64_t)mod0 + *(const int32_t *)(m->image + mod0 + 4);
    uint64_t strtab = 0, symtab = 0, strsz = 0;
    for (int64_t o = dyn; o >= 0 && (uint64_t)o + 16 <= m->size; o += 16)
    {
        int64_t tag = *(const int64_t *)(m->image + o);
        uint64_t value = *(const uint64_t *)(m->image + o + 8);
        if (tag == DT_NULL)
            break;
        if (tag == DT_STRTAB && !strtab)
            strtab = value;
        else if (tag == DT_SYMTAB && !symtab)
            symtab = value;
        else if (tag == DT_STRSZ && !strsz)
            strsz = value;
    }
    if (!strtab || !symtab || !strsz || symtab >= strtab || strtab + strsz > m->size)
        goto done;
    m->symtab = m->image + symtab;
    m->nsyms = (size_t)((strtab - symtab) / 24);
    m->strtab = (const char *)m->image + strtab;
    m->strsz = (size_t)strsz;
    ok = 1;

done:
    free(file);
    if (!ok)
    {
        free(m->image);
        m->image = NULL;
    }
    return ok;
}

static int symbol_at(const module *m, size_t i, const char **name, uint64_t *value, uint64_t *size)
{
    const uint8_t *s = m->symtab + i * 24;
    uint32_t off = *(const uint32_t *)s;
    uint8_t info = s[4];
    uint16_t shndx = *(const uint16_t *)(s + 6);
    if ((info & 0xF) != STT_FUNC || shndx == 0 || off >= m->strsz)
        return 0;
    *name = m->strtab + off;
    *value = *(const uint64_t *)(s + 8);
    *size = *(const uint64_t *)(s + 16);
    return *value != 0;
}

static int find_export(const module *m, const char *wanted, uint64_t *offset)
{
    for (size_t i = 0; i < m->nsyms; i++)
    {
        const char *name;
        uint64_t value, size;
        if (symbol_at(m, i, &name, &value, &size) && strcmp(name, wanted) == 0)
        {
            *offset = value;
            return 1;
        }
    }
    return 0;
}

static int has(const uint64_t *sorted, size_t n, uint64_t v)
{
    size_t lo = 0, hi = n;
    while (lo < hi)
    {
        size_t mid = (lo + hi) / 2;
        if (sorted[mid] < v)
            lo = mid + 1;
        else
            hi = mid;
    }
    return lo < n && sorted[lo] == v;
}

static int calibrate(module *m, const uint64_t *functions, size_t nfunctions)
{
    uint64_t anchors[ANCHORS];
    size_t nanchors = 0;
    size_t step = m->nsyms / ANCHORS + 1;
    for (size_t i = 0; i < m->nsyms && nanchors < ANCHORS; i += step)
    {
        for (size_t j = i; j < m->nsyms && j < i + step; j++)
        {
            const char *name;
            uint64_t value, size;
            if (symbol_at(m, j, &name, &value, &size) && size >= ANCHOR_MIN_SIZE)
            {
                anchors[nanchors++] = value;
                break;
            }
        }
    }
    if (nanchors < 8)
    {
        plog("guest: %ls has too few exported functions to place it", m->name);
        return 0;
    }
    size_t best = 0, ties = 0;
    uint64_t base = 0;
    for (size_t pivot = 0; pivot < nanchors; pivot++)
    {
        best = 0;
        ties = 0;
        for (size_t k = 0; k < nfunctions; k++)
        {
            if (functions[k] < anchors[pivot])
                continue;
            uint64_t candidate = functions[k] - anchors[pivot];
            if (candidate & PAGE_MASK)
                continue;
            if (k > 0 && functions[k] == functions[k - 1])
                continue;
            size_t hits = 0;
            for (size_t a = 0; a < nanchors; a++)
                hits += has(functions, nfunctions, candidate + anchors[a]);
            if (hits > best)
            {
                best = hits;
                base = candidate;
                ties = 0;
            }
            else if (hits == best && candidate != base)
                ties++;
        }
        if (best * 4 >= nanchors * 3 && !ties)
        {
            m->base = base;
            m->calibrated = 1;
            plog("guest: %ls placed at %llx (%zu of %zu exports agree)", m->name, base, best, nanchors);
            return 1;
        }
    }
    plog("guest: cannot place %ls (best %zu of %zu exports, %zu ties)", m->name, best, nanchors, ties);
    return 0;
}

static int by_value(const void *a, const void *b)
{
    uint64_t x = *(const uint64_t *)a, y = *(const uint64_t *)b;
    return x < y ? -1 : x > y;
}

static int exefs_folder(const wchar_t *runtime, wchar_t *exefs)
{
    static const wchar_t *const exefs_names[] = { L".triforce_exefs" };
    wchar_t dir[MAX_PATH];
    exefs[0] = 0;
    if (wcscpy_s(dir, MAX_PATH, runtime) != 0)
        return 0;
    for (int up = 0; up < 2 && !exefs[0]; up++)
    {
        wchar_t *slash = wcsrchr(dir, L'\\');
        if (!slash)
            return 0;
        *slash = 0;
        for (size_t k = 0; k < sizeof exefs_names / sizeof exefs_names[0]; k++)
        {
            wchar_t candidate[MAX_PATH];
            if (swprintf_s(candidate, MAX_PATH, L"%s\\%s", dir, exefs_names[k]) < 0)
                continue;
            DWORD attributes = GetFileAttributesW(candidate);
            if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY))
            {
                wcscpy_s(exefs, MAX_PATH, candidate);
                break;
            }
        }
    }
    return exefs[0] != 0;
}

int guest_known_game(const wchar_t *runtime)
{
    static const uint8_t known[GAME_MODULE_SIZE] = {
        0xe0, 0xf3, 0xcc, 0xfa, 0xf5, 0x00, 0x65, 0xae, 0x4e, 0xa0, 0x1e, 0xb5, 0xae, 0xb1, 0x3b, 0x1a,
        0x45, 0xda, 0x33, 0x48,
    };
    wchar_t exefs[MAX_PATH];
    wchar_t main[MAX_PATH];
    uint8_t head[GAME_MODULE_OFFSET + GAME_MODULE_SIZE];
    DWORD got = 0;
    int same = 0;
    if (exefs_folder(runtime, exefs) && swprintf_s(main, MAX_PATH, L"%s\\main", exefs) >= 0)
    {
        HANDLE file = CreateFileW(main, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
        if (file != INVALID_HANDLE_VALUE)
        {
            same = ReadFile(file, head, sizeof head, &got, NULL) && got == sizeof head
                && *(const uint32_t *)head == NSO_MAGIC
                && memcmp(head + GAME_MODULE_OFFSET, known, sizeof known) == 0;
            CloseHandle(file);
        }
    }
    if (!same)
    {
        plog("standing down: this is not the game build Ocarina Notes knows");
        return 0;
    }
    plog("game: the game's main module is the build Ocarina Notes knows");
    return 1;
}

int guest_resolve(const wchar_t *runtime, hook *wanted, size_t count)
{
    size_t needed = 0;
    for (size_t i = 0; i < count; i++)
        needed += wanted[i].symbol != NULL;
    if (needed == 0)
        return 1;

    wchar_t exefs[MAX_PATH];
    if (!exefs_folder(runtime, exefs))
    {
        plog("guest: cannot find the game's modules beside the runtime");
        return 0;
    }
    wchar_t pattern[MAX_PATH];
    if (swprintf_s(pattern, MAX_PATH, L"%s\\*", exefs) < 0)
        return 0;

    module modules[16];
    size_t nmodules = 0;
    memset(modules, 0, sizeof modules);
    WIN32_FIND_DATAW found;
    HANDLE search = FindFirstFileW(pattern, &found);
    if (search == INVALID_HANDLE_VALUE)
    {
        plog("guest: cannot list the game's modules (%lu)", GetLastError());
        return 0;
    }
    do
    {
        if (found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY || nmodules == sizeof modules / sizeof modules[0])
            continue;
        wchar_t path[MAX_PATH];
        if (swprintf_s(path, MAX_PATH, L"%s\\%s", exefs, found.cFileName) < 0)
            continue;
        module *m = &modules[nmodules];
        wcsncpy_s(m->name, 64, found.cFileName, _TRUNCATE);
        if (load_module(path, m))
            nmodules++;
    } while (FindNextFileW(search, &found));
    FindClose(search);

    uint64_t *functions = NULL;
    size_t nfunctions = 0;
    int ok = 0;
    if (!coff_guest_functions(runtime, &functions, &nfunctions) || nfunctions == 0)
    {
        plog("guest: the runtime names no recompiled functions");
        goto done;
    }
    qsort(functions, nfunctions, sizeof *functions, by_value);

    size_t resolved = 0;
    for (size_t i = 0; i < count; i++)
    {
        hook *h = &wanted[i];
        if (!h->symbol)
            continue;
        module *owner = NULL;
        uint64_t offset = 0;
        for (size_t j = 0; j < nmodules && !owner; j++)
            if (find_export(&modules[j], h->symbol, &offset))
                owner = &modules[j];
        if (!owner)
        {
            plog("guest: no module of the game exports %s", h->symbol);
            continue;
        }
        if (!owner->calibrated && !calibrate(owner, functions, nfunctions))
            continue;
        uint64_t address = owner->base + offset;
        if (!has(functions, nfunctions, address))
        {
            plog("guest: %s (%ls+%llx) has no recompiled function", h->symbol, owner->name, offset);
            continue;
        }
        sprintf_s(h->resolved, sizeof h->resolved, "f_%llx", address);
        h->name = h->resolved;
        plog("guest: %s is %s in %ls", h->symbol, h->name, owner->name);
        resolved++;
    }
    ok = resolved == needed;

done:
    free(functions);
    for (size_t j = 0; j < nmodules; j++)
        free(modules[j].image);
    return ok;
}
