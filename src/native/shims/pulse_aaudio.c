// SPDX-License-Identifier: GPL-3.0-only
// Android audio sink for upstream maimai-linux cri_audio.c, which plays through dlopen("libpulse-simple.so.0").
// port_redirect.c routes that dlopen here: a fake libpulse-simple whose pa_simple_* run on AAudio.
// Only the mixer waits. Blocking AAudio writes disqualify the stream from Android's fast mixer.
#include <aaudio/AAudio.h>
#include <android/log.h>
#include <stdatomic.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#define LOGI(...) __android_log_print(ANDROID_LOG_INFO, "CriAudio", __VA_ARGS__)
#define LOGE(...) __android_log_print(ANDROID_LOG_ERROR, "CriAudio", __VA_ARGS__)

typedef struct { uint32_t format; uint32_t rate; uint8_t channels; } pa_sample_spec_t; // matches cri_pa_sample_spec
enum { BLOCK = 512, CAPACITY = 2 * BLOCK }; // upstream MIX_BLOCK, stereo PCM16
typedef struct {
    AAudioStream *s;
    int32_t rate, channels;
    int callback, force_blocking;
    _Atomic int error;
    _Atomic uint32_t read, written;
    int16_t pcm[CAPACITY][2];
} pa_simple_t;

static aaudio_data_callback_result_t render(AAudioStream *s, void *user, void *out, int32_t frames) {
    (void)s;
    pa_simple_t *p = user;
    if (frames > BLOCK) {
        // AAudio can change the callback size independently of the hardware burst.
        memset(out, 0, frames * sizeof p->pcm[0]);
        atomic_store(&p->error, AAUDIO_ERROR_OUT_OF_RANGE);
        return AAUDIO_CALLBACK_RESULT_STOP;
    }
    uint32_t pos = atomic_load_explicit(&p->read, memory_order_relaxed);
    uint32_t n = atomic_load_explicit(&p->written, memory_order_acquire) - pos;
    if (n > (uint32_t)frames) n = frames;
    uint32_t start = pos % CAPACITY, first = CAPACITY - start;
    if (first > n) first = n;
    size_t stride = sizeof p->pcm[0];
    memcpy(out, p->pcm + start, first * stride);
    if (first < n) memcpy((char *)out + first * stride, p->pcm, (n - first) * stride);
    if (n < (uint32_t)frames) memset((char *)out + n * stride, 0, (frames - n) * stride);
    atomic_store_explicit(&p->read, pos + n, memory_order_release);
    return AAUDIO_CALLBACK_RESULT_CONTINUE;
}

static void on_error(AAudioStream *s, void *user, aaudio_result_t error) {
    (void)s;
    pa_simple_t *p = user;
    atomic_store(&p->error, error); // only the mixer closes or reopens streams
}

static void close_stream(pa_simple_t *p) {
    if (!p->s) return;
    AAudioStream_requestStop(p->s);
    AAudioStream_close(p->s);
    p->s = NULL;
}

static int try_open(pa_simple_t *p, int callback) {
    AAudioStreamBuilder *b;
    aaudio_result_t r = AAudio_createStreamBuilder(&b);
    if (r != AAUDIO_OK) { LOGE("createStreamBuilder: %s", AAudio_convertResultToText(r)); return 0; }
    AAudioStreamBuilder_setDirection(b, AAUDIO_DIRECTION_OUTPUT);
    AAudioStreamBuilder_setSampleRate(b, p->rate);
    AAudioStreamBuilder_setChannelCount(b, p->channels);
    AAudioStreamBuilder_setFormat(b, AAUDIO_FORMAT_PCM_I16);
    AAudioStreamBuilder_setPerformanceMode(b, AAUDIO_PERFORMANCE_MODE_LOW_LATENCY);
    AAudioStreamBuilder_setSharingMode(b, AAUDIO_SHARING_MODE_SHARED);
    p->read = p->written = 0;
    p->error = 0;
    if (callback) {
        AAudioStreamBuilder_setDataCallback(b, render, p);
        AAudioStreamBuilder_setErrorCallback(b, on_error, p);
    }
    r = AAudioStreamBuilder_openStream(b, &p->s);
    AAudioStreamBuilder_delete(b);
    if (r != AAUDIO_OK) { LOGE("openStream: %s", AAudio_convertResultToText(r)); p->s = NULL; return 0; }
    int32_t burst = AAudioStream_getFramesPerBurst(p->s);
    int fast = AAudioStream_getPerformanceMode(p->s) == AAUDIO_PERFORMANCE_MODE_LOW_LATENCY;
    if (callback && (!fast || burst <= 0 || burst > BLOCK)) {
        close_stream(p);
        return 0;
    }
    p->callback = callback;
    int32_t want = 2 * burst;
    if (!callback && want < 2048) want = burst > 0 ? ((2048 + burst - 1) / burst) * burst : 2048;
    AAudioStream_setBufferSizeInFrames(p->s, want);
    r = AAudioStream_requestStart(p->s);
    LOGI("AAudio sink: %d Hz x%d, burst %d, buffer %d/%d, callback=%d, low-latency=%d, start=%s",
         AAudioStream_getSampleRate(p->s), AAudioStream_getChannelCount(p->s), burst,
         AAudioStream_getBufferSizeInFrames(p->s), AAudioStream_getBufferCapacityInFrames(p->s),
         callback, fast, AAudio_convertResultToText(r));
    if (r != AAUDIO_OK) close_stream(p);
    return r == AAUDIO_OK;
}

static int open_stream(pa_simple_t *p) {
    return (!p->force_blocking && try_open(p, 1)) || try_open(p, 0);
}

static void *fake_new(const char *server, const char *name, int dir, const char *dev, const char *desc,
                      const pa_sample_spec_t *ss, const void *map, const void *attr, int *err) {
    (void)server; (void)name; (void)dir; (void)dev; (void)desc; (void)map; (void)attr;
    pa_simple_t *p = ss->channels == 2 ? calloc(1, sizeof *p) : NULL;
    if (!p) { if (err) *err = -1; return NULL; }
    p->rate = (int32_t)ss->rate;
    p->channels = ss->channels;
    if (!open_stream(p)) { free(p); if (err) *err = -1; return NULL; }
    return p;
}

static int fake_write(void *h, const void *data, size_t bytes, int *err) {
    pa_simple_t *p = h;
    const int16_t *buf = data;
    int32_t left = (int32_t)(bytes / (sizeof(int16_t) * (size_t)p->channels));
    static int heard;
    if (!heard)
        for (size_t i = 0; i < bytes / sizeof(int16_t); i++)
            if (buf[i]) { heard = 1; LOGI("first non-silent buffer (decode+mix working)"); break; }
    if (!p->s && !open_stream(p)) { if (err) *err = -1; return -1; }
    while (left > 0) {
        aaudio_result_t n;
        if (p->callback) {
            uint32_t pos = atomic_load_explicit(&p->written, memory_order_relaxed);
            n = BLOCK - pos % BLOCK;
            if (n > left) n = left;
            memcpy(p->pcm + pos % CAPACITY, buf, n * sizeof p->pcm[0]);
            pos += n;
            atomic_store_explicit(&p->written, pos, memory_order_release);
            // Leave room for the next block. Bound the wait if callbacks stop on a route change.
            for (int tries = 0; ; tries++) {
                int error = atomic_load(&p->error);
                if (error) { n = error; break; }
                uint32_t pending = pos - atomic_load_explicit(&p->read, memory_order_acquire);
                if (pending <= BLOCK) break;
                if (tries >= 200) { n = AAUDIO_ERROR_TIMEOUT; break; }
                usleep(1000);
            }
        } else {
            n = AAudioStream_write(p->s, buf, left, 200 * 1000000LL);
        }
        if (n <= 0) {
            // Route change (headphones, Bluetooth) disconnects the stream: reopen on the next write.
            LOGE("write: %s, reopening", AAudio_convertResultToText(n));
            p->force_blocking = p->callback && (n == AAUDIO_ERROR_OUT_OF_RANGE || n == AAUDIO_ERROR_TIMEOUT);
            close_stream(p);
            if (err) *err = -1;
            return -1;
        }
        buf += n * p->channels;
        left -= n;
    }
    return 0;
}

static void fake_free(void *h) {
    pa_simple_t *p = h;
    close_stream(p);
    free(p);
}

void *pulse_fake_sym(const char *sym) {
    if (strcmp(sym, "pa_simple_new") == 0) return (void *)fake_new;
    if (strcmp(sym, "pa_simple_write") == 0) return (void *)fake_write;
    if (strcmp(sym, "pa_simple_free") == 0) return (void *)fake_free;
    return NULL;
}
