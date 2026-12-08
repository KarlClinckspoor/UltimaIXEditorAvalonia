/* Sends keys to u9.exe from inside its Wine prefix (or on Windows), the way the game reads them: keybd_event with
 * scan codes from MapVirtualKey, the extended flag on arrows and the home/end block. Going through Wine's own input
 * queue, it needs no X or Wayland focus.
 *
 *   u9keys serve <dir>                 stay running in the game's Wine desktop and take commands from <dir>\cmd.txt
 *                                      (one command a line), answering in <dir>\done.txt ("exit <code>" last);
 *                                      tools/game_test.py starts it, tools/u9game.py writes the commands
 *   u9keys list | front | tap <key>... | hold <key> <ms>     one command, then exit (output: U9KEYS_LOG)
 * commands: list (windows), front (restore the game's window and focus it), tap <key> [<key> ...] (ctrl+p,
 *   shift+a ...), hold <key> <ms>
 * keys: esc enter space tab up down left right ctrl shift alt backquote home end pageup pagedown insert delete
 *       backspace minus period comma slash f1..f12 a..z 0..9
 *
 * Why a server: under Wine every new process started into the game's virtual desktop takes the activation away
 * from the game, which then minimises itself (and U9GL hides its window). One process started before the game
 * loads avoids that.
 *
 * Build: i686-w64-mingw32-gcc -O2 -mwindows -o u9keys.exe u9keys.c  (no console window to take the focus)
 */
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include <ctype.h>

static FILE *out;
static int found;

static int is_game(DWORD pid)
{
    char path[MAX_PATH];
    DWORD n = sizeof path;
    HANDLE p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    int hit = 0;
    if (!p) return 0;
    if (QueryFullProcessImageNameA(p, 0, path, &n)) {
        const char *base = strrchr(path, '\\');
        base = base ? base + 1 : path;
        hit = !_stricmp(base, "u9.exe") || !_stricmp(base, "u9-mod.exe");
    }
    CloseHandle(p);
    return hit;
}

static HWND game_window;

static BOOL CALLBACK each_window(HWND w, LPARAM unused)
{
    DWORD pid = 0;
    char title[64] = "";
    (void)unused;
    GetWindowThreadProcessId(w, &pid);
    GetWindowTextA(w, title, sizeof title);
    /* the game's own window, not U9GL's (u9gl_probe): the game and U9GL's console read keys from it */
    if (is_game(pid) && IsWindowVisible(w) && strcmp(title, "u9gl_probe") != 0) {
        game_window = w;
        found++;
    }
    return TRUE;
}

static int front(void)
{
    HWND fg;
    DWORD me, them;
    found = 0;
    game_window = NULL;
    EnumWindows(each_window, 0);
    if (!found) { fprintf(out, "u9.exe has no window\n"); return 1; }
    if (IsIconic(game_window)) ShowWindow(game_window, SW_RESTORE);
    fg = GetForegroundWindow();
    if (fg != game_window) {
        /* U9GL's window, in the game's own thread, holds the activation: join that thread's input to move it */
        me = GetCurrentThreadId();
        them = GetWindowThreadProcessId(fg ? fg : game_window, NULL);
        AttachThreadInput(me, them, TRUE);
        SetForegroundWindow(game_window);
        SetActiveWindow(game_window);
        SetFocus(game_window);
        AttachThreadInput(me, them, FALSE);
        Sleep(300);
        if (GetForegroundWindow() != game_window) fprintf(out, "note: the game window did not take the foreground\n");
    }
    return 0;
}

static BOOL CALLBACK list_window(HWND w, LPARAM unused)
{
    char title[128] = "", path[MAX_PATH] = "?";
    DWORD pid = 0, n = sizeof path;
    HANDLE p;
    RECT r;
    (void)unused;
    GetWindowThreadProcessId(w, &pid);
    GetWindowTextA(w, title, sizeof title);
    if ((p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid))) {
        QueryFullProcessImageNameA(p, 0, path, &n);
        CloseHandle(p);
    }
    GetWindowRect(w, &r);
    fprintf(out, "%p pid %lu vis %d iconic %d %ldx%ld at %ld,%ld '%s' %s%s\n", (void *)w, pid, IsWindowVisible(w),
            IsIconic(w), r.right - r.left, r.bottom - r.top, r.left, r.top, title, path,
            w == GetForegroundWindow() ? " FOREGROUND" : "");
    return TRUE;
}

static BYTE vk_of(const char *k)
{
    static const struct { const char *name; BYTE vk; } named[] = {
        {"esc", 0x1B}, {"enter", 0x0D}, {"space", 0x20}, {"tab", 0x09}, {"up", 0x26}, {"down", 0x28},
        {"left", 0x25}, {"right", 0x27}, {"ctrl", 0x11}, {"shift", 0x10}, {"alt", 0x12}, {"backquote", 0xC0},
        {"home", 0x24}, {"end", 0x23}, {"pageup", 0x21}, {"pagedown", 0x22}, {"insert", 0x2D},
        {"delete", 0x2E}, {"backspace", 0x08}, {"minus", 0xBD}, {"period", 0xBE}, {"comma", 0xBC},
        {"slash", 0xBF}};
    size_t i;
    for (i = 0; i < sizeof named / sizeof named[0]; i++)
        if (!_stricmp(k, named[i].name)) return named[i].vk;
    if ((k[0] == 'f' || k[0] == 'F') && isdigit((unsigned char)k[1])) return (BYTE)(0x6F + atoi(k + 1));
    if (strlen(k) == 1 && isalnum((unsigned char)k[0])) return (BYTE)toupper((unsigned char)k[0]);
    return 0;
}

static DWORD ext(BYTE v) { return (v >= 0x21 && v <= 0x28) || v == 0x2D || v == 0x2E ? KEYEVENTF_EXTENDEDKEY : 0; }
static void down(BYTE v) { keybd_event(v, (BYTE)MapVirtualKeyA(v, 0), ext(v), 0); }
static void up(BYTE v) { keybd_event(v, (BYTE)MapVirtualKeyA(v, 0), ext(v) | KEYEVENTF_KEYUP, 0); }

static int tap(const char *spec, int ms)
{
    char buf[64];
    BYTE keys[8];
    int n = 0, i;
    char *part;
    strncpy(buf, spec, sizeof buf - 1);
    buf[sizeof buf - 1] = 0;
    for (part = strtok(buf, "+"); part && n < 8; part = strtok(NULL, "+"))
        if (!(keys[n++] = vk_of(part))) { fprintf(out, "unknown key '%s'\n", part); return 2; }
    if (!n) return 2;
    for (i = 0; i < n - 1; i++) { down(keys[i]); Sleep(50); }
    down(keys[n - 1]); Sleep(ms); up(keys[n - 1]);
    for (i = n - 2; i >= 0; i--) { Sleep(50); up(keys[i]); }
    Sleep(250);
    return 0;
}

/* one command, as words */
static int run(int argc, char **argv)
{
    int i, rc;
    if (argc < 1) return 2;
    if (!strcmp(argv[0], "list")) { EnumWindows(list_window, 0); return 0; }
    if (!strcmp(argv[0], "front")) return front();
    if (!strcmp(argv[0], "tap")) {
        if ((rc = front())) return rc;
        for (i = 1; i < argc; i++) if ((rc = tap(argv[i], 80))) return rc;
        return 0;
    }
    if (!strcmp(argv[0], "hold") && argc == 3) return front() || tap(argv[1], atoi(argv[2]));
    fprintf(out, "usage: u9keys serve <dir> | list | front | tap <key>... | hold <key> <ms>\n");
    return 2;
}

static void serve(const char *dir)
{
    char cmd[MAX_PATH], tmp[MAX_PATH], done[MAX_PATH], line[1024];
    snprintf(cmd, sizeof cmd, "%s\\cmd.txt", dir);
    snprintf(tmp, sizeof tmp, "%s\\done.tmp", dir);
    snprintf(done, sizeof done, "%s\\done.txt", dir);
    for (;;) {
        FILE *in = fopen(cmd, "r");
        int rc = 0;
        if (!in) { Sleep(100); continue; }
        out = fopen(tmp, "w");
        while (rc == 0 && fgets(line, sizeof line, in)) {
            char *words[64];
            int n = 0;
            char *w;
            for (w = strtok(line, " \t\r\n"); w && n < 64; w = strtok(NULL, " \t\r\n")) words[n++] = w;
            if (n && !strcmp(words[0], "quit")) { fclose(in); DeleteFileA(cmd); fprintf(out, "exit 0\n"); fclose(out); MoveFileExA(tmp, done, MOVEFILE_REPLACE_EXISTING); return; }
            if (n) rc = run(n, words);
        }
        fclose(in);
        DeleteFileA(cmd);
        fprintf(out, "exit %d\n", rc);
        fclose(out);
        MoveFileExA(tmp, done, MOVEFILE_REPLACE_EXISTING);
    }
}

int main(int argc, char **argv)
{
    const char *log = getenv("U9KEYS_LOG");
    int rc;
    out = stdout;
    if (log && *log && !(out = fopen(log, "w"))) out = stdout;
    if (argc == 3 && !strcmp(argv[1], "serve")) { serve(argv[2]); return 0; }
    rc = run(argc - 1, argv + 1);
    fprintf(out, "exit %d\n", rc);
    fclose(out);
    return rc;
}
