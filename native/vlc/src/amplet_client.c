#include "amplet_client.h"

#include <stdlib.h>
#include <string.h>

#define BODY_TIMEOUT_MS 5000 /* the rest of a message that has begun */
#define OPEN_SLICE_MS 250    /* an open waits for the next message in pieces this long, and asks between them whether the song is still wanted */
#define MAX_SKIPPED 64       /* STATUS or old-place messages skipped in one call before the caller gets a turn; PROGRESS and META do not count */

int amp_client_init(amp_client *c, amp_transport io)
{
    memset(c, 0, sizeof *c);
    c->io = io;
    c->payload_cap = AMP_MAX_PAYLOAD;
    c->payload = (uint8_t *)malloc(c->payload_cap);
    if (!c->payload) return AMP_IO_ERROR;
    c->generation = 1;
    return AMP_IO_OK;
}

void amp_client_free(amp_client *c)
{
    free(c->payload);
    c->payload = NULL;
}

static int send_frame(amp_client *c, uint16_t type, uint64_t generation, const uint8_t *payload, uint32_t length, int timeout_ms)
{
    uint8_t *buf = (uint8_t *)malloc((size_t)AMP_HDR_SIZE + length);
    if (!buf) return AMP_IO_ERROR;
    int n = amp_encode_frame(buf, (size_t)AMP_HDR_SIZE + length, type, generation, payload, length);
    int r = n < 0 ? AMP_IO_ERROR : c->io.write(c->io.ctx, buf, (size_t)n, timeout_ms);
    free(buf);
    return r;
}

int amp_client_simple(amp_client *c, uint16_t type, int timeout_ms)
{
    return send_frame(c, type, c->generation, NULL, 0, timeout_ms);
}

/* reads one message into c->payload; the first byte waits for timeout_ms, the rest of the message must follow */
static int recv_frame(amp_client *c, int timeout_ms, amp_header *h)
{
    uint8_t hdr[AMP_HDR_SIZE];
    int r = c->io.read(c->io.ctx, hdr, 1, timeout_ms);
    if (r != AMP_IO_OK) return r;
    r = c->io.read(c->io.ctx, hdr + 1, AMP_HDR_SIZE - 1, BODY_TIMEOUT_MS);
    if (r == AMP_IO_TIMEOUT) return AMP_IO_BAD; /* a half message cannot be recovered */
    if (r != AMP_IO_OK) return r;
    if (amp_get_header(hdr, h) != AMP_OK) return AMP_IO_BAD;
    if (h->length > 0)
    {
        r = c->io.read(c->io.ctx, c->payload, h->length, BODY_TIMEOUT_MS);
        if (r == AMP_IO_TIMEOUT) return AMP_IO_BAD;
        if (r != AMP_IO_OK) return r;
    }

    return AMP_IO_OK;
}

int amp_client_handshake(amp_client *c, int timeout_ms)
{
    uint8_t payload[6];
    int n = amp_build_hello(payload, sizeof payload);
    int r = send_frame(c, AMP_HELLO, 0, payload, (uint32_t)n, timeout_ms);
    if (r != AMP_IO_OK) return r;
    amp_header h;
    r = recv_frame(c, timeout_ms, &h);
    if (r != AMP_IO_OK) return r;
    uint16_t version;
    uint32_t max_payload, prebuffer;
    if (h.type != AMP_HELLO_OK || amp_parse_hello_ok(c->payload, h.length, &version, &max_payload, &prebuffer) != AMP_OK) return AMP_IO_BAD;
    if (version < AMP_VERSION || version > AMP_LEVEL) return AMP_IO_BAD;
    c->level = version;
    c->host_prebuffer_ms = prebuffer;
    return AMP_IO_OK;
}

static int note_meta(amp_client *c, const amp_header *h)
{
    if (c->level < 3 || amp_parse_meta(c->payload, h->length, &c->meta) != AMP_OK) return AMP_IO_BAD;
    c->has_meta = 1;
    return AMP_IO_OK;
}

/* notes a PROGRESS message; a malformed one breaks the protocol */
static int note_progress(amp_client *c, const amp_header *h)
{
    amp_progress p;
    if (amp_parse_progress(c->payload, h->length, &p) != AMP_OK) return AMP_IO_BAD;
    c->progress = p;
    c->progress_count++;
    if (c->on_progress) c->on_progress(c->progress_user, &p);
    return AMP_IO_OK;
}

int amp_client_open(amp_client *c, const char *path_utf8, uint8_t mode, uint8_t flags, amp_info *info, uint32_t *err_code, char *err_text, size_t err_cap,
                    int timeout_ms, int limit_ms)
{
    if ((flags & AMP_OPEN_DESCRIBE) && c->level < 3) return AMP_IO_BAD; /* an older host would open it to play */
    uint8_t *payload = (uint8_t *)malloc(4 + (size_t)AMP_MAX_PATH);
    if (!payload) return AMP_IO_ERROR;
    int n = amp_build_open(payload, 4 + (size_t)AMP_MAX_PATH, mode, flags, path_utf8);
    int r = n < 0 ? AMP_IO_ERROR : send_frame(c, AMP_OPEN, c->generation, payload, (uint32_t)n, timeout_ms);
    free(payload);
    if (r != AMP_IO_OK) return r;
    /* a song that takes long to load sends PROGRESS about four times a second: those are not skipped messages (an open of more than 16 s failed
       when they were counted). Silence and the length of the whole open have a bound each, and a host that says nothing does not delay a Stop */
    int skipped = 0, silent = 0;
    int64_t began = c->now_ms ? c->now_ms(c->progress_user) : 0;
    while (skipped < MAX_SKIPPED)
    {
        if (c->cancelled && c->cancelled(c->progress_user)) return AMP_IO_CANCELLED;
        if (c->now_ms && limit_ms >= 0 && c->now_ms(c->progress_user) - began > limit_ms) return AMP_IO_TIMEOUT;
        amp_header h;
        int slice = timeout_ms < 0 || timeout_ms - silent > OPEN_SLICE_MS ? OPEN_SLICE_MS : timeout_ms - silent;
        r = recv_frame(c, slice, &h);
        if (r == AMP_IO_TIMEOUT)
        {
            if (timeout_ms < 0) continue;
            silent += slice;
            if (silent >= timeout_ms) return AMP_IO_TIMEOUT;
            continue;
        }

        if (r != AMP_IO_OK) return r;
        silent = 0;
        if (h.type == AMP_INFO) return amp_parse_info(c->payload, h.length, info) == AMP_OK ? 0 : AMP_IO_BAD;
        if (h.type == AMP_ERROR) return amp_parse_error(c->payload, h.length, err_code, err_text, err_cap) == AMP_OK ? 1 : AMP_IO_BAD;
        if (h.type == AMP_PROGRESS && c->level >= 2)
        {
            if (note_progress(c, &h) != AMP_IO_OK) return AMP_IO_BAD;
            if (!c->now_ms && limit_ms >= 0 && c->progress.elapsed_ms > (uint64_t)limit_ms) return AMP_IO_TIMEOUT;
            continue;
        }

        if (h.type == AMP_META)
        {
            if (note_meta(c, &h) != AMP_IO_OK) return AMP_IO_BAD;
            continue;
        }

        if (h.type != AMP_STATUS) return AMP_IO_BAD;
        skipped++;
    }

    return AMP_IO_BAD;
}

int amp_client_seek(amp_client *c, int64_t frame, int timeout_ms)
{
    uint8_t payload[8];
    int n = amp_build_seek(payload, sizeof payload, frame);
    if (n < 0) return AMP_IO_ERROR;
    c->generation++;
    c->outstanding = 0;
    return send_frame(c, AMP_SEEK, c->generation, payload, (uint32_t)n, timeout_ms);
}

int amp_client_grant(amp_client *c, uint32_t frames, int timeout_ms)
{
    uint8_t payload[4];
    int n = amp_build_pull(payload, sizeof payload, frames);
    int r = send_frame(c, AMP_PULL, c->generation, payload, (uint32_t)n, timeout_ms);
    if (r == AMP_IO_OK) c->outstanding += frames;
    return r;
}

amp_next amp_client_next(amp_client *c, int timeout_ms, uint64_t *start_frame, uint32_t *frames, const uint8_t **data,
                         uint32_t *err_code, char *err_text, size_t err_cap)
{
    for (int i = 0; i < MAX_SKIPPED; i++)
    {
        amp_header h;
        int r = recv_frame(c, timeout_ms, &h);
        if (r == AMP_IO_TIMEOUT) return AMP_NEXT_WAIT;
        if (r == AMP_IO_CLOSED) return AMP_NEXT_CLOSED;
        if (r != AMP_IO_OK) return AMP_NEXT_BAD;
        switch (h.type)
        {
        case AMP_STATUS:
        {
            amp_status s;
            if (amp_parse_status(c->payload, h.length, &s) != AMP_OK) return AMP_NEXT_BAD;
            c->last_state = s.state;
            break;
        }
        case AMP_PROGRESS:
            /* a host of level 1 never sends it: from one that was not asked, it is a broken stream */
            if (c->level < 2 || note_progress(c, &h) != AMP_IO_OK) return AMP_NEXT_BAD;
            break;
        case AMP_META:
            if (note_meta(c, &h) != AMP_IO_OK) return AMP_NEXT_BAD;
            break;
        case AMP_PCM:
        {
            if (amp_parse_pcm(c->payload, h.length, start_frame, frames, data) != AMP_OK) return AMP_NEXT_BAD;
            if (h.generation != c->generation)
            {
                c->dropped++; /* frames of the place before a seek: never played */
                break;
            }

            c->outstanding = c->outstanding > *frames ? c->outstanding - *frames : 0;
            return AMP_NEXT_PCM;
        }
        case AMP_END:
            if (h.generation != c->generation)
            {
                c->dropped++;
                break;
            }

            return AMP_NEXT_END;
        case AMP_ERROR:
            if (amp_parse_error(c->payload, h.length, err_code, err_text, err_cap) != AMP_OK) return AMP_NEXT_BAD;
            return AMP_NEXT_ERROR;
        default:
            return AMP_NEXT_BAD;
        }
    }

    return AMP_NEXT_WAIT;
}
