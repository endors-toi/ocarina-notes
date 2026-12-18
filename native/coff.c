#include <stdlib.h>
#include <string.h>
#include "hooks.h"

typedef struct coff_view
{
    HANDLE file;
    HANDLE mapping;
    const uint8_t *image;
    const IMAGE_FILE_HEADER *fh;
    const IMAGE_SECTION_HEADER *sections;
    uint64_t symbols;
    uint64_t nsyms;
    const uint8_t *strtab;
    uint32_t strsize;
} coff_view;

static int by_name(const void *a, const void *b)
{
    return strcmp((*(hook *const *)a)->name, (*(hook *const *)b)->name);
}

static int by_rva(const void *a, const void *b)
{
    uint32_t x = (*(hook *const *)a)->rva, y = (*(hook *const *)b)->rva;
    return x < y ? -1 : x > y;
}

static int find_name(const void *key, const void *item)
{
    return strcmp((const char *)key, (*(hook *const *)item)->name);
}

static void coff_close(coff_view *v)
{
    if (v->image)
        UnmapViewOfFile(v->image);
    if (v->mapping)
        CloseHandle(v->mapping);
    if (v->file != INVALID_HANDLE_VALUE)
        CloseHandle(v->file);
    v->image = NULL;
    v->mapping = NULL;
    v->file = INVALID_HANDLE_VALUE;
}

static int coff_open(const wchar_t *path, coff_view *v)
{
    memset(v, 0, sizeof *v);
    v->file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (v->file == INVALID_HANDLE_VALUE)
    {
        plog("cannot open the runtime executable (%lu)", GetLastError());
        return 0;
    }
    LARGE_INTEGER size;
    if (!GetFileSizeEx(v->file, &size) || size.QuadPart < 0x1000)
        goto fail;
    v->mapping = CreateFileMappingW(v->file, NULL, PAGE_READONLY, 0, 0, NULL);
    if (!v->mapping)
        goto fail;
    v->image = MapViewOfFile(v->mapping, FILE_MAP_READ, 0, 0, 0);
    if (!v->image)
        goto fail;

    uint64_t total = (uint64_t)size.QuadPart;
    const IMAGE_DOS_HEADER *dos = (const IMAGE_DOS_HEADER *)v->image;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || (uint64_t)dos->e_lfanew + sizeof(IMAGE_NT_HEADERS64) > total)
        goto fail;
    const IMAGE_NT_HEADERS64 *nt = (const IMAGE_NT_HEADERS64 *)(v->image + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE)
        goto fail;
    v->fh = &nt->FileHeader;
    v->sections = IMAGE_FIRST_SECTION(nt);
    if ((uint64_t)((const uint8_t *)(v->sections + v->fh->NumberOfSections) - v->image) > total)
        goto fail;

    v->symbols = v->fh->PointerToSymbolTable;
    v->nsyms = v->fh->NumberOfSymbols;
    if (v->symbols == 0 || v->symbols + v->nsyms * 18 + 4 > total)
    {
        plog("the runtime has no COFF symbol table");
        goto fail;
    }
    v->strtab = v->image + v->symbols + v->nsyms * 18;
    v->strsize = *(const uint32_t *)v->strtab;
    if (v->symbols + v->nsyms * 18 + v->strsize > total)
        goto fail;
    return 1;

fail:
    coff_close(v);
    return 0;
}

static const char *coff_name(const coff_view *v, const uint8_t *rec, char shortname[9])
{
    if (*(const uint32_t *)rec == 0)
    {
        uint32_t off = *(const uint32_t *)(rec + 4);
        if (off < 4 || off >= v->strsize)
            return NULL;
        return (const char *)v->strtab + off;
    }
    memcpy(shortname, rec, 8);
    shortname[8] = 0;
    return shortname;
}

int coff_guest_functions(const wchar_t *path, uint64_t **out, size_t *count)
{
    coff_view v;
    if (!coff_open(path, &v))
        return 0;
    size_t cap = 1 << 16, n = 0;
    uint64_t *list = (uint64_t *)malloc(cap * sizeof *list);
    int ok = list != NULL;
    char shortname[9];
    for (uint64_t i = 0; ok && i < v.nsyms; i++)
    {
        const uint8_t *rec = v.image + v.symbols + i * 18;
        uint8_t naux = rec[17];
        int16_t secnum = *(const int16_t *)(rec + 12);
        uint16_t type = *(const uint16_t *)(rec + 14);
        i += naux;
        if (secnum <= 0 || secnum > v.fh->NumberOfSections || (type >> 4) != 2)
            continue;
        const char *name = coff_name(&v, rec, shortname);
        if (!name || name[0] != 'f' || name[1] != '_' || !name[2])
            continue;
        uint64_t address = 0;
        const char *c = name + 2;
        for (; *c; c++)
        {
            int digit = *c >= '0' && *c <= '9' ? *c - '0' : *c >= 'a' && *c <= 'f' ? *c - 'a' + 10 : -1;
            if (digit < 0 || address >> 60)
                break;
            address = address << 4 | (uint64_t)digit;
        }
        if (*c)
            continue;
        if (n == cap)
        {
            uint64_t *grown = (uint64_t *)realloc(list, cap * 2 * sizeof *list);
            if (!grown)
            {
                ok = 0;
                break;
            }
            list = grown;
            cap *= 2;
        }
        list[n++] = address;
    }
    coff_close(&v);
    if (!ok)
    {
        free(list);
        return 0;
    }
    *out = list;
    *count = n;
    return 1;
}

int coff_resolve(const wchar_t *path, hook *wanted, size_t count)
{
    coff_view v;
    if (!coff_open(path, &v))
    {
        plog("cannot read the runtime's symbol table");
        return 0;
    }
    int ok = 0;
    hook **sorted = (hook **)malloc(count * sizeof *sorted);
    if (!sorted)
        goto done;
    for (size_t i = 0; i < count; i++)
        sorted[i] = &wanted[i];
    qsort(sorted, count, sizeof *sorted, by_name);

    char shortname[9];
    for (uint64_t i = 0; i < v.nsyms; i++)
    {
        const uint8_t *rec = v.image + v.symbols + i * 18;
        uint8_t naux = rec[17];
        int16_t secnum = *(const int16_t *)(rec + 12);
        uint32_t value = *(const uint32_t *)(rec + 8);
        const char *name = coff_name(&v, rec, shortname);
        i += naux;
        if (!name || secnum <= 0 || secnum > v.fh->NumberOfSections)
            continue;
        char c = name[0];
        if (c != 'i' && c != 'f' && c != 'h' && c != 'a' && c != 'r' && c != 'v' && c != 'g')
            continue;
        hook **match = (hook **)bsearch(name, sorted, count, sizeof *sorted, find_name);
        if (!match)
            continue;
        uint32_t rva = v.sections[secnum - 1].VirtualAddress + value;
        if ((*match)->found && (*match)->rva != rva)
            (*match)->duplicate = 1;
        (*match)->rva = rva;
        (*match)->type = *(const uint16_t *)(rec + 14);
        (*match)->section = secnum;
        (*match)->found = 1;
    }

    size_t nfound = 0;
    for (size_t i = 0; i < count; i++)
        if (wanted[i].found)
            sorted[nfound++] = &wanted[i];
    qsort(sorted, nfound, sizeof *sorted, by_rva);
    for (uint64_t i = 0; i < v.nsyms; i++)
    {
        const uint8_t *rec = v.image + v.symbols + i * 18;
        uint8_t naux = rec[17];
        int16_t secnum = *(const int16_t *)(rec + 12);
        uint16_t type = *(const uint16_t *)(rec + 14);
        i += naux;
        if (secnum <= 0 || secnum > v.fh->NumberOfSections || (type >> 4) != 2)
            continue;
        uint32_t rva = v.sections[secnum - 1].VirtualAddress + *(const uint32_t *)(rec + 8);
        size_t lo = 0, hi = nfound;
        while (lo < hi)
        {
            size_t mid = (lo + hi) / 2;
            if (sorted[mid]->rva < rva)
                lo = mid + 1;
            else
                hi = mid;
        }
        if (lo == 0)
            continue;
        hook *before = sorted[lo - 1];
        if (before->section != secnum)
            continue;
        uint32_t extent = rva - before->rva;
        if (before->extent == 0 || extent < before->extent)
            before->extent = extent;
    }
    ok = 1;

done:
    free(sorted);
    coff_close(&v);
    if (!ok)
        plog("cannot read the runtime's symbol table");
    return ok;
}
