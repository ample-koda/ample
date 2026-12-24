/* Native tests that need no VLC: codec, time arithmetic and the client over an in-memory transport.
   The hex strings are the fixtures of plan/vlc/PROTOCOL.md; tests/Ample.Playback.Host.Tests/WireFormatTests.cs holds the same ones. */
#include "amplet_client.h"
#include "amplet_protocol.h"
#include "amplet_time.h"

#include <stdio.h>
#include <string.h>
#ifdef AMP_TEST_HOST_LINK
# include "host_link.h"
#endif

static int failures;
static int checks;

#define CHECK(cond) \
    do \
    { \
        checks++; \
        if (!(cond)) \
        { \
            failures++; \
            printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); \
        } \
    } while (0)

static const char *PLAY = "414D505601000500" "00000000" "0100000000000000";
static const char *HELLO = "414D505601000100" "06000000" "0000000000000000" "030000001000"; /* announces level 3 */
static const char *HELLO_OK3 = "414D505601000200" "0A000000" "0000000000000000" "030000001000" "E8030000"; /* level 3, prebuffer 1000 ms */
static const char *META = "414D505601001000" "0C000000" "0000000000000000" "7469746C6509410A" "78097A0A"; /* title<TAB>A, an unknown key */
static const char *PROGRESS = "414D505601000F00" "19000000" "0300000000000000" "01" "0010000000000000" "0020000000000000" "B80B000000000000";
static const char *OPEN = "414D505601000300" "0C000000" "0100000000000000" "02000800" "612E616D706C6574";
static const char *SEEK = "414D505601000700" "08000000" "0300000000000000" "44AC000000000000";
static const char *PULL = "414D505601000800" "04000000" "0300000000000000" "00100000";
static const char *PCM = "414D505601000900" "14000000" "0300000000000000" "0400000000000000" "01000000" "0000803F000080BF";
static const char *ERR = "414D505601000C00" "08000000" "0000000000000000" "030000000200" "6E6F";
static const char *STATUS = "414D505601000A00" "11000000" "0000000000000000" "01" "0200000000000000" "0300000000000000";
static const char *INFO = "414D505601000400" "15000000" "0000000000000000" "44AC0000" "0200" "8858010000000000" "02" "01" "0100" "74" "0000";

static size_t hex2bin(const char *hex, uint8_t *out)
{
    size_t n = strlen(hex) / 2;
    for (size_t i = 0; i < n; i++)
    {
        unsigned v;
        sscanf(hex + 2 * i, "%2x", &v);
        out[i] = (uint8_t)v;
    }

    return n;
}

static int same_as_hex(const uint8_t *bytes, size_t n, const char *hex)
{
    uint8_t want[512];
    size_t m = hex2bin(hex, want);
    return m == n && memcmp(bytes, want, n) == 0;
}

/* a transport that reads from a script and keeps what is written */
typedef struct
{
    uint8_t in[8192];
    size_t in_len, in_pos;
    int end_is_timeout; /* at the end of the script: a timeout instead of a closed pipe */
    uint8_t out[8192];
    size_t out_len;
} memio;

static int mem_read(void *ctx, void *buf, size_t n, int timeout_ms)
{
    (void)timeout_ms;
    memio *m = (memio *)ctx;
    if (m->in_pos + n > m->in_len) return m->in_pos == m->in_len && m->end_is_timeout ? AMP_IO_TIMEOUT : (m->in_pos == m->in_len ? AMP_IO_CLOSED : AMP_IO_TIMEOUT);
    memcpy(buf, m->in + m->in_pos, n);
    m->in_pos += n;
    return AMP_IO_OK;
}

static int mem_write(void *ctx, const void *buf, size_t n, int timeout_ms)
{
    (void)timeout_ms;
    memio *m = (memio *)ctx;
    memcpy(m->out + m->out_len, buf, n);
    m->out_len += n;
    return AMP_IO_OK;
}

static void script(memio *m, const char *hex)
{
    m->in_len += hex2bin(hex, m->in + m->in_len);
}

static void setup(memio *m, amp_client *c)
{
    memset(m, 0, sizeof *m);
    amp_transport t = { m, mem_read, mem_write };
    amp_client_init(c, t);
}

static void test_codec(void)
{
    uint8_t buf[64];
    CHECK(amp_encode_frame(buf, sizeof buf, AMP_PLAY, 1, NULL, 0) == 20 && same_as_hex(buf, 20, PLAY));

    uint8_t payload[64];
    int n = amp_build_hello(payload, sizeof payload);
    int total = amp_encode_frame(buf, sizeof buf, AMP_HELLO, 0, payload, (uint32_t)n);
    CHECK(total == 26 && same_as_hex(buf, 26, HELLO));

    n = amp_build_open(payload, sizeof payload, AMP_MODE_DYNAMIC, 0, "a.amplet");
    total = amp_encode_frame(buf, sizeof buf, AMP_OPEN, 1, payload, (uint32_t)n);
    CHECK(total == 32 && same_as_hex(buf, 32, OPEN));

    n = amp_build_seek(payload, sizeof payload, 44100);
    total = amp_encode_frame(buf, sizeof buf, AMP_SEEK, 3, payload, (uint32_t)n);
    CHECK(total == 28 && same_as_hex(buf, 28, SEEK));

    n = amp_build_pull(payload, sizeof payload, 4096);
    total = amp_encode_frame(buf, sizeof buf, AMP_PULL, 3, payload, (uint32_t)n);
    CHECK(total == 24 && same_as_hex(buf, 24, PULL));

    CHECK(amp_build_open(payload, sizeof payload, 0, 0, "") == AMP_E_LENGTH);
    CHECK(amp_build_open(payload, 3, 0, 0, "abc") == AMP_E_SHORT);
    CHECK(amp_build_seek(payload, sizeof payload, -1) == AMP_E_ARG);
    CHECK(amp_encode_frame(buf, 10, AMP_PLAY, 1, NULL, 0) == AMP_E_SHORT);
}

static void test_header_refusals(void)
{
    uint8_t h[AMP_HDR_SIZE];
    amp_header out;
    hex2bin(PLAY, h);
    CHECK(amp_get_header(h, &out) == AMP_OK && out.type == AMP_PLAY && out.generation == 1 && out.length == 0);
    h[0] = 'X';
    CHECK(amp_get_header(h, &out) == AMP_E_MAGIC);
    hex2bin(PLAY, h);
    h[4] = 2;
    CHECK(amp_get_header(h, &out) == AMP_E_VERSION);
    hex2bin(PLAY, h);
    h[6] = 0;
    CHECK(amp_get_header(h, &out) == AMP_E_TYPE);
    h[6] = 15;
    CHECK(amp_get_header(h, &out) == AMP_OK && out.type == AMP_PROGRESS);
    h[6] = 16;
    CHECK(amp_get_header(h, &out) == AMP_OK && out.type == AMP_META);
    h[6] = 17;
    CHECK(amp_get_header(h, &out) == AMP_E_TYPE);
    hex2bin(PLAY, h);
    amp_put_u32(h + 8, AMP_MAX_PAYLOAD + 1);
    CHECK(amp_get_header(h, &out) == AMP_E_LENGTH);
}

static void test_parsers(void)
{
    uint8_t f[256];
    amp_info info;
    hex2bin(INFO, f);
    CHECK(amp_parse_info(f + 20, 21, &info) == AMP_OK);
    CHECK(info.rate == 44100 && info.channels == 2 && info.frames == 88200 && info.mode == 2 && info.flags == 1);
    CHECK(strcmp(info.title, "t") == 0 && info.warnings[0] == '\0');
    CHECK(amp_parse_info(f + 20, 20, &info) != AMP_OK);

    amp_status st;
    hex2bin(STATUS, f);
    CHECK(amp_parse_status(f + 20, 17, &st) == AMP_OK && st.state == 1 && st.underruns == 2 && st.position == 3);
    CHECK(amp_parse_status(f + 20, 16, &st) == AMP_E_LENGTH);

    uint64_t start;
    uint32_t frames;
    const uint8_t *data;
    hex2bin(PCM, f);
    CHECK(amp_parse_pcm(f + 20, 20, &start, &frames, &data) == AMP_OK && start == 4 && frames == 1 && data == f + 32);
    CHECK(amp_parse_pcm(f + 20, 19, &start, &frames, &data) == AMP_E_LENGTH);
    amp_put_u32(f + 28, 0xFFFFFFFFu); /* a count that does not match the bytes */
    CHECK(amp_parse_pcm(f + 20, 20, &start, &frames, &data) == AMP_E_LENGTH);

    uint32_t code;
    char text[16];
    hex2bin(ERR, f);
    CHECK(amp_parse_error(f + 20, 8, &code, text, sizeof text) == AMP_OK && code == 3 && strcmp(text, "no") == 0);
    CHECK(amp_parse_error(f + 20, 7, &code, text, sizeof text) == AMP_E_LENGTH);
    char tiny[2];
    CHECK(amp_parse_error(f + 20, 8, &code, tiny, sizeof tiny) == AMP_OK && strcmp(tiny, "n") == 0); /* cut, never overrun */
}

static void test_time(void)
{
    CHECK(amp_frames_to_us(44100, 44100) == 1000000);
    CHECK(amp_frames_to_us(1, 48000) == 20);
    CHECK(amp_frames_to_us(0, 44100) == 0);
    CHECK(amp_frames_to_us(44100LL * 3600 * 24 * 365, 44100) == 31536000000000LL);
    CHECK(amp_frames_to_us(-1, 44100) == -1);
    CHECK(amp_frames_to_us(1, 0) == -1);
    CHECK(amp_us_to_frames(1000000, 44100) == 44100);
    CHECK(amp_us_to_frames(-5, 44100) == -1);
    for (int64_t f = 0; f < 300000; f += 7919)
    {
        int64_t back = amp_us_to_frames(amp_frames_to_us(f, 44100), 44100);
        CHECK(f - back >= 0 && f - back <= 1);
    }

    CHECK(amp_position_fraction(50, 100) == 0.5);
    CHECK(amp_position_fraction(200, 100) == 1.0);
    CHECK(amp_position_fraction(-1, 100) == 0.0);
    CHECK(amp_position_fraction(5, 0) == 0.0);
    CHECK(amp_fraction_to_frame(0.5, 1000) == 500);
    CHECK(amp_fraction_to_frame(2.0, 1000) == 1000);
    CHECK(amp_fraction_to_frame(-1.0, 1000) == 0);
}

static void test_client_handshake_and_open(void)
{
    memio m;
    amp_client c;
    setup(&m, &c);
    script(&m, "414D505601000200" "06000000" "0000000000000000" "010000001000");
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_OK);
    CHECK(same_as_hex(m.out, m.out_len, HELLO));
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, "414D505602000200" "06000000" "0000000000000000" "010000001000"); /* the host answers with another version */
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_BAD);
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, STATUS);
    script(&m, INFO);
    amp_info info;
    uint32_t code;
    char text[64];
    CHECK(amp_client_open(&c, "a.amplet", AMP_MODE_DYNAMIC, 0, &info, &code, text, sizeof text, 100, 100) == 0);
    CHECK(info.rate == 44100 && info.frames == 88200);
    CHECK(same_as_hex(m.out, m.out_len, OPEN));
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, ERR);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 100, 100) == 1 && code == 3 && strcmp(text, "no") == 0);
    amp_client_free(&c);
}

static void test_level3(void)
{
    memio m;
    amp_client c;
    amp_info info;
    uint32_t code;
    char text[64];

    /* HELLO_OK of level 3 carries the host's prebuffer; a level 2 answer has none */
    setup(&m, &c);
    script(&m, HELLO_OK3);
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_OK && c.level == 3 && c.host_prebuffer_ms == 1000);
    amp_client_free(&c);
    setup(&m, &c);
    script(&m, "414D505601000200" "06000000" "0000000000000000" "020000001000");
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_OK && c.level == 2 && c.host_prebuffer_ms == AMP_NO_PREBUFFER);
    amp_client_free(&c);

    /* META comes before INFO and is kept; a key the plugin does not know is skipped */
    amp_meta meta;
    uint8_t f[64];
    hex2bin(META, f);
    CHECK(amp_parse_meta(f + 20, 12, &meta) == AMP_OK && strcmp(meta.title, "A") == 0 && meta.artist[0] == 0);
    setup(&m, &c);
    c.level = 3;
    script(&m, META);
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", AMP_MODE_DYNAMIC, 0, &info, &code, text, sizeof text, 100, 100) == 0 && c.has_meta && strcmp(c.meta.title, "A") == 0);
    amp_client_free(&c);

    /* from a host of level 2 a META breaks the protocol */
    setup(&m, &c);
    c.level = 2;
    script(&m, META);
    CHECK(amp_client_open(&c, "a.amplet", AMP_MODE_DYNAMIC, 0, &info, &code, text, sizeof text, 100, 100) == AMP_IO_BAD);
    amp_client_free(&c);

    /* a describe-only open is never sent to an older host: it would open the song to play it */
    setup(&m, &c);
    c.level = 2;
    CHECK(amp_client_open(&c, "a.amplet", 0, AMP_OPEN_DESCRIBE, &info, &code, text, sizeof text, 100, 100) == AMP_IO_BAD && m.out_len == 0);
    amp_client_free(&c);
    setup(&m, &c);
    c.level = 3;
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", 0, AMP_OPEN_DESCRIBE | AMP_OPEN_HOST_MODE, &info, &code, text, sizeof text, 100, 100) == 0 && m.out[21] == 0x06);
    amp_client_free(&c);

    /* bounds: a rate past AMP_MAX_RATE or a length past AMP_MAX_FRAMES is a broken stream */
    uint8_t i[64];
    hex2bin(INFO, i);
    CHECK(amp_parse_info(i + 20, 21, &info) == AMP_OK);
    amp_put_u32(i + 20, 400000);
    CHECK(amp_parse_info(i + 20, 21, &info) == AMP_E_ARG);
    hex2bin(INFO, i);
    amp_put_u64(i + 26, AMP_MAX_FRAMES + 1);
    CHECK(amp_parse_info(i + 20, 21, &info) == AMP_E_ARG);
}

static int always(void *user)
{
    (void)user;
    return 1;
}

/* a host that never answers, on a clock that moves only while the client waits; `stop_at` is when the person stops the player, `noisy` a host that
   sends PROGRESS with a clock that stands still, four times a second */
typedef struct
{
    int64_t now;
    int64_t stop_at;
    int noisy;
    uint8_t frame[64];
    size_t frame_len, frame_pos;
} slowhost;

static int slow_read(void *ctx, void *buf, size_t n, int timeout_ms)
{
    slowhost *s = (slowhost *)ctx;
    if (!s->noisy)
    {
        s->now += timeout_ms;
        return AMP_IO_TIMEOUT;
    }

    if (s->frame_pos == 0) s->now += 200;
    memcpy(buf, s->frame + s->frame_pos, n);
    s->frame_pos = (s->frame_pos + n) % s->frame_len;
    return AMP_IO_OK;
}

static int slow_write(void *ctx, const void *buf, size_t n, int timeout_ms)
{
    (void)ctx;
    (void)buf;
    (void)n;
    (void)timeout_ms;
    return AMP_IO_OK;
}

static int slow_stopped(void *user) { return ((slowhost *)user)->now >= ((slowhost *)user)->stop_at; }

static int64_t slow_now(void *user) { return ((slowhost *)user)->now; }

static int slow_open(slowhost *s, uint16_t level, int with_clock, int timeout_ms, int limit_ms)
{
    amp_client c;
    amp_info info;
    uint32_t code;
    char text[64];
    amp_transport t = { s, slow_read, slow_write };
    amp_client_init(&c, t);
    c.level = level;
    c.cancelled = slow_stopped;
    c.now_ms = with_clock ? slow_now : NULL;
    c.progress_user = s;
    s->frame_len = hex2bin(PROGRESS, s->frame);
    int r = amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, timeout_ms, limit_ms);
    amp_client_free(&c);
    return r;
}

static void test_open_of_a_host_that_does_not_answer(void)
{
    /* Stop while the host says nothing: noticed within one piece of the wait, also with a host of level 1 that never sends PROGRESS */
    for (uint16_t level = 1; level <= 3; level++)
    {
        slowhost quiet = { 0, 1000, 0, { 0 }, 0, 0 };
        CHECK(slow_open(&quiet, level, 1, 15000, 180000) == AMP_IO_CANCELLED && quiet.now >= 1000 && quiet.now <= 1250);
    }

    /* nobody stops it: the silence has its own bound, far under the limit of the whole open, and it is not cut short by the pieces */
    slowhost lost = { 0, INT64_MAX, 0, { 0 }, 0, 0 };
    CHECK(slow_open(&lost, 3, 1, 15000, 180000) == AMP_IO_TIMEOUT && lost.now == 15000);
    slowhost odd = { 0, INT64_MAX, 0, { 0 }, 0, 0 };
    CHECK(slow_open(&odd, 3, 1, 600, 180000) == AMP_IO_TIMEOUT && odd.now == 600);

    /* a host that says it works for ever while its clock stands still at 3000 ms: the player's clock ends the open */
    slowhost stuck = { 0, INT64_MAX, 1, { 0 }, 0, 0 };
    CHECK(slow_open(&stuck, 3, 1, 15000, 180000) == AMP_IO_TIMEOUT && stuck.now > 180000 && stuck.now <= 180500);

    /* Stop during such an open */
    slowhost busy = { 0, 5000, 1, { 0 }, 0, 0 };
    CHECK(slow_open(&busy, 3, 1, 15000, 180000) == AMP_IO_CANCELLED && busy.now <= 5250);

    /* a host clock far ahead does not end an open that has only begun */
    slowhost ahead = { 0, 1000, 1, { 0 }, 0, 0 };
    CHECK(slow_open(&ahead, 3, 1, 15000, 2000) == AMP_IO_CANCELLED);
}

/* an open that takes long sends PROGRESS about four times a second; more than 64 of them made the open fail (about 16 s) */
static void test_long_open(void)
{
    memio m;
    amp_client c;
    amp_info info;
    uint32_t code;
    char text[64];
    setup(&m, &c);
    c.level = 3;
    for (int k = 0; k < 100; k++) script(&m, PROGRESS); /* each says 3000 ms since HELLO */
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 10000, 10000) == 0 && c.progress_count == 100);
    amp_client_free(&c);

    /* the host's clock past the open's time ends it */
    setup(&m, &c);
    c.level = 3;
    script(&m, PROGRESS);
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 1000, 1000) == AMP_IO_TIMEOUT);
    amp_client_free(&c);

    /* past the time of one wait it goes on, as long as the host tells that it works and the limit of the whole open is not reached */
    setup(&m, &c);
    c.level = 3;
    script(&m, PROGRESS);
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 1000, 10000) == 0);
    amp_client_free(&c);

    /* a host that falls silent is lost, whatever is left of the limit */
    setup(&m, &c);
    c.level = 3;
    script(&m, PROGRESS);
    m.end_is_timeout = 1;
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 1000, 10000) == AMP_IO_TIMEOUT);
    amp_client_free(&c);

    /* the person stopped the player */
    setup(&m, &c);
    c.level = 3;
    c.cancelled = always;
    script(&m, PROGRESS);
    script(&m, INFO);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 1000, 10000) == AMP_IO_CANCELLED);
    amp_client_free(&c);

    /* STATUS still counts: 64 of them and the caller gets its turn */
    setup(&m, &c);
    for (int k = 0; k < 70; k++) script(&m, STATUS);
    CHECK(amp_client_open(&c, "a.amplet", 0, 0, &info, &code, text, sizeof text, 100, 100) == AMP_IO_BAD);
    amp_client_free(&c);
}

#ifdef AMP_TEST_HOST_LINK
static void test_host_environment(void)
{
    CHECK(amp_link_keeps_variable(L"PATH=C:\\x"));
    CHECK(amp_link_keeps_variable(L"Path=C:\\x"));
    CHECK(amp_link_keeps_variable(L"AMPLE_HOME=D:\\a"));
    CHECK(!amp_link_keeps_variable(L"DOTNET_STARTUP_HOOKS=C:\\evil.dll"));
    CHECK(!amp_link_keeps_variable(L"COR_ENABLE_PROFILING=1"));
    CHECK(!amp_link_keeps_variable(L"PATHX=1"));
    CHECK(!amp_link_keeps_variable(L"=C:=C:\\"));
    CHECK(!amp_link_keeps_variable(L"PATH"));
}
#endif

static void test_client_next(void)
{
    memio m;
    amp_client c;
    uint64_t start;
    uint32_t frames, code;
    const uint8_t *data;
    char text[32];

    setup(&m, &c);
    c.generation = 3;
    script(&m, STATUS);
    script(&m, PCM);
    c.outstanding = 10;
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_PCM);
    CHECK(start == 4 && frames == 1 && c.outstanding == 9 && c.last_state == AMP_ST_PLAYING);
    amp_client_free(&c);

    /* frames of the place before a seek are dropped and counted, never returned */
    setup(&m, &c);
    c.generation = 4;
    script(&m, PCM);
    m.end_is_timeout = 1;
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_WAIT);
    CHECK(c.dropped == 1);
    amp_client_free(&c);

    setup(&m, &c);
    c.generation = 1;
    script(&m, "414D505601000B00" "00000000" "0100000000000000"); /* END of generation 1 */
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_END);
    amp_client_free(&c);

    setup(&m, &c);
    c.generation = 2;
    script(&m, "414D505601000B00" "00000000" "0100000000000000"); /* END of an older place */
    m.end_is_timeout = 1;
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_WAIT && c.dropped == 1);
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, ERR);
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_ERROR && code == 3);
    amp_client_free(&c);

    setup(&m, &c);
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_CLOSED);
    amp_client_free(&c);

    setup(&m, &c);
    m.end_is_timeout = 1;
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_WAIT);
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, "414D505601000500" "00000000" "0100000000000000" "414D505601000500"); /* a host must not send PLAY */
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_BAD);
    amp_client_free(&c);

    setup(&m, &c);
    script(&m, "5858585801000900" "00000000" "0000000000000000"); /* bad magic */
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_BAD);
    amp_client_free(&c);

    setup(&m, &c);
    m.in_len = 5; /* a header cut after 5 bytes: the rest never comes, which cannot be recovered */
    memcpy(m.in, "AMPV\x01", 5);
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_BAD);
    amp_client_free(&c);
}

static int progress_seen;
static uint8_t progress_state;

static void on_progress(void *user, const amp_progress *p)
{
    (void)user;
    progress_seen++;
    progress_state = p->state;
}

static void test_progress(void)
{
    uint8_t f[64];
    amp_progress p;
    hex2bin(PROGRESS, f);
    CHECK(amp_parse_progress(f + 20, 25, &p) == AMP_OK && p.state == 1 && p.rendered == 4096 && p.total == 8192 && p.elapsed_ms == 3000);
    CHECK(amp_parse_progress(f + 20, 24, &p) == AMP_E_LENGTH);
    f[20] = 4;
    CHECK(amp_parse_progress(f + 20, 25, &p) == AMP_E_ARG);

    memio m;
    amp_client c;
    uint64_t start;
    uint32_t frames, code;
    const uint8_t *data;
    char text[32];

    /* a host that answered level 2: PROGRESS is noted and the call goes on to what matters */
    setup(&m, &c);
    c.level = 2;
    c.generation = 3;
    c.on_progress = on_progress;
    progress_seen = 0;
    script(&m, PROGRESS);
    script(&m, PCM);
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_PCM);
    CHECK(c.progress_count == 1 && c.progress.rendered == 4096 && progress_seen == 1 && progress_state == AMP_PR_RENDERING);
    amp_client_free(&c);

    /* a host that answered level 1 never sends PROGRESS: from one that was not asked it breaks the protocol */
    setup(&m, &c);
    c.level = 1;
    script(&m, PROGRESS);
    CHECK(amp_client_next(&c, 100, &start, &frames, &data, &code, text, sizeof text) == AMP_NEXT_BAD);
    amp_client_free(&c);

    /* while the song opens PROGRESS comes before INFO */
    setup(&m, &c);
    c.level = 2;
    script(&m, PROGRESS);
    script(&m, INFO);
    amp_info info;
    CHECK(amp_client_open(&c, "a.amplet", AMP_MODE_DYNAMIC, 0, &info, &code, text, sizeof text, 10000, 10000) == 0 && c.progress_count == 1);
    amp_client_free(&c);

    /* the handshake takes levels 1 to 3 and nothing above */
    setup(&m, &c);
    script(&m, "414D505601000200" "06000000" "0000000000000000" "020000001000");
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_OK && c.level == 2);
    amp_client_free(&c);
    setup(&m, &c);
    script(&m, "414D505601000200" "06000000" "0000000000000000" "040000001000");
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_BAD);
    amp_client_free(&c);
    setup(&m, &c);
    script(&m, "414D505601000200" "06000000" "0000000000000000" "010000001000");
    CHECK(amp_client_handshake(&c, 100) == AMP_IO_OK && c.level == 1);
    amp_client_free(&c);
}

static void test_client_seek_and_grant(void)
{
    memio m;
    amp_client c;
    setup(&m, &c);
    CHECK(c.generation == 1);
    CHECK(amp_client_grant(&c, 4096, 100) == AMP_IO_OK && c.outstanding == 4096);
    m.out_len = 0;
    c.generation = 2;
    CHECK(amp_client_seek(&c, 44100, 100) == AMP_IO_OK);
    CHECK(c.generation == 3 && c.outstanding == 0);
    CHECK(same_as_hex(m.out, m.out_len, SEEK));
    m.out_len = 0;
    CHECK(amp_client_simple(&c, AMP_PLAY, 100) == AMP_IO_OK && m.out_len == 20 && m.out[12] == 3);
    amp_client_free(&c);
}

int main(void)
{
    test_codec();
    test_header_refusals();
    test_parsers();
    test_time();
    test_client_handshake_and_open();
    test_client_next();
    test_progress();
    test_client_seek_and_grant();
    test_level3();
    test_long_open();
    test_open_of_a_host_that_does_not_answer();
#ifdef AMP_TEST_HOST_LINK
    test_host_environment();
#endif
    printf("%d checks, %d failed\n", checks, failures);
    return failures == 0 ? 0 : 1;
}
