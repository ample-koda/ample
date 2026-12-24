#include "host_link.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include <wctype.h>

/* the variables the host gets from the player; everything else (DOTNET_STARTUP_HOOKS, COR_PROFILER and the like can load code into the host) stays out */
static const wchar_t *const kept_variables[] = {
    L"SystemRoot", L"SystemDrive", L"windir", L"TEMP", L"TMP", L"LOCALAPPDATA", L"APPDATA", L"USERPROFILE", L"HOMEDRIVE", L"HOMEPATH",
    L"USERNAME", L"USERDOMAIN", L"PATH", L"PATHEXT", L"ProgramData", L"ProgramFiles", L"ProgramFiles(x86)", L"ProgramW6432",
    L"CommonProgramFiles", L"CommonProgramFiles(x86)", L"CommonProgramW6432", L"NUMBER_OF_PROCESSORS", L"PROCESSOR_ARCHITECTURE",
    L"OS", L"AMPLE_HOME", L"AMPLE_FFMPEG",
};

int amp_link_keeps_variable(const wchar_t *entry)
{
    if (!entry || entry[0] == L'=') return 0; /* the hidden per-drive folders ("=C:=...") */
    const wchar_t *eq = wcschr(entry, L'=');
    if (!eq) return 0;
    size_t n = (size_t)(eq - entry);
    for (size_t i = 0; i < sizeof kept_variables / sizeof kept_variables[0]; i++)
    {
        const wchar_t *k = kept_variables[i];
        if (wcslen(k) != n) continue;
        size_t j = 0;
        while (j < n && towlower(k[j]) == towlower(entry[j])) j++;
        if (j == n) return 1;
    }

    return 0;
}

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <bcrypt.h>

struct amp_link
{
    HANDLE pipe;
    HANDLE process; /* a copy of the host's handle: it stays valid when a later connection starts a new host */
    HANDLE event;
};

/* the one host of this process */
static SRWLOCK shared_lock = SRWLOCK_INIT;
static HANDLE shared_process = NULL;
static HANDLE shared_job = NULL;
static DWORD shared_pid = 0;
static wchar_t shared_pipe[96];
static volatile LONG hosts_started = 0;

static void say(char *err, size_t cap, const char *what, DWORD code)
{
    if (err && cap) snprintf(err, cap, "%s (windows error %lu)", what, (unsigned long)code);
}

int amp_link_hosts_started(void)
{
    return (int)hosts_started;
}

int amp_link_default_host_path(const void *anchor, wchar_t *out, size_t cap)
{
    HMODULE module = NULL;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)anchor, &module)) return -1;
    wchar_t path[MAX_PATH * 2];
    DWORD n = GetModuleFileNameW(module, path, (DWORD)(sizeof path / sizeof path[0]));
    if (n == 0 || n >= sizeof path / sizeof path[0]) return -1;
    /* the module sits in <vlc>\plugins\demux or in <AMPLE>\vlc-plugin\plugins\<target>; the host and its files two folders up, in ample\ (the plugin
       folders are scanned for dll files, so the host stays out of them) */
    static const wchar_t name[] = L"ample-vlc-host.exe";
    wchar_t *slash = wcsrchr(path, L'\\');
    if (!slash) return -1;
    slash[1] = L'\0';
    wchar_t root[MAX_PATH * 2];
    wcscpy(root, path);
    for (int up = 0; up < 2; up++)
    {
        size_t len = wcslen(root);
        if (len > 0 && root[len - 1] == L'\\') root[--len] = L'\0';
        wchar_t *cut = wcsrchr(root, L'\\');
        if (!cut) return -1;
        cut[1] = L'\0';
    }

    static const wchar_t folder[] = L"ample\\";
    if (wcslen(root) + wcslen(folder) + wcslen(name) + 1 <= cap)
    {
        wcscpy(out, root);
        wcscat(out, folder);
        wcscat(out, name);
        if (GetFileAttributesW(out) != INVALID_FILE_ATTRIBUTES) return 0;
    }

    /* else next to the module (a build folder) */
    if (wcslen(path) + wcslen(name) + 1 > cap) return -1;
    wcscpy(out, path);
    wcscat(out, name);
    return 0;
}

static int random_name(wchar_t *out, size_t cap)
{
    unsigned char bytes[16];
    if (BCryptGenRandom(NULL, bytes, sizeof bytes, BCRYPT_USE_SYSTEM_PREFERRED_RNG) != 0) return -1;
    if (cap < 11 + 32 + 1) return -1;
    wcscpy(out, L"ample-vlc-");
    for (int i = 0; i < 16; i++) swprintf(out + 10 + 2 * i, 3, L"%02x", bytes[i]);
    return 0;
}

/* a copy of this process's environment with only the kept variables, and NoDefaultCurrentDirectoryInExePath so a program the host starts by name
   (ffmpeg) is never taken from the working folder; NULL on failure */
static wchar_t *host_environment(void)
{
    wchar_t *all = GetEnvironmentStringsW();
    if (!all) return NULL;
    static const wchar_t extra[] = L"NoDefaultCurrentDirectoryInExePath=1";
    size_t size = wcslen(extra) + 2;
    for (wchar_t *e = all; *e; e += wcslen(e) + 1) size += wcslen(e) + 1;
    wchar_t *block = (wchar_t *)calloc(size, sizeof(wchar_t)), *at = block;
    if (block)
    {
        for (wchar_t *e = all; *e; e += wcslen(e) + 1)
        {
            if (!amp_link_keeps_variable(e)) continue;
            wcscpy(at, e);
            at += wcslen(e) + 1;
        }

        wcscpy(at, extra);
        at += wcslen(extra) + 1;
        *at = L'\0';
    }

    FreeEnvironmentStringsW(all);
    return block;
}

/* starts the host under a new pipe name; the caller holds shared_lock */
static int start_host(const wchar_t *host_exe, char *err, size_t err_cap)
{
    wchar_t folder[MAX_PATH * 2], command[2048], name[64];
    if (wcslen(host_exe) >= sizeof folder / sizeof folder[0]) return -1;
    wcscpy(folder, host_exe);
    wchar_t *slash = wcsrchr(folder, L'\\');
    if (!slash)
    {
        say(err, err_cap, "the host path has no folder", 0);
        return -1;
    }

    *slash = L'\0';
    if (random_name(name, sizeof name / sizeof name[0]) != 0)
    {
        say(err, err_cap, "no random name", 0);
        return -1;
    }

    if (!shared_job)
    {
        shared_job = CreateJobObjectW(NULL, NULL);
        if (!shared_job)
        {
            say(err, err_cap, "cannot make a job", GetLastError());
            return -1;
        }

        JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits;
        memset(&limits, 0, sizeof limits);
        limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; /* the job is closed when the player ends: so is the host */
        SetInformationJobObject(shared_job, JobObjectExtendedLimitInformation, &limits, sizeof limits);
    }

    /* only fixed text, the random name and this process's id go on the command line: the file that is opened travels in an OPEN message */
    swprintf(command, sizeof command / sizeof command[0], L"\"%ls\" --serve %ls --client-pid %lu", host_exe, name, (unsigned long)GetCurrentProcessId());
    wchar_t *environment = host_environment();
    STARTUPINFOW si;
    PROCESS_INFORMATION pi;
    memset(&si, 0, sizeof si);
    si.cb = sizeof si;
    memset(&pi, 0, sizeof pi);
    BOOL ok = CreateProcessW(host_exe, command, NULL, NULL, FALSE, CREATE_NO_WINDOW | CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT, environment, folder, &si, &pi);
    DWORD started = ok ? 0 : GetLastError();
    free(environment);
    if (!ok)
    {
        say(err, err_cap, "cannot start the host", started);
        return -1;
    }

    AssignProcessToJobObject(shared_job, pi.hProcess);
    ResumeThread(pi.hThread);
    CloseHandle(pi.hThread);
    if (shared_process) CloseHandle(shared_process);
    shared_process = pi.hProcess;
    shared_pid = pi.dwProcessId;
    swprintf(shared_pipe, sizeof shared_pipe / sizeof shared_pipe[0], L"\\\\.\\pipe\\%ls", name);
    InterlockedIncrement(&hosts_started);
    return 0;
}

static int host_running(void)
{
    return shared_process && WaitForSingleObject(shared_process, 0) == WAIT_TIMEOUT;
}

/* connects to the shared host's pipe until the deadline; the caller holds shared_lock. INVALID_HANDLE_VALUE when it could not. */
static HANDLE connect_pipe(ULONGLONG deadline, DWORD *why)
{
    *why = 0;
    while (GetTickCount64() < deadline)
    {
        /* identification only: the host may ask who connected, never act as this player */
        HANDLE pipe = CreateFileW(shared_pipe, GENERIC_READ | GENERIC_WRITE, 0, NULL, OPEN_EXISTING,
                                  FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, NULL);
        if (pipe != INVALID_HANDLE_VALUE)
        {
            ULONG server = 0;
            if (GetNamedPipeServerProcessId(pipe, &server) && server == shared_pid) return pipe;
            CloseHandle(pipe); /* someone else's pipe under this name: never talk to it */
            *why = ERROR_ACCESS_DENIED;
            return INVALID_HANDLE_VALUE;
        }

        DWORD e = GetLastError();
        *why = e;
        if (!host_running()) return INVALID_HANDLE_VALUE;
        if (e == ERROR_PIPE_BUSY) WaitNamedPipeW(shared_pipe, 100);
        else if (e == ERROR_FILE_NOT_FOUND) Sleep(20); /* the host is still starting */
        else return INVALID_HANDLE_VALUE;
    }

    return INVALID_HANDLE_VALUE;
}

amp_link *amp_link_connect(const wchar_t *host_exe, int connect_timeout_ms, char *err, size_t err_cap)
{
    if (!host_exe || wcschr(host_exe, L'"') != NULL)
    {
        say(err, err_cap, "no usable host path", 0);
        return NULL;
    }

    if (GetFileAttributesW(host_exe) == INVALID_FILE_ATTRIBUTES)
    {
        say(err, err_cap, "ample-vlc-host.exe was not found next to the plugin", GetLastError());
        return NULL;
    }

    amp_link *l = (amp_link *)calloc(1, sizeof *l);
    if (!l) return NULL;
    l->pipe = INVALID_HANDLE_VALUE;
    l->event = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (!l->event)
    {
        say(err, err_cap, "cannot make an event", GetLastError());
        free(l);
        return NULL;
    }

    ULONGLONG deadline = GetTickCount64() + (ULONGLONG)(connect_timeout_ms < 0 ? 10000 : connect_timeout_ms);
    AcquireSRWLockExclusive(&shared_lock);
    /* two tries: a host that ends its keep-alive time just as this connects is waited for and started again */
    for (int attempt = 0; attempt < 2 && l->pipe == INVALID_HANDLE_VALUE; attempt++)
    {
        if (!host_running() && start_host(host_exe, err, err_cap) != 0) break;
        DWORD why = 0;
        l->pipe = connect_pipe(deadline, &why);
        if (l->pipe != INVALID_HANDLE_VALUE) break;
        if (why == ERROR_ACCESS_DENIED)
        {
            say(err, err_cap, "the pipe does not belong to the host this plugin started", why);
            break;
        }

        if (host_running()) WaitForSingleObject(shared_process, 3000);
        if (host_running())
        {
            say(err, err_cap, "the host did not take the connection in time", why);
            break;
        }

        say(err, err_cap, "the host ended before it took the connection", why);
    }

    if (l->pipe != INVALID_HANDLE_VALUE && !DuplicateHandle(GetCurrentProcess(), shared_process, GetCurrentProcess(), &l->process, SYNCHRONIZE, FALSE, 0))
    {
        l->process = NULL;
    }

    ReleaseSRWLockExclusive(&shared_lock);
    if (l->pipe == INVALID_HANDLE_VALUE)
    {
        amp_link_close(l);
        return NULL;
    }

    return l;
}

static int link_io(amp_link *l, int writing, void *buffer, size_t n, int timeout_ms)
{
    size_t done = 0;
    ULONGLONG t0 = GetTickCount64();
    while (done < n)
    {
        OVERLAPPED ov;
        memset(&ov, 0, sizeof ov);
        ov.hEvent = l->event;
        ResetEvent(l->event);
        DWORD chunk = (DWORD)((n - done) < (1u << 20) ? (n - done) : (1u << 20)), got = 0;
        BOOL ok = writing ? WriteFile(l->pipe, (const char *)buffer + done, chunk, &got, &ov) : ReadFile(l->pipe, (char *)buffer + done, chunk, &got, &ov);
        if (!ok)
        {
            DWORD e = GetLastError();
            if (e != ERROR_IO_PENDING) return (e == ERROR_BROKEN_PIPE || e == ERROR_PIPE_NOT_CONNECTED || e == ERROR_NO_DATA) ? AMP_IO_CLOSED : AMP_IO_ERROR;
            ULONGLONG used = GetTickCount64() - t0;
            DWORD left = timeout_ms < 0 ? INFINITE : (used >= (ULONGLONG)timeout_ms ? 0 : (DWORD)((ULONGLONG)timeout_ms - used));
            if (WaitForSingleObject(l->event, left) == WAIT_TIMEOUT)
            {
                CancelIoEx(l->pipe, &ov);
                GetOverlappedResult(l->pipe, &ov, &got, TRUE);
                done += got;
                if (done >= n) return AMP_IO_OK;
                return done == 0 ? AMP_IO_TIMEOUT : AMP_IO_ERROR; /* bytes were moved: the stream is not at a message border any more */
            }

            if (!GetOverlappedResult(l->pipe, &ov, &got, FALSE))
            {
                DWORD e2 = GetLastError();
                return (e2 == ERROR_BROKEN_PIPE || e2 == ERROR_PIPE_NOT_CONNECTED) ? AMP_IO_CLOSED : AMP_IO_ERROR;
            }
        }

        if (got == 0) return AMP_IO_CLOSED;
        done += got;
    }

    return AMP_IO_OK;
}

int amp_link_read(void *link, void *buf, size_t n, int timeout_ms)
{
    return link_io((amp_link *)link, 0, buf, n, timeout_ms);
}

int amp_link_write(void *link, const void *buf, size_t n, int timeout_ms)
{
    return link_io((amp_link *)link, 1, (void *)buf, n, timeout_ms);
}

int amp_link_alive(amp_link *l)
{
    return l && l->process && WaitForSingleObject(l->process, 0) == WAIT_TIMEOUT;
}

void amp_link_close(amp_link *l)
{
    if (!l) return;
    if (l->pipe != INVALID_HANDLE_VALUE) CloseHandle(l->pipe);
    if (l->process) CloseHandle(l->process);
    if (l->event) CloseHandle(l->event);
    free(l);
}

#else /* not Windows: the pipe code is written for Windows first; the codec and the client above it are portable */

struct amp_link { int unused; };

int amp_link_default_host_path(const void *anchor, wchar_t *out, size_t cap) { (void)anchor; (void)out; (void)cap; return -1; }
amp_link *amp_link_connect(const wchar_t *h, int t, char *err, size_t cap) { (void)h; (void)t; if (err && cap) snprintf(err, cap, "not implemented on this system"); return NULL; }
int amp_link_read(void *l, void *b, size_t n, int t) { (void)l; (void)b; (void)n; (void)t; return AMP_IO_ERROR; }
int amp_link_write(void *l, const void *b, size_t n, int t) { (void)l; (void)b; (void)n; (void)t; return AMP_IO_ERROR; }
int amp_link_alive(amp_link *l) { (void)l; return 0; }
void amp_link_close(amp_link *l) { (void)l; }
int amp_link_hosts_started(void) { return 0; }

#endif
