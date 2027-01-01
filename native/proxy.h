#pragma once

#include <windows.h>

typedef struct settings
{
    int enabled;
    int standin_port;
    wchar_t ca_der[MAX_PATH];
    wchar_t log[MAX_PATH];
    int test_controls;
    int tab;
    wchar_t game[72];
} settings;

extern settings g_settings;

void settings_load(HINSTANCE self);
void plog(const char *format, ...);
