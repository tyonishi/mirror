#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <errno.h>
#include <libavcodec/avcodec.h>
#include <libavutil/mem.h>
#include <libavutil/log.h>

typedef struct {
    AVCodecContext *ctx;
    AVPacket *packet;
    AVFrame *frame;
} MirrorAudio;

#define EXPORT __declspec(dllexport)

static void release(MirrorAudio *d)
{
    if (!d) return;
    av_frame_free(&d->frame);
    av_packet_free(&d->packet);
    avcodec_free_context(&d->ctx);
    free(d);
}

/* AAC configurations describe 44.1kHz stereo; only negotiated profiles are accepted. */
EXPORT void *mirror_audio_open(int ct)
{
    const uint8_t eld[] = {0xf8, 0xe8, 0x50, 0x00};
    const uint8_t lc[] = {0x12, 0x10};
    const uint8_t *asc = ct == 8 ? eld : ct == 4 ? lc : NULL;
    int size = ct == 8 ? sizeof(eld) : sizeof(lc);
    if (!asc) return NULL;
    const AVCodec *codec = avcodec_find_decoder(AV_CODEC_ID_AAC);
    if (!codec) return NULL;
    MirrorAudio *d = calloc(1, sizeof(*d));
    if (!d) return NULL;
    av_log_set_level(AV_LOG_QUIET);
    d->ctx = avcodec_alloc_context3(codec);
    d->packet = av_packet_alloc();
    d->frame = av_frame_alloc();
    if (!d->ctx || !d->packet || !d->frame) { release(d); return NULL; }
    d->ctx->extradata = av_mallocz(size + AV_INPUT_BUFFER_PADDING_SIZE);
    if (!d->ctx->extradata) { release(d); return NULL; }
    memcpy(d->ctx->extradata, asc, size);
    d->ctx->extradata_size = size;
    /* The ER decoder path uses the negotiated sample rate directly. */
    d->ctx->sample_rate = 44100;
    av_channel_layout_default(&d->ctx->ch_layout, 2);
    d->ctx->thread_count = 1;
    if (avcodec_open2(d->ctx, codec, NULL) < 0) { release(d); return NULL; }
    return d;
}

static int16_t clip(float v)
{
    if (!isfinite(v)) return 0;
    if (v >= 1.0f) return 32767;
    if (v <= -1.0f) return -32768;
    return (int16_t)(v * 32768.0f);
}

/* Returns decoded stereo frame count, zero if decoder needs more input, negative on error. */
EXPORT int mirror_audio_decode(void *handle, const uint8_t *data, int size, int16_t *pcm, int capacity)
{
    MirrorAudio *d = handle;
    if (!d || !data || !pcm || size <= 0 || size > 8192 || capacity < 2048) return -1;
    av_packet_unref(d->packet);
    if (av_new_packet(d->packet, size) < 0) return -2;
    memcpy(d->packet->data, data, size);
    int result = avcodec_send_packet(d->ctx, d->packet);
    av_packet_unref(d->packet);
    if (result < 0) return result;
    av_frame_unref(d->frame);
    result = avcodec_receive_frame(d->ctx, d->frame);
    if (result == AVERROR(EAGAIN) || result == AVERROR_EOF) return 0;
    if (result < 0) return result;
    AVFrame *f = d->frame;
    if (f->sample_rate != 44100 || f->ch_layout.nb_channels != 2 ||
        f->nb_samples <= 0 || f->nb_samples > capacity / 2) return -3;
    if (f->format == AV_SAMPLE_FMT_FLTP) {
        const float *l = (const float *)f->extended_data[0];
        const float *r = (const float *)f->extended_data[1];
        for (int i=0; i<f->nb_samples; i++) { pcm[i*2] = clip(l[i]); pcm[i*2+1] = clip(r[i]); }
    } else if (f->format == AV_SAMPLE_FMT_FLT) {
        const float *s = (const float *)f->extended_data[0];
        for (int i=0; i<f->nb_samples*2; i++) pcm[i] = clip(s[i]);
    } else if (f->format == AV_SAMPLE_FMT_S16) {
        memcpy(pcm, f->extended_data[0], (size_t)f->nb_samples*4);
    } else if (f->format == AV_SAMPLE_FMT_S16P) {
        const int16_t *l = (const int16_t *)f->extended_data[0];
        const int16_t *r = (const int16_t *)f->extended_data[1];
        for (int i=0; i<f->nb_samples; i++) { pcm[i*2] = l[i]; pcm[i*2+1] = r[i]; }
    } else return -4;
    return f->nb_samples;
}

EXPORT void mirror_audio_close(void *handle) { release(handle); }