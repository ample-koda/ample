/* The player side of the protocol over any byte transport. The plugin gives it a named pipe; the native tests give it a buffer. */
#ifndef AMPLET_CLIENT_H
#define AMPLET_CLIENT_H

#include "amplet_protocol.h"

#ifdef __cplusplus
extern "C" {
#endif

#define AMP_IO_OK 0
#define AMP_IO_ERROR (-1)
#define AMP_IO_TIMEOUT (-2)
#define AMP_IO_CLOSED (-3)
#define AMP_IO_BAD (-4) /* a message that breaks the protocol */
#define AMP_IO_CANCELLED (-5) /* the player does not want the song any more (amp_client.cancelled) */

/* both functions move exactly n bytes or fail; a timeout may be given only before the first byte is moved */
typedef struct
{
    void *ctx;
    int (*read)(void *ctx, void *buf, size_t n, int timeout_ms);
    int (*write)(void *ctx, const void *buf, size_t n, int timeout_ms);
} amp_transport;

typedef struct
{
    amp_transport io;
    uint8_t *payload;      /* the last payload read; valid until the next read */
    size_t payload_cap;
    uint64_t generation;   /* the place the player wants frames of */
    uint64_t outstanding;  /* frames granted and not yet delivered */
    uint8_t last_state;    /* the last STATUS state */
    uint64_t dropped;      /* messages of an older place that were dropped */
    uint16_t level;        /* the level the host answered in HELLO_OK: 1, or 2 when it sends PROGRESS */
    amp_progress progress; /* the last PROGRESS */
    uint64_t progress_count; /* how many PROGRESS messages came; 0 means the host never sent one (keep the version 1 behaviour) */
    void (*on_progress)(void *user, const amp_progress *progress); /* called for each PROGRESS, on the thread that reads; may be NULL */
    int (*cancelled)(void *user); /* asked during an open, with each PROGRESS and at least every 250 ms: not 0 ends the open; may be NULL */
    int64_t (*now_ms)(void *user); /* the player's clock, for the limit of an open; NULL: the clock in the host's PROGRESS */
    void *progress_user;        /* given to the three */
    uint32_t host_prebuffer_ms; /* the host's prebuffer setting (level 3), or AMP_NO_PREBUFFER */
    amp_meta meta;              /* the last META */
    int has_meta;
} amp_client;

typedef enum
{
    AMP_NEXT_PCM,    /* frames are in *data */
    AMP_NEXT_END,    /* the current place ended */
    AMP_NEXT_ERROR,  /* the host reported an error: *err_code, err_text */
    AMP_NEXT_WAIT,   /* nothing arrived within the time */
    AMP_NEXT_CLOSED, /* the host went away */
    AMP_NEXT_BAD     /* the stream broke the protocol; the connection is unusable */
} amp_next;

int amp_client_init(amp_client *c, amp_transport io);
void amp_client_free(amp_client *c);

/* a message without payload, stamped with the current generation */
int amp_client_simple(amp_client *c, uint16_t type, int timeout_ms);

/* HELLO and HELLO_OK: AMP_IO_OK, or a negative AMP_IO_*, or AMP_IO_BAD (also for another version) */
int amp_client_handshake(amp_client *c, int timeout_ms);

/* OPEN and its answer: 0 for INFO (filled in), 1 for ERROR (code and text filled in), or a negative AMP_IO_*.
   flags: 0, or AMP_OPEN_DESCRIBE (level 3 hosts only). timeout_ms bounds each wait: a host that says nothing for that long is lost. limit_ms bounds the whole
   open of a host that tells that it works, by the player's clock (now_ms), or by the clock in the host's PROGRESS without one. */
int amp_client_open(amp_client *c, const char *path_utf8, uint8_t mode, uint8_t flags, amp_info *info, uint32_t *err_code, char *err_text, size_t err_cap,
                    int timeout_ms, int limit_ms);

/* moves the wanted place: a new generation, no grant outstanding, and SEEK sent */
int amp_client_seek(amp_client *c, int64_t frame, int timeout_ms);

/* grants frames */
int amp_client_grant(amp_client *c, uint32_t frames, int timeout_ms);

/* waits up to timeout_ms for the next thing that matters; STATUS is noted, a message of another place is dropped */
amp_next amp_client_next(amp_client *c, int timeout_ms, uint64_t *start_frame, uint32_t *frames, const uint8_t **data,
                         uint32_t *err_code, char *err_text, size_t err_cap);

#ifdef __cplusplus
}
#endif

#endif
