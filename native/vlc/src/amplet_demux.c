/* VLC 3.x and 4.x demux module for .amplet and .ampletx (alpha, plan/vlc/PLAN.md).
   The module only moves messages: the song is played by ample-vlc-host (the AMPLE Pulse engine). VLC owns the audio output.
   One source for both: the few names that differ are below (AMP_VLC4). */
#ifdef HAVE_CONFIG_H
# include "config.h"
#endif

#ifndef __PLUGIN__
# define __PLUGIN__
#endif
#ifndef MODULE_STRING
# define MODULE_STRING "amplet"
#endif

#include <vlc_common.h>
#include <vlc_plugin.h>
#include <vlc_demux.h>
#include <vlc_aout.h>
#include <vlc_block.h>
#include <vlc_es.h>
#include <vlc_meta.h>
#include <vlc_dialog.h>
#include <vlc_interrupt.h>
#include <libvlc_version.h>

#include <stdio.h>
#include <string.h>
#include <wchar.h>
#include <windows.h>

#include "amplet_client.h"
#include "amplet_protocol.h"
#include "amplet_time.h"
#include "host_link.h"

#define GRANT_FRAMES 4096
#define OPEN_TIMEOUT_MS 15000  /* a host that says nothing for this long while it opens a song */
#define OPEN_LIMIT_MS 180000   /* the whole open of a host that tells its progress: a large ample 3 song renders its takes first (18 to 80 s on 4 cores) */
#define CONNECT_TIMEOUT_MS 10000
#define POLL_MS 200
#define WAIT_LIMIT_MS 180000 /* a seek far into a song makes the host render up to there */
#define DESCRIBE_TIMEOUT_MS 5000

/* the AMPLE version this module was built with (CMake passes it), and its priority: the newest of two installed copies (a system-wide one and the user's
   own) is tried first, so VLC takes the newest by itself */
#ifndef AMP_PLUGIN_VERSION
# define AMP_PLUGIN_VERSION "0.0.0"
#endif
#ifndef AMP_PLUGIN_SCORE
# define AMP_PLUGIN_SCORE 10
#endif

#if !defined(_WIN32)
# error "amplet_demux.c: only the Windows host link exists in this phase"
#endif

/* the VLC 3 headers take N_ from config.h, which a build outside the VLC tree does not have */
#ifndef N_
# define N_(str) (str)
#endif

/* VLC 4 renamed the time type and the clock, moved the file path, dropped the category and the "advanced" flag of an option */
#if LIBVLC_VERSION_MAJOR >= 4
# define AMP_VLC4 1
typedef vlc_tick_t amp_tick;
# define AMP_NOW() vlc_tick_now()
# define AMP_FILE(d) ((d)->psz_filepath)
# define AMP_CATEGORY
# define AMP_ADD_INTEGER(name, value, text, longtext) add_integer(name, value, text, longtext)
#else
typedef mtime_t amp_tick;
# define AMP_NOW() mdate()
# define AMP_FILE(d) ((d)->psz_file)
# define AMP_CATEGORY set_category(CAT_INPUT)
# define AMP_ADD_INTEGER(name, value, text, longtext) add_integer(name, value, text, longtext, true)
#endif

static int Open(vlc_object_t *);
static void Close(vlc_object_t *);

/* the choices of amplet-mode, shown as a list in VLC's preferences */
static const int amp_mode_values[] = { -1, 0, 1, 2, 3 };
static const char *const amp_mode_texts[] = { N_("AMPLE setting (Tune-up)"), N_("The song's own setting"), N_("Exact"), N_("Dynamic"), N_("Quick") };

vlc_module_begin()
    set_shortname("AMPLE")
    set_description(N_("AMPLE composition demuxer " AMP_PLUGIN_VERSION " (alpha)"))
    AMP_CATEGORY
    set_subcategory(SUBCAT_INPUT_DEMUX)
    set_capability("demux", AMP_PLUGIN_SCORE)
    set_callbacks(Open, Close)
    add_shortcut("amplet")
    AMP_ADD_INTEGER("amplet-mode", -1, N_("Pulse mode"),
                    N_("Which Pulse mode plays the song. The song's own setting is exact when the song names none."))
        change_integer_list(amp_mode_values, amp_mode_texts)
    AMP_ADD_INTEGER("amplet-prebuffer", -1, N_("Prebuffer (seconds)"),
                    N_("-1 the AMPLE setting (Tune-up); 0 plays at once; N holds the sound until N seconds of audio have arrived (at the start and after a seek)"))
vlc_module_end()

typedef struct amp_sys
{
    amp_link *link;
    amp_client client;
    es_out_id_t *es;
    int rate;
    int64_t frames;
    int64_t position;  /* the next frame to be delivered */
    int waited_ms;
    bool reset_pcr;
    bool ended;
    bool paused;
    block_t *held;      /* audio kept back until the prebuffer is full */
    block_t **held_end;
    int64_t held_us;
    int64_t target_us;  /* the prebuffer; 0 plays at once */
    bool released;      /* false while the sound is held */
    amp_tick asked_at;   /* when the play or seek was asked, for the log */
    int progress_key;   /* what the title says now, so it is set only when it changes; -1 none */
    bool progress_shown; /* the title holds a progress text that must be put back */
    bool describing;    /* a playlist scan: title and length only, nothing plays */
    char title[256];    /* the title the host gave */
} amp_sys;

static int Demux(demux_t *);
static int Control(demux_t *, int, va_list);

static bool HasExtension(const char *path, const char *ext)
{
    size_t n = strlen(path), m = strlen(ext);
    return n >= m && strcasecmp(path + n - m, ext) == 0;
}

static int LinkRead(void *ctx, void *buf, size_t n, int ms) { return amp_link_read(ctx, buf, n, ms); }
static int LinkWrite(void *ctx, const void *buf, size_t n, int ms) { return amp_link_write(ctx, buf, n, ms); }

/* VLC 3 for Windows runs on msvcrt.dll and this module has its own C runtime: memory that crosses the border must be made and freed on VLC's side.
   The options are integers for that reason, and the description of the stream goes through VlcStrdup. */
static void *VlcCrt(const char *name)
{
    HMODULE crt = GetModuleHandleW(L"msvcrt.dll");
    return crt ? (void *)GetProcAddress(crt, name) : NULL;
}

static char *VlcStrdup(const char *s)
{
    char *(__cdecl *fn)(const char *) = (char *(__cdecl *)(const char *))VlcCrt("_strdup");
    return fn ? fn(s) : NULL;
}

/* the mode of VLC's own preference; -1 (the default) leaves it to the host's setting (the Tune-up page, quick unless the person changed it) */
static uint8_t ModeFromOption(demux_t *demux, uint8_t *flags)
{
    switch (var_InheritInteger(demux, "amplet-mode"))
    {
    case 0: return AMP_MODE_FROM_SONG;
    case 1: return AMP_MODE_EXACT;
    case 2: return AMP_MODE_DYNAMIC;
    case 3: return AMP_MODE_QUICK;
    default:
        *flags |= AMP_OPEN_HOST_MODE;
        return AMP_MODE_FROM_SONG;
    }
}

static const char *FileName(const char *path)
{
    const char *a = strrchr(path, '\\'), *b = strrchr(path, '/');
    const char *last = a > b ? a : b;
    return last ? last + 1 : path;
}

/* a failure the person must see: VLC shows it as a dialog (also when the log is closed); never for a playlist scan */
static void Tell(demux_t *demux, const char *path, const char *why)
{
    msg_Err(demux, "AMPLE: %s", why);
    if (demux->b_preparsing) return;
    vlc_dialog_display_error(demux, "AMPLE", "Cannot play %s: %s", FileName(path), why);
}

static void ApplyMeta(const amp_client *c, vlc_meta_t *meta)
{
    if (!c->has_meta) return;
    if (c->meta.title[0]) vlc_meta_SetTitle(meta, c->meta.title);
    if (c->meta.artist[0]) vlc_meta_SetArtist(meta, c->meta.artist);
    if (c->meta.description[0]) vlc_meta_SetDescription(meta, c->meta.description);
    if (c->meta.encoded_by[0]) vlc_meta_SetEncodedBy(meta, c->meta.encoded_by);
    if (c->meta.date[0]) vlc_meta_SetDate(meta, c->meta.date);
}

/* Level 2 of the protocol: the host says how far the start of the song is. VLC 3.0 gives a demuxer no public call for a buffering percentage
   (input_SendEventCache is internal to the input), so the progress goes to the title of the item with ES_OUT_SET_META: "AMPLE: rendering 42 %",
   put back to the host's title when the song plays from memory. Without any PROGRESS message nothing here runs and the version 1 behaviour stays. */
static void SetTitle(demux_t *demux, const char *text)
{
    vlc_meta_t *meta = vlc_meta_New();
    if (!meta) return;
    vlc_meta_SetTitle(meta, text);
    es_out_Control(demux->out, ES_OUT_SET_META, meta);
    vlc_meta_Delete(meta);
}

static void ShowProgress(void *user, const amp_progress *p)
{
    demux_t *demux = (demux_t *)user;
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    if (!sys) return;
    /* the real length: the host knows where the song ends once the tail of the master has been rendered, which is often shorter than its first estimate */
    if (p->total > 0 && p->total <= AMP_MAX_FRAMES && (int64_t)p->total != sys->frames) sys->frames = (int64_t)p->total;
    if (p->state == AMP_PR_PLAYING)
    {
        if (sys->progress_shown && sys->es)
        {
            SetTitle(demux, sys->title[0] ? sys->title : "AMPLE");
            sys->progress_shown = false;
        }

        sys->progress_key = -1;
        return;
    }

    int percent = p->total > 0 ? (int)(p->rendered >= p->total ? 100 : (p->rendered * 100) / p->total) : 0;
    int key = (int)p->state * 1000 + percent;
    if (key == sys->progress_key) return;
    sys->progress_key = key;
    char text[64];
    if (p->state == AMP_PR_LOADING) snprintf(text, sizeof text, "AMPLE: loading");
    else snprintf(text, sizeof text, "AMPLE: rendering %d %%", percent);
    msg_Dbg(demux, "%s (%llu ms)", text, (unsigned long long)p->elapsed_ms);
    if (!sys->es) return; /* still inside Open: there is no stream to describe yet */
    SetTitle(demux, text);
    sys->progress_shown = true;
}

/* VLC opens a song on its input thread and waits for that thread at Stop: a long open looks whether it is still wanted */
static int NotWanted(void *user)
{
    (void)user;
    return vlc_killed();
}

/* the limit of an open is counted here, not by the clock the host sends */
static int64_t NowMs(void *user)
{
    (void)user;
    return AMP_NOW() / 1000;
}

static int Open(vlc_object_t *obj)
{
    demux_t *demux = (demux_t *)obj;
    const char *path = AMP_FILE(demux); /* a local file; the host reads it itself */
    if (!path) return VLC_EGENERIC;
    if (!HasExtension(path, ".amplet") && !HasExtension(path, ".ampletx") && !HasExtension(path, ".ampletx.zip")) return VLC_EGENERIC;

    amp_sys *sys = calloc(1, sizeof *sys);
    if (!sys) return VLC_ENOMEM;
    demux->p_sys = (void *)sys;
    /* a preparse (a playlist or library scan) only asks the host for the title and the length: the song is read as text, never built or played
       (security finding 133); an older host that cannot describe is not asked at all */
    sys->describing = demux->b_preparsing;
    int64_t opened_at = AMP_NOW(); /* the first sound is counted from here: the start of the host and the open of the song are part of the wait */

    wchar_t host[1024];
    char err[256] = "";
    if (amp_link_default_host_path((const void *)&Open, host, sizeof host / sizeof host[0]) != 0)
    {
        Tell(demux, path, "the folder of the plugin was not found");
        goto fail;
    }

    /* two tries: the shared host may end its keep-alive time just as this song connects; the second try starts a new one */
    int greeted = AMP_IO_ERROR;
    for (int attempt = 0; attempt < 2 && greeted != AMP_IO_OK; attempt++)
    {
        if (sys->link)
        {
            amp_client_free(&sys->client);
            amp_link_close(sys->link);
            sys->link = NULL;
        }

        sys->link = amp_link_connect(host, CONNECT_TIMEOUT_MS, err, sizeof err);
        if (!sys->link)
        {
            char why[320];
            snprintf(why, sizeof why, "the AMPLE host did not start: %s", err);
            Tell(demux, path, why);
            goto fail;
        }

        amp_transport io = { sys->link, LinkRead, LinkWrite };
        if (amp_client_init(&sys->client, io) != AMP_IO_OK) goto fail;
        sys->progress_key = -1;
        sys->client.on_progress = ShowProgress;
        sys->client.cancelled = NotWanted;
        sys->client.now_ms = NowMs;
        sys->client.progress_user = demux;
        greeted = amp_client_handshake(&sys->client, CONNECT_TIMEOUT_MS);
        if (greeted == AMP_IO_BAD) break; /* another version: a second try gives the same */
    }

    if (greeted != AMP_IO_OK)
    {
        Tell(demux, path, greeted == AMP_IO_BAD ? "the AMPLE host speaks another protocol version (install the plugin and AMPLE of the same version)"
                                                : "the AMPLE host closed the connection");
        goto fail;
    }

    msg_Dbg(demux, "AMPLE plugin %s, host level %u, hosts started in this process: %d", AMP_PLUGIN_VERSION, (unsigned)sys->client.level, amp_link_hosts_started());

    if (sys->describing && sys->client.level < 3) goto fail;
    amp_info info;
    uint32_t code = 0;
    char text[512] = "";
    uint8_t flags = sys->describing ? AMP_OPEN_DESCRIBE : 0;
    uint8_t mode = ModeFromOption(demux, &flags);
    int r = amp_client_open(&sys->client, path, mode, flags, &info, &code, text, sizeof text, sys->describing ? DESCRIBE_TIMEOUT_MS : OPEN_TIMEOUT_MS,
                            sys->describing ? DESCRIBE_TIMEOUT_MS : OPEN_LIMIT_MS);
    if (r == AMP_IO_CANCELLED) goto fail; /* the person stopped it: nothing to tell */
    if (r == 1)
    {
        msg_Err(demux, "AMPLE host: %s (code %u)", text, (unsigned)code);
        Tell(demux, path, text);
        goto fail;
    }

    if (r != 0)
    {
        Tell(demux, path, r == AMP_IO_TIMEOUT ? "the song took too long to open" : "the AMPLE host did not answer");
        goto fail;
    }

    if (info.warnings[0]) msg_Warn(demux, "AMPLE: %s", info.warnings);
    if (!sys->describing) msg_Info(demux, "AMPLE: song open %lld ms after the request", (long long)((AMP_NOW() - opened_at) / 1000));
    if (info.channels != 2) /* the host gives stereo only */
    {
        msg_Err(demux, "unexpected channel count %u", (unsigned)info.channels);
        goto fail;
    }

    sys->rate = (int)info.rate;
    sys->frames = (int64_t)info.frames;
    strncpy(sys->title, info.title, sizeof sys->title - 1);
    if (sys->describing)
    {
        demux->pf_demux = Demux;
        demux->pf_control = Control;
        return VLC_SUCCESS; /* VLC asks for the meta and the length, then closes */
    }

    sys->reset_pcr = true;
    sys->held_end = &sys->held;
    int64_t prebuffer = var_InheritInteger(demux, "amplet-prebuffer");
    if (prebuffer >= 0) sys->target_us = INT64_C(1000000) * prebuffer;
    else if (sys->client.host_prebuffer_ms != AMP_NO_PREBUFFER) sys->target_us = INT64_C(1000) * sys->client.host_prebuffer_ms;
    else sys->target_us = 0;
    if (sys->target_us > INT64_C(60000000)) sys->target_us = INT64_C(60000000);
    sys->released = sys->target_us == 0;
    sys->asked_at = opened_at;

    es_format_t fmt;
    es_format_Init(&fmt, AUDIO_ES, VLC_CODEC_FL32);
    fmt.audio.i_rate = info.rate;
    fmt.audio.i_channels = 2;
    fmt.audio.i_physical_channels = AOUT_CHANS_STEREO;
    fmt.audio.i_bitspersample = 32;
    fmt.audio.i_blockalign = 8;
    fmt.i_bitrate = (unsigned)info.rate * 2 * 32;
    if (info.title[0]) fmt.psz_description = VlcStrdup(info.title);
    sys->es = es_out_Add(demux->out, &fmt);
    es_format_Clean(&fmt);
    if (!sys->es) goto fail;

    if (amp_client_simple(&sys->client, AMP_PLAY, 2000) != AMP_IO_OK) goto fail;
    demux->pf_demux = Demux;
    demux->pf_control = Control;
    return VLC_SUCCESS;

fail:
    Close(obj);
    return VLC_EGENERIC;
}

static void Close(vlc_object_t *obj)
{
    demux_t *demux = (demux_t *)obj;
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    if (!sys) return;
    if (sys->link)
    {
        amp_client_simple(&sys->client, AMP_BYE, 500);
        amp_client_free(&sys->client);
        amp_link_close(sys->link);
    }

    if (sys->held) block_ChainRelease(sys->held);
    free(sys);
    demux->p_sys = NULL;
}

static void Release(demux_t *demux)
{
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    block_t *block = sys->held;
    sys->held = NULL;
    sys->held_end = &sys->held;
    sys->released = true;
    if (!block) return;
    msg_Info(demux, "AMPLE: %lld ms of audio held, playing %lld ms after the request", (long long)(sys->held_us / 1000), (long long)((AMP_NOW() - sys->asked_at) / 1000));
    sys->held_us = 0;
    if (sys->reset_pcr)
    {
        es_out_Control(demux->out, ES_OUT_RESET_PCR);
        sys->reset_pcr = false;
    }

    es_out_Control(demux->out, ES_OUT_SET_PCR, block->i_pts);
    while (block)
    {
        block_t *next = block->p_next;
        block->p_next = NULL;
        es_out_Send(demux->out, sys->es, block);
        block = next;
    }
}

/* VLC's stream output (a render to a file) drops the last block it gets before the end, also of its own WAV reader:
   one frame of silence after the song is that block, so the song itself is kept whole. */
static void SendTail(demux_t *demux)
{
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    block_t *block = block_Alloc(8);
    if (!block) return;
    memset(block->p_buffer, 0, 8);
    block->i_pts = block->i_dts = VLC_TICK_0 + amp_frames_to_us(sys->position, sys->rate);
    block->i_length = amp_frames_to_us(1, sys->rate);
    es_out_Send(demux->out, sys->es, block);
}

static int Demux(demux_t *demux)
{
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    if (sys->ended || sys->describing) return VLC_DEMUXER_EOF;
    if (sys->client.outstanding == 0 && amp_client_grant(&sys->client, GRANT_FRAMES, 2000) != AMP_IO_OK)
    {
        msg_Err(demux, "the AMPLE host is gone");
        return VLC_DEMUXER_EGENERIC;
    }

    uint64_t start = 0;
    uint32_t frames = 0, code = 0;
    const uint8_t *data = NULL;
    char text[512] = "";
    switch (amp_client_next(&sys->client, POLL_MS, &start, &frames, &data, &code, text, sizeof text))
    {
    case AMP_NEXT_PCM:
    {
        sys->waited_ms = 0;
        if ((int64_t)frames > (int64_t)GRANT_FRAMES * 4) /* never more than was granted: a broken host */
        {
            msg_Err(demux, "the AMPLE host sent %u frames, more than were asked for", (unsigned)frames);
            return VLC_DEMUXER_EGENERIC;
        }

        block_t *block = block_Alloc((size_t)frames * 8); /* little endian float32 on this platform, as on the wire */
        if (!block) return VLC_DEMUXER_EGENERIC;
        memcpy(block->p_buffer, data, (size_t)frames * 8);
        int64_t pts = VLC_TICK_0 + amp_frames_to_us((int64_t)start, sys->rate);
        block->i_pts = block->i_dts = pts;
        block->i_length = amp_frames_to_us((int64_t)frames, sys->rate);
        sys->position = (int64_t)start + frames;
        if (!sys->released)
        {
            block_ChainLastAppend(&sys->held_end, block);
            sys->held_us += block->i_length;
            if (sys->held_us >= sys->target_us) Release(demux);
            return VLC_DEMUXER_SUCCESS;
        }

        if (sys->asked_at)
        {
            msg_Info(demux, "AMPLE: first audio %lld ms after the request", (long long)((AMP_NOW() - sys->asked_at) / 1000));
            sys->asked_at = 0;
        }

        if (sys->reset_pcr)
        {
            es_out_Control(demux->out, ES_OUT_RESET_PCR);
            sys->reset_pcr = false;
        }

        es_out_Control(demux->out, ES_OUT_SET_PCR, pts);
        es_out_Send(demux->out, sys->es, block);
        return VLC_DEMUXER_SUCCESS;
    }
    case AMP_NEXT_END:
        Release(demux); /* a song shorter than the prebuffer plays what there is */
        SendTail(demux);
        sys->ended = true;
        if (sys->position > 0) sys->frames = sys->position; /* where it really ended */
        return VLC_DEMUXER_EOF;
    case AMP_NEXT_ERROR:
        msg_Err(demux, "AMPLE host: %s (code %u)", text, (unsigned)code);
        Tell(demux, AMP_FILE(demux) ? AMP_FILE(demux) : "the song", text);
        return VLC_DEMUXER_EGENERIC;
    case AMP_NEXT_WAIT:
        sys->waited_ms += POLL_MS;
        if (!amp_link_alive(sys->link))
        {
            msg_Err(demux, "the AMPLE host stopped");
            return VLC_DEMUXER_EGENERIC;
        }

        if (sys->waited_ms >= WAIT_LIMIT_MS)
        {
            Tell(demux, AMP_FILE(demux) ? AMP_FILE(demux) : "the song", "no audio from the AMPLE host for 3 minutes");
            return VLC_DEMUXER_EGENERIC;
        }

        return VLC_DEMUXER_SUCCESS; /* buffering: VLC calls again */
    case AMP_NEXT_CLOSED:
        msg_Err(demux, "the AMPLE host closed the connection");
        return VLC_DEMUXER_EGENERIC;
    default:
        msg_Err(demux, "the AMPLE host sent something this plugin cannot read");
        return VLC_DEMUXER_EGENERIC;
    }
}

static int SeekTo(demux_t *demux, int64_t frame)
{
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    if (frame < 0) frame = 0;
    if (frame > sys->frames) frame = sys->frames;
    if (amp_client_seek(&sys->client, frame, 2000) != AMP_IO_OK) return VLC_EGENERIC;
    sys->position = frame;
    sys->reset_pcr = true;
    sys->ended = false;
    sys->waited_ms = 0;
    if (sys->held) block_ChainRelease(sys->held);
    sys->held = NULL;
    sys->held_end = &sys->held;
    sys->held_us = 0;
    sys->released = sys->target_us == 0;
    sys->asked_at = AMP_NOW();
    return VLC_SUCCESS;
}

static int Control(demux_t *demux, int query, va_list args)
{
    amp_sys *sys = (void *)demux->p_sys; /* demux_sys_t in VLC 3, void in VLC 4 */
    switch (query)
    {
    case DEMUX_CAN_SEEK:
    case DEMUX_CAN_PAUSE:
    case DEMUX_CAN_CONTROL_PACE:
        *va_arg(args, bool *) = true;
        return VLC_SUCCESS;
    case DEMUX_GET_PTS_DELAY:
        *va_arg(args, int64_t *) = INT64_C(1000) * var_InheritInteger(demux, "file-caching");
        return VLC_SUCCESS;
    case DEMUX_GET_LENGTH:
        *va_arg(args, int64_t *) = amp_frames_to_us(sys->frames, sys->rate);
        return VLC_SUCCESS;
    case DEMUX_GET_TIME:
        *va_arg(args, int64_t *) = amp_frames_to_us(sys->position, sys->rate);
        return VLC_SUCCESS;
    case DEMUX_GET_POSITION:
        *va_arg(args, double *) = amp_position_fraction(sys->position, sys->frames);
        return VLC_SUCCESS;
    case DEMUX_SET_TIME:
        if (sys->describing) return VLC_EGENERIC;
        return SeekTo(demux, amp_us_to_frames(va_arg(args, int64_t), sys->rate));
    case DEMUX_SET_POSITION:
        if (sys->describing) return VLC_EGENERIC;
        return SeekTo(demux, amp_fraction_to_frame(va_arg(args, double), sys->frames));
    case DEMUX_GET_META:
        ApplyMeta(&sys->client, va_arg(args, vlc_meta_t *));
        return VLC_SUCCESS;
    case DEMUX_SET_PAUSE_STATE:
    {
        if (sys->describing) return VLC_EGENERIC;
        bool pause = va_arg(args, int) != 0;
        if (pause == sys->paused) return VLC_SUCCESS;
        sys->paused = pause;
        return amp_client_simple(&sys->client, pause ? AMP_PAUSE : AMP_PLAY, 2000) == AMP_IO_OK ? VLC_SUCCESS : VLC_EGENERIC;
    }
    default:
        return VLC_EGENERIC;
    }
}
