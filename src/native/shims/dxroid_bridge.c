// SPDX-License-Identifier: GPL-3.0-only
// libdxroid.so: shared state between the Java overlay menu (dxroid.Bridge, JNI) and PortRuntime (P/Invoke).
// Buttons use PortInputState bits (0-7 ring, 8 Select, 9 Test, 10 Service). Frame times feed the perf HUD.
#include <stdatomic.h>
#include <stdint.h>

#if defined(_WIN32)
#define EXPORT __declspec(dllexport)
#else
#define EXPORT __attribute__((visibility("default")))
#endif

static _Atomic uint32_t g_held, g_tapped;

// Held bits, plus any bit pressed since the last read, so a tap shorter than a game frame still lands once.
EXPORT uint32_t dxroid_buttons(void) { return atomic_load(&g_held) | atomic_exchange(&g_tapped, 0); }

EXPORT void dxroid_press(uint32_t bits, int down) {
    if (down) { atomic_fetch_or(&g_held, bits); atomic_fetch_or(&g_tapped, bits); }
    else atomic_fetch_and(&g_held, ~bits);
}

static _Atomic uint64_t g_touch;
EXPORT void dxroid_touch(uint64_t mask) { atomic_store(&g_touch, mask); }
EXPORT uint64_t dxroid_touch_mask(void) { return atomic_load(&g_touch); }

// ---- event-driven touch: every Android sample (incl. batched history) is hit-tested here, off the game's frame ----
// Sensor polygons come from PortRuntime in Unity screen pixels (y up); samples arrive as 0..1 of the view (y down).
// A finger counts as a circle of the given radius (Unity pixels).
#define MAX_SENSORS 64
#define MAX_VERTS 4096
#define MAX_POINTERS 32
static struct {
    float x[MAX_VERTS], y[MAX_VERTS], bb[MAX_SENSORS][4], r2, w, h;
    int start[MAX_SENSORS], count[MAX_SENSORS], bit[MAX_SENSORS], n;
} g_s;
static atomic_flag g_lock = ATOMIC_FLAG_INIT; // game thread (set_sensors, take_touch) vs hit tests (UI thread); all short
// Under g_lock: sensors under each pointer, sensors newly entered since the last read (g_tap: by a new contact),
// and the last two masks the game was given.
static uint64_t g_ptr[MAX_POINTERS], g_down, g_tap, g_given, g_given2;
static uint32_t g_active; // pointers currently on the screen
static _Atomic uint32_t g_samples; // every touch sample ever hit-tested (menu: samples per frame)
static _Atomic float g_radius_view; // finger radius as a fraction of the screen width (menu: finger circles)

static void lock(void) { while (atomic_flag_test_and_set_explicit(&g_lock, memory_order_acquire)) {} }
static void unlock(void) { atomic_flag_clear_explicit(&g_lock, memory_order_release); }

static float seg_d2(float px, float py, float ax, float ay, float bx, float by) {
    float dx = bx - ax, dy = by - ay, l = dx * dx + dy * dy;
    float t = l > 0 ? ((px - ax) * dx + (py - ay) * dy) / l : 0;
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    float ex = ax + t * dx - px, ey = ay + t * dy - py;
    return ex * ex + ey * ey;
}

// Caller holds the lock.
static uint64_t hit(float px, float py) {
    uint64_t m = 0;
    for (int s = 0; s < g_s.n; s++) {
        if (px < g_s.bb[s][0] || px > g_s.bb[s][2] || py < g_s.bb[s][1] || py > g_s.bb[s][3]) continue;
        const float *x = g_s.x + g_s.start[s], *y = g_s.y + g_s.start[s];
        int c = g_s.count[s], in = 0;
        for (int i = 0, j = c - 1; i < c; j = i++)
            if ((y[i] > py) != (y[j] > py) && px < (x[j] - x[i]) * (py - y[i]) / (y[j] - y[i]) + x[i]) in = !in;
        for (int i = 0, j = c - 1; !in && g_s.r2 > 0 && i < c; j = i++)
            if (seg_d2(px, py, x[j], y[j], x[i], y[i]) <= g_s.r2) in = 1;
        if (in) m |= 1ull << g_s.bit[s];
    }
    return m;
}

// xy: all polygons' vertices back to back (x, y pairs); counts[i] vertices for sensor bit bits[i];
// w, h: Unity screen size. n = 0 turns event touch off. Returns 0 if rejected.
EXPORT int dxroid_set_sensors(const float *xy, const int *counts, const int *bits, int n, float radius, float w, float h) {
    int total = 0;
    if (n < 0 || n > MAX_SENSORS || !(radius >= 0) || !(w > 0) || !(h > 0)) return 0;
    for (int i = 0; i < n; i++) {
        if (counts[i] < 3 || bits[i] < 0 || bits[i] > 63) return 0;
        total += counts[i];
        if (total > MAX_VERTS) return 0;
    }
    lock();
    for (int i = 0, v = 0; i < n; i++) {
        g_s.start[i] = v; g_s.count[i] = counts[i]; g_s.bit[i] = bits[i];
        float *bb = g_s.bb[i];
        bb[0] = bb[1] = 3.4e38f; bb[2] = bb[3] = -3.4e38f;
        for (int k = 0; k < counts[i]; k++, v++) {
            float x = g_s.x[v] = xy[2 * v], y = g_s.y[v] = xy[2 * v + 1];
            if (x < bb[0]) bb[0] = x; if (y < bb[1]) bb[1] = y;
            if (x > bb[2]) bb[2] = x; if (y > bb[3]) bb[3] = y;
        }
        bb[0] -= radius; bb[1] -= radius; bb[2] += radius; bb[3] += radius;
    }
    g_s.n = n; g_s.r2 = radius * radius; g_s.w = w; g_s.h = h;
    unlock();
    atomic_store(&g_radius_view, radius / w);
    return 1;
}

// One pointer's samples (0..1 of the view, y down), oldest first. action: 0 down/move, 1 up (its samples still
// count once), 2 cancel.
EXPORT void dxroid_touch_event(int id, int action, const float *xy, int n) {
    if (id < 0 || id >= MAX_POINTERS) return;
    uint32_t me = 1u << id;
    lock();
    int fresh = !(g_active & me);
    if (action == 2 || (action == 1 && fresh)) n = 0; // an up can be fed twice (GameActivity.onTouchEvent)
    uint64_t others = 0, cur = g_ptr[id];
    for (int i = 0; i < MAX_POINTERS; i++) if (i != id) others |= g_ptr[i];
    for (int i = 0; i < n; i++) {
        uint64_t h = hit(xy[2 * i] * g_s.w, (1 - xy[2 * i + 1]) * g_s.h), rise = h & ~(cur | others);
        g_down |= rise;
        if (fresh && i == 0) g_tap |= rise;
        cur = h;
    }
    g_ptr[id] = action ? 0 : cur;
    g_active = action ? g_active & ~me : g_active | me;
    unlock();
    if (n > 0) atomic_fetch_add(&g_samples, (uint32_t)n);
}

// Touch mode: -1 until the game reports port.ini's TouchEvents, then 0 per-frame / 1 events; the menu flips it.
static _Atomic int g_mode = -1;

// Game thread, each frame: seeds the mode from port.ini once, returns the current one.
EXPORT int dxroid_touch_mode(int ini) {
    int unset = -1;
    atomic_compare_exchange_strong(&g_mode, &unset, ini ? 1 : 0);
    return atomic_load(&g_mode);
}

EXPORT void dxroid_set_touch_mode(int events) { atomic_store(&g_mode, events ? 1 : 0); }

// Finger radius in thousandths of the panel width: -1 until seeded from port.ini's TouchRadius; the menu slider sets it.
static _Atomic int g_radius_milli = -1;

EXPORT int dxroid_touch_radius(int ini_milli) {
    int unset = -1;
    atomic_compare_exchange_strong(&g_radius_milli, &unset, ini_milli < 0 ? 0 : ini_milli);
    return atomic_load(&g_radius_milli);
}

EXPORT void dxroid_set_touch_radius(int milli) { atomic_store(&g_radius_milli, milli < 0 ? 0 : milli > 100 ? 100 : milli); }

EXPORT uint32_t dxroid_touch_samples(void) { return atomic_load(&g_samples); }

EXPORT float dxroid_radius_view(void) { return atomic_load(&g_radius_view); }

// Cabinet reader: one tap = one dummy Aime card read (AMDaemon fake polls while the game scans).
static _Atomic int g_card;
EXPORT void dxroid_tap_card(void) { atomic_store(&g_card, 1); }
EXPORT int dxroid_take_card(void) { return atomic_exchange(&g_card, 0); }

// Menu graphics settings, packed: fps cap | MSAA << 8 | resolution % << 16. 0 until the menu sets it.
static _Atomic int g_gfx;
EXPORT int dxroid_gfx(void) { return atomic_load(&g_gfx); }
EXPORT void dxroid_set_gfx(int packed) { atomic_store(&g_gfx, packed); }

// Sensors under a finger now, plus every sensor newly entered since the last call. Game thread, once per frame.
// The game only judges off->on edges, so a sensor released and tapped again since the last call reads off once, then on.
EXPORT uint64_t dxroid_take_touch(void) {
    lock();
    uint64_t m = g_down, retap = g_tap & g_given;
    for (int i = 0; i < MAX_POINTERS; i++) m |= g_ptr[i];
    // A one-frame gap without a new contact is a finger wobbling on a border: drop it like the game's own filter does.
    m &= ~(retap | (g_given2 & ~g_given & ~g_tap));
    g_down = g_tap = retap;
    g_given2 = g_given;
    g_given = m;
    unlock();
    return m;
}

#define FRAMES 256
static float g_ring[FRAMES];
static _Atomic uint32_t g_count;

// Game main thread only (single writer); the HUD may read a torn slot, which only nudges one bar.
EXPORT void dxroid_frame(float ms) {
    uint32_t n = atomic_load(&g_count);
    g_ring[n % FRAMES] = ms;
    atomic_store(&g_count, n + 1);
}

// Copies the newest min(total, cap) frame times, oldest first, into out. Returns the total ever recorded.
EXPORT uint32_t dxroid_frames(float *out, uint32_t cap) {
    uint32_t n = atomic_load(&g_count);
    if (cap > FRAMES) cap = FRAMES;
    uint32_t k = n < cap ? n : cap;
    for (uint32_t j = 0; j < k; j++) out[j] = g_ring[(n - k + j) % FRAMES];
    return n;
}

#if defined(__ANDROID__)
#include <jni.h>

JNIEXPORT void JNICALL Java_dxroid_Bridge_press(JNIEnv *env, jclass cls, jint bits, jboolean down) {
    (void)env; (void)cls;
    dxroid_press((uint32_t)bits, down);
}

JNIEXPORT jint JNICALL Java_dxroid_Bridge_frames(JNIEnv *env, jclass cls, jfloatArray out) {
    (void)cls;
    float tmp[FRAMES];
    jsize len = (*env)->GetArrayLength(env, out);
    uint32_t n = dxroid_frames(tmp, (uint32_t)len);
    uint32_t k = n < (uint32_t)len ? n : (uint32_t)len;
    if (k > FRAMES) k = FRAMES;
    (*env)->SetFloatArrayRegion(env, out, 0, (jsize)k, tmp);
    return (jint)n;
}

JNIEXPORT jlong JNICALL Java_dxroid_Bridge_touch(JNIEnv *env, jclass cls) {
    (void)env; (void)cls;
    return (jlong)dxroid_touch_mask();
}

JNIEXPORT jint JNICALL Java_dxroid_Bridge_touchMode(JNIEnv *env, jclass cls) {
    (void)env; (void)cls;
    return atomic_load(&g_mode);
}

JNIEXPORT void JNICALL Java_dxroid_Bridge_setTouchMode(JNIEnv *env, jclass cls, jboolean events) {
    (void)env; (void)cls;
    dxroid_set_touch_mode(events);
}

JNIEXPORT jint JNICALL Java_dxroid_Bridge_touchRadius(JNIEnv *env, jclass cls) {
    (void)env; (void)cls;
    return atomic_load(&g_radius_milli);
}

JNIEXPORT void JNICALL Java_dxroid_Bridge_setTouchRadius(JNIEnv *env, jclass cls, jint milli) {
    (void)env; (void)cls;
    dxroid_set_touch_radius(milli);
}

JNIEXPORT jint JNICALL Java_dxroid_Bridge_touchSamples(JNIEnv *env, jclass cls) {
    (void)env; (void)cls;
    return (jint)dxroid_touch_samples();
}

JNIEXPORT jfloat JNICALL Java_dxroid_Bridge_radiusView(JNIEnv *env, jclass cls) {
    (void)env; (void)cls;
    return dxroid_radius_view();
}

JNIEXPORT void JNICALL Java_dxroid_Bridge_setGfx(JNIEnv *env, jclass cls, jint packed) {
    (void)env; (void)cls;
    dxroid_set_gfx(packed);
}


JNIEXPORT void JNICALL Java_dxroid_Bridge_touchEvent(JNIEnv *env, jclass cls, jint id, jint action, jfloatArray xy, jint n) {
    (void)cls;
    float tmp[512];
    jsize len = (*env)->GetArrayLength(env, xy) / 2;
    if (n > len) n = len;
    if (n > 256) n = 256;
    if (n < 0) n = 0;
    (*env)->GetFloatArrayRegion(env, xy, 0, n * 2, tmp);
    dxroid_touch_event(id, action, tmp, n);
}
#endif
