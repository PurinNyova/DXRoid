// SPDX-License-Identifier: GPL-3.0-only
// Host self-check for the overlay bridge: tap latch, frame-time ring, event-driven touch hit test.
//   (VS dev prompt) cl /std:c11 /experimental:c11atomics src\native\tests\dxroid_bridge_test.c /Fe:work\dxroid_bridge_test.exe /Fo:work\
//   or any host C11 compiler: cc -std=c11 src/native/tests/dxroid_bridge_test.c -o dxroid_bridge_test
#include <stdio.h>
#include "../shims/dxroid_bridge.c"

#define CHECK(x) do { ++checks; if (!(x)) { printf("FAIL line %d: %s\n", __LINE__, #x); return 1; } } while (0)

int main(void) {
    int checks = 0;
    CHECK(dxroid_buttons() == 0);
    dxroid_press(1u << 9, 1);                 // Test down
    CHECK(dxroid_buttons() == (1u << 9));
    CHECK(dxroid_buttons() == (1u << 9));     // still held
    dxroid_press(1u << 9, 0);
    CHECK(dxroid_buttons() == 0);
    dxroid_press(1u << 10, 1);                // a tap that ends before the game reads it
    dxroid_press(1u << 10, 0);
    CHECK(dxroid_buttons() == (1u << 10));    // lands once
    CHECK(dxroid_buttons() == 0);

    dxroid_touch(1ull << 33);
    CHECK(dxroid_touch_mask() == (1ull << 33));

    float out[4];
    CHECK(dxroid_frames(out, 4) == 0);
    for (int i = 1; i <= 300; i++) dxroid_frame((float)i);
    CHECK(dxroid_frames(out, 4) == 300);
    CHECK(out[0] == 297 && out[3] == 300);    // newest four, oldest first
    // Event touch: two 10x10 squares side by side on a 100x100 screen (Unity pixels, y up): bit 0 at x 0..10,
    // bit 5 at x 10..20, both y 40..50. Samples are 0..1 of the view, y down.
    const float sq[] = { 0,40, 10,40, 10,50, 0,50,   10,40, 20,40, 20,50, 10,50 };
    const int cnt[] = { 4, 4 }, bit[] = { 0, 5 };
    CHECK(dxroid_take_touch() == 0);
    CHECK(!dxroid_set_sensors(sq, cnt, bit, 2, -1, 100, 100));  // bad radius rejected
    CHECK(dxroid_set_sensors(sq, cnt, bit, 2, 0, 100, 100));
    float p1[] = { 0.05f, 0.55f };                              // (5, 45) inside bit 0
    dxroid_touch_event(0, 0, p1, 1);
    CHECK(dxroid_take_touch() == 1);
    CHECK(dxroid_take_touch() == 1);                            // still held
    float near[] = { 0.09f, 0.55f };                            // (9, 45): 1px from the border
    dxroid_touch_event(0, 0, near, 1);
    CHECK(dxroid_take_touch() == 1);                            // radius 0: only bit 0
    CHECK(dxroid_set_sensors(sq, cnt, bit, 2, 2, 100, 100));
    dxroid_touch_event(0, 0, near, 1);
    CHECK(dxroid_take_touch() == ((1ull << 0) | (1ull << 5)));  // radius 2: both sides of the border
    float slide[] = { 0.05f, 0.55f, 0.15f, 0.55f, 0.50f, 0.55f }; // one batched event crossing both, ending off-panel
    dxroid_touch_event(0, 0, slide, 3);
    CHECK(dxroid_take_touch() == (1ull << 5));                  // in-between sample counts once; bit 0 releases at once
    CHECK(dxroid_take_touch() == 0);                            // finger now off the sensors
    float p2[] = { 0.15f, 0.55f };
    dxroid_touch_event(3, 0, p2, 1);                            // quick tap: down and up before the game reads
    dxroid_touch_event(3, 1, p2, 1);
    CHECK(dxroid_take_touch() == (1ull << 5));                  // lands once
    CHECK(dxroid_take_touch() == 0);
    dxroid_touch_event(1, 0, p1, 1);
    dxroid_touch_event(2, 0, p2, 1);                            // two fingers
    CHECK(dxroid_take_touch() == ((1ull << 0) | (1ull << 5)));
    dxroid_touch_event(1, 2, NULL, 0);                          // cancel
    dxroid_touch_event(2, 1, NULL, 0);                          // up with no samples
    CHECK(dxroid_take_touch() == 0);
    dxroid_take_touch();
    // Fast re-taps: every new contact must reach the game as its own off->on edge.
    dxroid_touch_event(1, 0, p1, 1);
    CHECK(dxroid_take_touch() == 1);
    dxroid_touch_event(1, 1, p1, 1);
    dxroid_touch_event(1, 1, p1, 1);                            // same up fed twice
    CHECK(dxroid_take_touch() == 0);                            // released on the very next frame
    dxroid_touch_event(1, 0, p1, 1);
    CHECK(dxroid_take_touch() == 1);                            // on/off/on taps are kept
    dxroid_touch_event(1, 1, p1, 1);
    dxroid_touch_event(2, 0, p1, 1);                            // lifted and tapped by another finger within one frame
    dxroid_touch_event(2, 1, p1, 1);
    CHECK(dxroid_take_touch() == 0);
    CHECK(dxroid_take_touch() == 1);
    CHECK(dxroid_take_touch() == 0);
    dxroid_take_touch();
    // A held finger wobbling over a border makes no extra taps.
    float off[] = { 0.50f, 0.55f }, wobble[] = { 0.50f, 0.55f, 0.05f, 0.55f };
    dxroid_touch_event(1, 0, p1, 1);
    CHECK(dxroid_take_touch() == 1);
    dxroid_touch_event(1, 0, wobble, 2);
    CHECK(dxroid_take_touch() == 1);                            // off and back within a frame stays held
    dxroid_touch_event(2, 0, p1, 1);
    dxroid_touch_event(2, 1, p1, 1);
    CHECK(dxroid_take_touch() == 1);                            // second finger on a held sensor doesn't break the hold
    dxroid_touch_event(1, 0, off, 1);
    CHECK(dxroid_take_touch() == 0);
    dxroid_touch_event(1, 0, p1, 1);
    CHECK(dxroid_take_touch() == 0);                            // one-frame gap filtered
    CHECK(dxroid_take_touch() == 1);
    dxroid_touch_event(1, 2, NULL, 0);
    CHECK(dxroid_take_touch() == 0);
    dxroid_touch_event(99, 0, p1, 1);                           // bad pointer id ignored
    CHECK(dxroid_take_touch() == 0);
    CHECK(dxroid_touch_mode(1) == 1);                          // seeded from port.ini once
    CHECK(dxroid_touch_mode(0) == 1);                          // later ini value ignored
    dxroid_set_touch_mode(0);                                  // menu flips it
    CHECK(dxroid_touch_mode(1) == 0);

    CHECK(dxroid_touch_radius(20) == 20);                      // seeded once
    CHECK(dxroid_touch_radius(5) == 20);
    dxroid_set_touch_radius(500);                              // slider clamps to 0..100
    CHECK(dxroid_touch_radius(5) == 100);
    uint32_t s0 = dxroid_touch_samples();
    dxroid_touch_event(0, 0, slide, 3);
    CHECK(dxroid_touch_samples() - s0 == 3);
    CHECK(dxroid_radius_view() == 0.02f);                      // radius 2 on a 100-wide screen

    CHECK(dxroid_take_card() == 0);                            // no tap yet
    dxroid_tap_card(); dxroid_tap_card();
    CHECK(dxroid_take_card() == 1);                            // taps coalesce into one read
    CHECK(dxroid_take_card() == 0);                            // consumed

    CHECK(dxroid_gfx() == 0);                                  // untouched until the menu sets it
    dxroid_set_gfx(60 | 4 << 8 | 100 << 16);
    CHECK(dxroid_gfx() == (60 | 4 << 8 | 100 << 16));
    printf("dxroid_bridge: %d checks passed\n", checks);
    return 0;
}
