/* u9where.c: where the Avatar is in a running u9.exe, read from its memory. For the checks of Play from here under Wine.
   Built by the check with MinGW; run in the game's Wine prefix:  u9where.exe SECONDS
   Each second a line: seconds, state of the editor's start routine (-1: not in this program), map, x, y, z (object units), invulnerable, flying.
   Values are -1 while there is no world. Addresses: docs/exe-research.md. */
#include <windows.h>
#include <tlhelp32.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static HANDLE game;
static DWORD at(DWORD a)
{
    DWORD v = 0;
    return a && ReadProcessMemory(game, (void *)a, &v, 4, NULL) ? v : 0;
}

static DWORD start_section(void)
{
    DWORD pe = 0x400000 + at(0x40003C), n = at(pe + 4) >> 16, first = pe + 24 + (at(pe + 20) & 0xFFFF), i;
    for (i = 0; i < n && n < 32; i++) {
        char name[8] = "";
        ReadProcessMemory(game, (void *)(first + 40 * i), name, 8, NULL);
        if (!memcmp(name, ".u9start", 8)) return 0x400000 + at(first + 40 * i + 12);
    }
    return 0;
}

int main(int c, char **v)
{
    int t, seconds = c > 1 ? atoi(v[1]) : 30;
    for (t = 0; t < seconds; t++, Sleep(1000)) {
        PROCESSENTRY32 p = { sizeof p };
        HANDLE all = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        DWORD id = 0;
        BOOL more = Process32First(all, &p);
        for (; more; more = Process32Next(all, &p)) if (!stricmp(p.szExeFile, "u9.exe")) id = p.th32ProcessID;
        CloseHandle(all);
        game = id ? OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, FALSE, id) : NULL;
        if (!game) { printf("%d no game\n", t); fflush(stdout); continue; }
        {
            DWORD world = at(0x850228), manager = world ? at(world + 0xCC) : 0, start = start_section();
            DWORD actor = at(at(0x98F324)), table = at(0x8515D0), npc = at(0x98F31C), body, obj;
            obj = actor && table ? at(table + at(actor + 0x18) * 12 + 8) : 0;
            body = world ? at(at(world + 0xD0) + 0xE8) : 0;
            if (obj && manager) {
                DWORD page = obj & ~0xFFFu, xy = at(obj + 4);
                printf("%d %d %d %d %d %d %d %d\n", t, start ? (int)at(start) : -1, (int)at(manager + 0x20), (short)xy + (int)at(page + 12),
                       (short)(xy >> 16) + (int)at(page + 16), (short)at(obj + 8), npc ? (int)(at(npc + 0x48) & 1) : -1, body ? (int)(at(body + 0xD8) >> 9 & 1) : -1);
            } else printf("%d %d -1 -1 -1 -1 -1 -1\n", t, start ? (int)at(start) : -1);
            fflush(stdout);
        }
        CloseHandle(game);
    }
    return 0;
}
