#include "amplet_protocol.h"

#include <string.h>

void amp_put_u16(uint8_t *p, uint16_t v)
{
    p[0] = (uint8_t)(v & 0xFF);
    p[1] = (uint8_t)(v >> 8);
}

void amp_put_u32(uint8_t *p, uint32_t v)
{
    for (int i = 0; i < 4; i++) p[i] = (uint8_t)(v >> (8 * i));
}

void amp_put_u64(uint8_t *p, uint64_t v)
{
    for (int i = 0; i < 8; i++) p[i] = (uint8_t)(v >> (8 * i));
}

uint16_t amp_get_u16(const uint8_t *p)
{
    return (uint16_t)(p[0] | (p[1] << 8));
}

uint32_t amp_get_u32(const uint8_t *p)
{
    uint32_t v = 0;
    for (int i = 3; i >= 0; i--) v = (v << 8) | p[i];
    return v;
}

uint64_t amp_get_u64(const uint8_t *p)
{
    uint64_t v = 0;
    for (int i = 7; i >= 0; i--) v = (v << 8) | p[i];
    return v;
}

void amp_put_header(uint8_t out[AMP_HDR_SIZE], uint16_t type, uint32_t length, uint64_t generation)
{
    out[0] = 'A';
    out[1] = 'M';
    out[2] = 'P';
    out[3] = 'V';
    amp_put_u16(out + 4, AMP_VERSION);
    amp_put_u16(out + 6, type);
    amp_put_u32(out + 8, length);
    amp_put_u64(out + 12, generation);
}

int amp_get_header(const uint8_t in[AMP_HDR_SIZE], amp_header *h)
{
    if (!in || !h) return AMP_E_ARG;
    if (memcmp(in, "AMPV", 4) != 0) return AMP_E_MAGIC;
    h->version = amp_get_u16(in + 4);
    if (h->version != AMP_VERSION) return AMP_E_VERSION;
    h->type = amp_get_u16(in + 6);
    if (h->type < AMP_HELLO || h->type > AMP_META) return AMP_E_TYPE;
    h->length = amp_get_u32(in + 8);
    if (h->length > AMP_MAX_PAYLOAD) return AMP_E_LENGTH;
    h->generation = amp_get_u64(in + 12);
    return AMP_OK;
}

int amp_encode_frame(uint8_t *out, size_t cap, uint16_t type, uint64_t generation, const uint8_t *payload, uint32_t length)
{
    if (!out || length > AMP_MAX_PAYLOAD || (length > 0 && !payload)) return AMP_E_ARG;
    if (cap < (size_t)AMP_HDR_SIZE + length) return AMP_E_SHORT;
    amp_put_header(out, type, length, generation);
    if (length > 0) memcpy(out + AMP_HDR_SIZE, payload, length);
    return (int)(AMP_HDR_SIZE + length);
}

int amp_build_hello(uint8_t *out, size_t cap)
{
    if (cap < 6) return AMP_E_SHORT;
    amp_put_u16(out, AMP_LEVEL); /* the newest level; a host of level 1 reads the number and ignores it */
    amp_put_u32(out + 2, AMP_MAX_PAYLOAD);
    return 6;
}

int amp_build_open(uint8_t *out, size_t cap, uint8_t mode, uint8_t flags, const char *path_utf8)
{
    if (!path_utf8) return AMP_E_ARG;
    size_t n = strlen(path_utf8);
    if (n == 0 || n > AMP_MAX_PATH || n > 65535) return AMP_E_LENGTH;
    if (cap < 4 + n) return AMP_E_SHORT;
    out[0] = mode;
    out[1] = flags;
    amp_put_u16(out + 2, (uint16_t)n);
    memcpy(out + 4, path_utf8, n);
    return (int)(4 + n);
}

int amp_build_seek(uint8_t *out, size_t cap, int64_t frame)
{
    if (cap < 8) return AMP_E_SHORT;
    if (frame < 0) return AMP_E_ARG;
    amp_put_u64(out, (uint64_t)frame);
    return 8;
}

int amp_build_pull(uint8_t *out, size_t cap, uint32_t frames)
{
    if (cap < 4) return AMP_E_SHORT;
    amp_put_u32(out, frames);
    return 4;
}

int amp_parse_hello(const uint8_t *p, uint32_t n, uint16_t *version, uint32_t *max_payload)
{
    if (n < 6) return AMP_E_SHORT;
    *version = amp_get_u16(p);
    *max_payload = amp_get_u32(p + 2);
    return AMP_OK;
}

int amp_parse_hello_ok(const uint8_t *p, uint32_t n, uint16_t *version, uint32_t *max_payload, uint32_t *prebuffer_ms)
{
    int r = amp_parse_hello(p, n, version, max_payload);
    if (r != AMP_OK) return r;
    *prebuffer_ms = *version >= 3 && n >= 10 ? amp_get_u32(p + 6) : AMP_NO_PREBUFFER;
    return AMP_OK;
}

static void copy_text(char *dst, size_t cap, const uint8_t *src, size_t n)
{
    if (cap == 0) return;
    size_t k = n < cap - 1 ? n : cap - 1;
    memcpy(dst, src, k);
    dst[k] = '\0';
}

int amp_parse_info(const uint8_t *p, uint32_t n, amp_info *info)
{
    if (!info) return AMP_E_ARG;
    if (n < 18) return AMP_E_SHORT;
    uint32_t title_len = amp_get_u16(p + 16);
    if ((uint64_t)n < 18u + title_len + 2u) return AMP_E_SHORT;
    uint32_t warn_len = amp_get_u16(p + 18 + title_len);
    if ((uint64_t)n != 18u + title_len + 2u + warn_len) return AMP_E_LENGTH;
    info->rate = amp_get_u32(p);
    info->channels = amp_get_u16(p + 4);
    info->frames = amp_get_u64(p + 6);
    info->mode = p[14];
    info->flags = p[15];
    if (info->rate == 0 || info->rate > AMP_MAX_RATE || info->channels == 0 || info->frames > AMP_MAX_FRAMES) return AMP_E_ARG;
    copy_text(info->title, sizeof info->title, p + 18, title_len);
    copy_text(info->warnings, sizeof info->warnings, p + 18 + title_len + 2, warn_len);
    return AMP_OK;
}

int amp_parse_status(const uint8_t *p, uint32_t n, amp_status *status)
{
    if (n != 17) return AMP_E_LENGTH;
    status->state = p[0];
    status->underruns = amp_get_u64(p + 1);
    status->position = amp_get_u64(p + 9);
    return AMP_OK;
}

int amp_parse_progress(const uint8_t *p, uint32_t n, amp_progress *progress)
{
    if (!progress) return AMP_E_ARG;
    if (n != 25) return AMP_E_LENGTH;
    if (p[0] > AMP_PR_SEEKING) return AMP_E_ARG;
    progress->state = p[0];
    progress->rendered = amp_get_u64(p + 1);
    progress->total = amp_get_u64(p + 9);
    progress->elapsed_ms = amp_get_u64(p + 17);
    return AMP_OK;
}

int amp_parse_pcm(const uint8_t *p, uint32_t n, uint64_t *start_frame, uint32_t *frames, const uint8_t **data)
{
    if (n < 12) return AMP_E_SHORT;
    uint32_t count = amp_get_u32(p + 8);
    if ((uint64_t)n != 12u + 8u * (uint64_t)count) return AMP_E_LENGTH;
    uint64_t start = amp_get_u64(p);
    if (start > AMP_MAX_FRAMES) return AMP_E_ARG;
    *start_frame = start;
    *frames = count;
    *data = p + 12;
    return AMP_OK;
}

int amp_parse_meta(const uint8_t *p, uint32_t n, amp_meta *meta)
{
    if (!meta) return AMP_E_ARG;
    memset(meta, 0, sizeof *meta);
    uint32_t at = 0;
    while (at < n)
    {
        uint32_t end = at;
        while (end < n && p[end] != '\n') end++;
        uint32_t tab = at;
        while (tab < end && p[tab] != '\t') tab++;
        if (tab < end)
        {
            const uint8_t *key = p + at, *value = p + tab + 1;
            size_t klen = tab - at, vlen = end - tab - 1;
            if (klen == 5 && memcmp(key, "title", 5) == 0) copy_text(meta->title, sizeof meta->title, value, vlen);
            else if (klen == 6 && memcmp(key, "artist", 6) == 0) copy_text(meta->artist, sizeof meta->artist, value, vlen);
            else if (klen == 11 && memcmp(key, "description", 11) == 0) copy_text(meta->description, sizeof meta->description, value, vlen);
            else if (klen == 10 && memcmp(key, "encoded-by", 10) == 0) copy_text(meta->encoded_by, sizeof meta->encoded_by, value, vlen);
            else if (klen == 4 && memcmp(key, "date", 4) == 0) copy_text(meta->date, sizeof meta->date, value, vlen);
        }

        at = end + 1;
    }

    return AMP_OK;
}

int amp_parse_error(const uint8_t *p, uint32_t n, uint32_t *code, char *text, size_t text_cap)
{
    if (n < 6) return AMP_E_SHORT;
    uint32_t len = amp_get_u16(p + 4);
    if ((uint64_t)n != 6u + len) return AMP_E_LENGTH;
    *code = amp_get_u32(p);
    copy_text(text, text_cap, p + 6, len);
    return AMP_OK;
}
