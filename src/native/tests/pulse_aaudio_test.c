// SPDX-License-Identifier: GPL-3.0-only
// Build with Android NDK clang (API 26+) and -laaudio -llog. No audio device required.
#include <assert.h>
#include <stdio.h>
#include "../shims/pulse_aaudio.c"

int main(void) {
    pa_simple_t p = { .s = (AAudioStream *)&p, .channels = 2, .callback = 1 };
    int16_t data[BLOCK][2], out[BLOCK+1][2];
    for (int i = 0; i < BLOCK; i++) {
        data[i][0] = i + 1;
        data[i][1] = -i - 1;
    }
    // Cross both the end of the ring and the 32-bit frame counter boundary.
    p.read = p.written = UINT32_MAX - 255;
    assert(fake_write(&p, data, sizeof data, NULL) == 0);
    assert(render(p.s, &p, out, 192) == AAUDIO_CALLBACK_RESULT_CONTINUE);
    assert(!memcmp(out, data, 192 * sizeof data[0]));
    render(p.s, &p, out, 384);
    assert(!memcmp(out, data + 192, 320 * sizeof data[0]));
    for (int i = 320; i < 384; i++) assert(!out[i][0] && !out[i][1]);
    assert(p.read == p.written && p.read == 256);
    render(p.s, &p, out, BLOCK);
    for (int i = 0; i < BLOCK; i++) assert(!out[i][0] && !out[i][1]);
    assert(render(p.s, &p, out, BLOCK + 1) == AAUDIO_CALLBACK_RESULT_STOP);
    assert(p.error == AAUDIO_ERROR_OUT_OF_RANGE);
    on_error(p.s, &p, AAUDIO_ERROR_DISCONNECTED);
    assert(p.error == AAUDIO_ERROR_DISCONNECTED);
    puts("pulse_aaudio: passed");
}
