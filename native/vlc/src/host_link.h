/* Starts ample-vlc-host once per player process and talks to it over named pipes (plan/vlc/PLAN.md, "One host per VLC"). Windows only in this phase. */
#ifndef AMPLET_HOST_LINK_H
#define AMPLET_HOST_LINK_H

#include <stddef.h>
#include <wchar.h>

#include "amplet_client.h"

#ifdef __cplusplus
extern "C" {
#endif

typedef struct amp_link amp_link;

/* The host next to the module that holds `anchor` (a function of the plugin): <module>\..\..\ample\ample-vlc-host.exe, which is <vlc>\ample for a module
   in <vlc>\plugins\demux and <AMPLE>\vlc-plugin\ample for one in <AMPLE>\vlc-plugin\plugins\<target>; else next to the module. The host is never named
   by the file being opened. Returns 0 on success. wchar_t is the Windows path type; on other systems this returns -1. */
int amp_link_default_host_path(const void *anchor, wchar_t *out, size_t cap);

/* One connection to the shared host of this process. The first call starts the host (in a job object that ends it with the player, with a short list of
   environment variables and its own folder as the working folder) under a random pipe name; every later call connects to the same host while it runs,
   and starts a new one when it has ended (the host ends by itself after its keep-alive time without connections). The pipe is checked to belong to the
   host process this plugin started. Returns NULL and a text in err on failure. */
amp_link *amp_link_connect(const wchar_t *host_exe, int connect_timeout_ms, char *err, size_t err_cap);

/* exact reads and writes with a timeout; AMP_IO_* results */
int amp_link_read(void *link, void *buf, size_t n, int timeout_ms);
int amp_link_write(void *link, const void *buf, size_t n, int timeout_ms);

/* 1 while the host process of this connection runs */
int amp_link_alive(amp_link *link);

/* closes this connection; the host keeps running for the other connections and its keep-alive time */
void amp_link_close(amp_link *link);

/* how many hosts this process has started (for the log and the tests) */
int amp_link_hosts_started(void);

/* the names the host's environment keeps (case-insensitive, compared up to '='); exposed for the native tests */
int amp_link_keeps_variable(const wchar_t *entry);

#ifdef __cplusplus
}
#endif

#endif
