/* Frame codec of the AMPLE host protocol, version 1 (plan/vlc/PROTOCOL.md). No VLC, no operating system calls: tested on its own. */
#ifndef AMPLET_PROTOCOL_H
#define AMPLET_PROTOCOL_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define AMP_VERSION 1 /* the version in every frame header */
#define AMP_LEVEL 3   /* the newest feature level this side speaks, sent in HELLO: 2 adds PROGRESS; 3 adds META, the describe-only OPEN and the
                          host's settings in HELLO_OK */
#define AMP_HDR_SIZE 20
#define AMP_MAX_PAYLOAD (1u << 20)
#define AMP_MAX_PATH 32768
#define AMP_MAX_RATE 384000                  /* the highest sample rate a host may announce */
#define AMP_MAX_FRAMES (UINT64_C(1) << 40)   /* about 290 days at 44.1 kHz: a length or a frame number past it is a broken stream */
#define AMP_OPEN_DESCRIBE 0x02               /* OPEN flag (level 3): read the song's title and length only, never play it (a playlist scan) */
#define AMP_OPEN_HOST_MODE 0x04              /* OPEN flag (level 3): the player names no mode; the host's setting picks it */
#define AMP_NO_PREBUFFER UINT32_C(0xFFFFFFFF) /* HELLO_OK: the host has no prebuffer setting */

enum amp_type
{
    AMP_HELLO = 1, AMP_HELLO_OK, AMP_OPEN, AMP_INFO, AMP_PLAY, AMP_PAUSE, AMP_SEEK,
    AMP_PULL, AMP_PCM, AMP_STATUS, AMP_END, AMP_ERROR, AMP_CANCEL, AMP_BYE,
    AMP_PROGRESS, /* 15: host to a plugin that announced level 2 */
    AMP_META      /* 16: host to a plugin that announced level 3, before INFO: "key<TAB>value" lines */
};

enum amp_progress_state { AMP_PR_LOADING = 0, AMP_PR_RENDERING = 1, AMP_PR_PLAYING = 2, AMP_PR_SEEKING = 3 };

enum amp_error_code
{
    AMP_ERR_NONE = 0, AMP_ERR_PROTOCOL = 1, AMP_ERR_VERSION = 2, AMP_ERR_OPEN_FAILED = 3, AMP_ERR_UNSUPPORTED_MODE = 4,
    AMP_ERR_INVALID_PACKAGE = 5, AMP_ERR_TIMEOUT = 6, AMP_ERR_INTERNAL = 7, AMP_ERR_UNTRUSTED_PLUGIN = 8, AMP_ERR_CANCELLED = 9
};

enum amp_mode { AMP_MODE_FROM_SONG = 0, AMP_MODE_EXACT = 1, AMP_MODE_DYNAMIC = 2, AMP_MODE_QUICK = 3 };

enum amp_state { AMP_ST_BUFFERING = 0, AMP_ST_PLAYING = 1, AMP_ST_PAUSED = 2, AMP_ST_ENDED = 3 };

/* results of the codec functions */
#define AMP_OK 0
#define AMP_E_MAGIC (-1)
#define AMP_E_VERSION (-2)
#define AMP_E_TYPE (-3)
#define AMP_E_LENGTH (-4)
#define AMP_E_SHORT (-5)
#define AMP_E_ARG (-6)

typedef struct
{
    uint16_t version;
    uint16_t type;
    uint32_t length;
    uint64_t generation;
} amp_header;

typedef struct
{
    uint32_t rate;
    uint16_t channels;
    uint64_t frames;
    uint8_t mode;
    uint8_t flags; /* bit 0: float source */
    char title[256];
    char warnings[512];
} amp_info;

/* what META says about a song; a key the plugin does not know is skipped */
typedef struct
{
    char title[256];
    char artist[256];
    char description[512];
    char encoded_by[128];
    char date[32];
} amp_meta;

typedef struct
{
    uint8_t state;
    uint64_t underruns;
    uint64_t position;
} amp_status;

typedef struct
{
    uint8_t state;       /* enum amp_progress_state */
    uint64_t rendered;   /* frames from the start that the host has rendered and kept */
    uint64_t total;      /* frames of the song; 0 while it is not known */
    uint64_t elapsed_ms; /* since HELLO */
} amp_progress;

void amp_put_u16(uint8_t *p, uint16_t v);
void amp_put_u32(uint8_t *p, uint32_t v);
void amp_put_u64(uint8_t *p, uint64_t v);
uint16_t amp_get_u16(const uint8_t *p);
uint32_t amp_get_u32(const uint8_t *p);
uint64_t amp_get_u64(const uint8_t *p);

/* writes the 20 header bytes */
void amp_put_header(uint8_t out[AMP_HDR_SIZE], uint16_t type, uint32_t length, uint64_t generation);

/* AMP_OK, or AMP_E_MAGIC, AMP_E_VERSION, AMP_E_TYPE, AMP_E_LENGTH (over AMP_MAX_PAYLOAD) */
int amp_get_header(const uint8_t in[AMP_HDR_SIZE], amp_header *h);

/* header and payload in one buffer; returns the bytes written, or a negative AMP_E_* */
int amp_encode_frame(uint8_t *out, size_t cap, uint16_t type, uint64_t generation, const uint8_t *payload, uint32_t length);

/* payload builders: return the payload length, or a negative AMP_E_* */
int amp_build_hello(uint8_t *out, size_t cap);
int amp_build_open(uint8_t *out, size_t cap, uint8_t mode, uint8_t flags, const char *path_utf8);
int amp_build_seek(uint8_t *out, size_t cap, int64_t frame);
int amp_build_pull(uint8_t *out, size_t cap, uint32_t frames);

/* payload parsers: AMP_OK or a negative AMP_E_* */
int amp_parse_hello(const uint8_t *p, uint32_t n, uint16_t *version, uint32_t *max_payload);
/* HELLO_OK of level 3 carries the host's prebuffer setting in milliseconds after the HELLO fields; an older host's answer gives AMP_NO_PREBUFFER */
int amp_parse_hello_ok(const uint8_t *p, uint32_t n, uint16_t *version, uint32_t *max_payload, uint32_t *prebuffer_ms);
int amp_parse_meta(const uint8_t *p, uint32_t n, amp_meta *meta);
int amp_parse_info(const uint8_t *p, uint32_t n, amp_info *info);
int amp_parse_status(const uint8_t *p, uint32_t n, amp_status *status);
int amp_parse_progress(const uint8_t *p, uint32_t n, amp_progress *progress);
int amp_parse_pcm(const uint8_t *p, uint32_t n, uint64_t *start_frame, uint32_t *frames, const uint8_t **data);
int amp_parse_error(const uint8_t *p, uint32_t n, uint32_t *code, char *text, size_t text_cap);

#ifdef __cplusplus
}
#endif

#endif
