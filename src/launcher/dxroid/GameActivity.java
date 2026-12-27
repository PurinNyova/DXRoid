// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import android.content.Intent;
import android.content.IntentFilter;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.os.Process;
import java.util.Locale;
import android.view.MotionEvent;
import android.view.SurfaceView;
import android.view.ViewGroup;
import android.view.WindowManager;
import com.unity3d.player.UnityPlayerActivity;

/** The Unity player with the DXRoid overlay menu (floating button) on top. */
public class GameActivity extends UnityPlayerActivity {
    private Overlay overlay;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        for (int i = 0; i < mUnityPlayer.getChildCount(); i++) {
            if (mUnityPlayer.getChildAt(i) instanceof SurfaceView)
                ((SurfaceView) mUnityPlayer.getChildAt(i)).setZOrderOnTop(false);
        }
        overlay = new Overlay(this);
        addContentView(overlay, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        overlay.bringToFront();
        keepScreenOn(overlay.prefs().getBoolean("keepScreenOn", true));
        // Only touches that reach the game view land here (not the menu); false lets Unity handle them as before.
        if (Bridge.OK) mUnityPlayer.setOnTouchListener((v, e) -> {
            feedTouch(e);
            overlay.onGameTouch(e, v.getScaleX(), v.getScaleY());
            return false;
        });
    }

    // Screen.SetResolution can retain the previous orientation. Size the player from the
    // actual window instead. Android transforms touch events into the scaled view's pixels.
    void sizePlayer(int width, int height, int percent) {
        if (width <= 0 || height <= 0) return;
        if (percent != 50 && percent != 75) percent = 100;
        int w = Math.max(1, width * percent / 100), h = Math.max(1, height * percent / 100);
        ViewGroup.LayoutParams lp = mUnityPlayer.getLayoutParams();
        mUnityPlayer.setPivotX(0);
        mUnityPlayer.setPivotY(0);
        mUnityPlayer.setScaleX(width / (float) w);
        mUnityPlayer.setScaleY(height / (float) h);
        if (lp.width != w || lp.height != h) {
            lp.width = w;
            lp.height = h;
            mUnityPlayer.setLayoutParams(lp);
        }
    }

    // Render thread choice from the menu; Unity reads these flags only at startup, hence "restart" in the menu.
    @Override
    protected String updateUnityCommandLineArguments(String cmdLine) {
        int t = getSharedPreferences("dxroid", MODE_PRIVATE).getInt("gfxThread", 0);
        String flag = t == 1 ? "-force-gfx-mt" : t == 2 ? "-force-gfx-st" : null;
        if (flag == null) return cmdLine;
        return cmdLine == null || cmdLine.isEmpty() ? flag : cmdLine + " " + flag;
    }

    /** Battery temperature, plus Android's thermal throttling level where the OS reports it (Android 10+). */
    String thermal() {
        Intent b = registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        int t = b == null ? Integer.MIN_VALUE : b.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Integer.MIN_VALUE);
        String s = t == Integer.MIN_VALUE ? "" : String.format(Locale.US, "%.1f°C", t / 10f);
        if (Build.VERSION.SDK_INT >= 29) {
            int st = ((PowerManager) getSystemService(POWER_SERVICE)).getCurrentThermalStatus();
            String[] names = {"", "light", "moderate", "severe", "critical", "emergency", "shutdown"};
            if (st > 0 && st < names.length) s += " throttle:" + names[st];
        }
        return s;
    }

    /** Unity can't start twice in one process: a helper in its own process waits for this one to die, then relaunches. */
    void restart() {
        // RestartActivity kills this process once it's up; killing it here could cancel the launch.
        startActivity(new Intent(this, RestartActivity.class).putExtra("pid", Process.myPid()));
    }

    // Gestures the Unity view declines fall through to here; feeding one event twice is harmless (libdxroid ignores repeats).
    @Override
    public boolean onTouchEvent(MotionEvent e) {
        MotionEvent local = MotionEvent.obtain(e);
        try {
            android.graphics.Matrix inverse = new android.graphics.Matrix();
            if (mUnityPlayer.getMatrix().invert(inverse)) local.transform(inverse);
            if (Bridge.OK) feedTouch(local);
            return super.onTouchEvent(local);
        } finally { local.recycle(); }
    }

    private final float[] xy = new float[512];

    /** Every sample of every pointer, including the ones Android batched between frames, goes to libdxroid's hit test. */
    private void feedTouch(MotionEvent e) {
        float w = mUnityPlayer.getWidth(), ht = mUnityPlayer.getHeight();
        if (w <= 0 || ht <= 0) return;
        int act = e.getActionMasked(), idx = e.getActionIndex(), hist = e.getHistorySize();
        int skip = Math.max(0, hist + 1 - xy.length / 2); // keep the newest samples if a batch is huge
        for (int p = 0; p < e.getPointerCount(); p++) {
            int n = 0;
            for (int h = skip; h < hist; h++) { xy[n++] = e.getHistoricalX(p, h) / w; xy[n++] = e.getHistoricalY(p, h) / ht; }
            xy[n++] = e.getX(p) / w; xy[n++] = e.getY(p) / ht;
            int a = act == MotionEvent.ACTION_CANCEL ? 2
                : act == MotionEvent.ACTION_UP || (act == MotionEvent.ACTION_POINTER_UP && p == idx) ? 1 : 0;
            Bridge.touchEvent(e.getPointerId(p), a, xy, n / 2);
        }
    }

    void keepScreenOn(boolean on) {
        if (on) getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        else getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
    }

    @Override
    protected void onDestroy() {
        if (overlay != null) overlay.stop();
        super.onDestroy();
    }
}
