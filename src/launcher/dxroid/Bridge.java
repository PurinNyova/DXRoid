// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

/** JNI side of libdxroid.so (src/native/shims/dxroid_bridge.c); PortRuntime.PortOverlay is the managed side. */
final class Bridge {
    // PortInputState bits.
    static final int SELECT = 1 << 8, TEST = 1 << 9, SERVICE = 1 << 10;

    static final boolean OK;
    static {
        boolean ok;
        try { System.loadLibrary("dxroid"); ok = true; } catch (Throwable t) { ok = false; }
        OK = ok;
    }

    static native void press(int bits, boolean down);
    /** Newest frame times (ms), oldest first, into out; returns how many frames the game has reported in total. */
    static native int frames(float[] out);
    /** Touch sensors the game saw last frame: bit 0 = A1 .. bit 33 = E8. */
    static native long touch();
    /** One pointer's samples (x, y pairs in view pixels, oldest first); action 0 down/move, 1 up, 2 cancel. */
    static native void touchEvent(int id, int action, float[] xy, int n);
    /** -1 before the game starts reading touch, else 1 = event touch, 0 = old per-frame reading. */
    static native int touchMode();
    static native void setTouchMode(boolean events);
    /** Finger radius in thousandths of the panel width; -1 before the game starts reading touch. */
    static native int touchRadius();
    static native void setTouchRadius(int milli);
    /** Touch samples hit-tested so far (all pointers). */
    static native int touchSamples();
    /** Finger radius as a fraction of the screen width, as last applied by the game (0 until then). */
    static native float radiusView();
    /** Graphics settings for the game: fps cap (0 = none) | MSAA samples << 8 | resolution percent << 16. */
    static native void setGfx(int packed);

    private Bridge() {}
}
