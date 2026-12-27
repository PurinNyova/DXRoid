// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.os.Process;
import android.os.SystemClock;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.animation.AccelerateInterpolator;
import android.view.animation.OvershootInterpolator;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;
import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;

/**
 * Overlay on top of the Unity view: a draggable floating button (like iOS AssistiveTouch) that opens a menu with
 * cabinet buttons (Test/Service/Select), a performance graph, a touch-sensor map, a log viewer and app actions.
 * Empty areas are not clickable, so touches there fall through to the game.
 */
final class Overlay extends FrameLayout {
    private static final int TICK_MS = 100;

    private final GameActivity act;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final float dp;
    private final Fab fab;
    private final ScrollView menu;
    private final PerfHud perf;
    private final TouchMap touchMap;
    private final Fingers fingers;
    private final LinearLayout logPanel;
    private final TextView logText;
    private final ScrollView logScroll;
    private final TextView bubble;
    private final Runnable hideBubble = this::fadeBubble;
    private boolean logErrorsOnly, logBusy, ticking, stopped;
    private long lastLogMs;

    Overlay(GameActivity act) {
        super(act);
        this.act = act;
        dp = getResources().getDisplayMetrics().density;

        fingers = new Fingers(act);
        addView(fingers, new LayoutParams(-1, -1));
        perf = new PerfHud(act);
        addView(perf, margins(new LayoutParams(px(260), px(136), Gravity.TOP | Gravity.LEFT), 8));
        touchMap = new TouchMap(act);
        addView(touchMap, margins(new LayoutParams(px(168), px(168), Gravity.TOP | Gravity.RIGHT), 8));

        logText = new TextView(act);
        logText.setTypeface(Typeface.MONOSPACE);
        logText.setTextSize(9);
        logText.setTextColor(0xFFFFE6F1);
        logText.setTextIsSelectable(false);
        logText.setPadding(px(12), px(4), px(12), px(12));
        logScroll = new ScrollView(act);
        logScroll.addView(logText);
        logPanel = new LinearLayout(act);
        logPanel.setOrientation(LinearLayout.VERTICAL);
        GradientDrawable logBg = new GradientDrawable();
        logBg.setColor(0xEB3A1530);
        float r = px(22);
        logBg.setCornerRadii(new float[] {r, r, r, r, 0, 0, 0, 0});
        logBg.setStroke(Math.max(1, px(1.5f)), 0x99FF5FA2);
        logPanel.setBackground(logBg);
        logPanel.setClickable(true);
        TextView logTitle = Kawaii.text(act, "\u266A  Log", 15, Kawaii.PINK_SOFT, false);
        logTitle.setTypeface(Kawaii.BLACK);
        logTitle.setPadding(px(14), px(10), 0, 0);
        logPanel.addView(logTitle);
        LinearLayout logBar = row();
        logBar.setPadding(px(8), px(6), px(8), px(6));
        logBar.addView(chip("Refresh", v -> refreshLog(true)));
        logBar.addView(chip("Errors only", v -> { logErrorsOnly = !logErrorsOnly; ((Button) v).setText(logErrorsOnly ? "All lines" : "Errors only"); refreshLog(true); }));
        logBar.addView(chip("Save", v -> saveLog()));
        logBar.addView(chip("Close", v -> setShown("logs", false)));
        logPanel.addView(logBar);
        logPanel.addView(logScroll, new LinearLayout.LayoutParams(-1, 0, 1));
        addView(logPanel, new LayoutParams(-1, -2, Gravity.BOTTOM));

        menu = buildMenu();
        menu.setVisibility(GONE);
        addView(menu, margins(new LayoutParams(px(352), -2, Gravity.CENTER), 12));

        // Not clickable, so touches pass through it to the game.
        bubble = Kawaii.text(act, "", 13, Color.WHITE, true);
        bubble.setGravity(Gravity.CENTER);
        bubble.setMaxWidth(px(320));
        bubble.setPadding(px(18), px(10), px(18), px(10));
        bubble.setBackground(Kawaii.glossy(Kawaii.PINK, px(50)));
        bubble.setElevation(px(6));
        Kawaii.shadow(bubble, Kawaii.PINK_DEEP);
        bubble.setVisibility(GONE);
        LayoutParams blp = new LayoutParams(-2, -2, Gravity.TOP | Gravity.CENTER_HORIZONTAL);
        blp.topMargin = px(28);
        addView(bubble, blp);

        fab = new Fab(act);
        addView(fab, new LayoutParams(px(60), px(60)));

        applyShown();
        pushGfx();
    }

    SharedPreferences prefs() { return act.getSharedPreferences("dxroid", Context.MODE_PRIVATE); }

    @Override
    protected void onSizeChanged(int w, int h, int oldW, int oldH) {
        super.onSizeChanged(w, h, oldW, oldH);
        // Rotation keeps the Unity activity alive; re-anchor the menu after its children lay out.
        post(() -> {
            fab.restore();
            logPanel.getLayoutParams().height = (int) (getHeight() * 0.38f);
            logPanel.requestLayout();
        });
    }

    void stop() { stopped = true; ui.removeCallbacksAndMessages(null); }

    private int px(float v) { return Math.round(v * dp); }

    private <T extends MarginLayoutParams> T margins(T lp, int dpAll) {
        lp.setMargins(px(dpAll), px(dpAll), px(dpAll), px(dpAll));
        return lp;
    }

    // ---- menu ----

    private ScrollView buildMenu() {
        LinearLayout col = new LinearLayout(act);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(px(18), px(16), px(18), px(16));

        LinearLayout head = row();
        head.setGravity(Gravity.CENTER_VERTICAL);
        head.addView(new Kawaii.Mark(act, false), new LinearLayout.LayoutParams(px(40), px(40)));
        LinearLayout titles = new LinearLayout(act);
        titles.setOrientation(LinearLayout.VERTICAL);
        titles.setPadding(px(12), 0, 0, 0);
        TextView title = label("DXRoid", 22, Kawaii.PINK_DEEP);
        title.setTypeface(Kawaii.BLACK);
        titles.addView(title);
        titles.addView(label(backend() + "  |  " + dataRoot(), 11, Kawaii.PLUM_SOFT));
        head.addView(titles, new LinearLayout.LayoutParams(0, -2, 1));
        col.addView(head);

        col.addView(section("\u2605", "Cabinet buttons"));
        col.addView(note("Hold = held on the cabinet"));
        LinearLayout cab = row();
        cab.addView(holdButton("TEST", Kawaii.PINK, Bridge.TEST));
        cab.addView(holdButton("SERVICE", Kawaii.LAVENDER, Bridge.SERVICE));
        cab.addView(holdButton("SELECT", Kawaii.SKY, Bridge.SELECT));
        cab.addView(smallButton("CARD", Kawaii.MINT, v -> { if (Bridge.OK) { Bridge.tapCard(); toast("Card tapped"); } }));
        col.addView(cab);
        if (!Bridge.OK) col.addView(label("libdxroid.so missing: buttons and graphs are disabled", 11, Kawaii.RED));

        col.addView(section("\u2661", "Overlays"));
        col.addView(toggle("Performance graph", "perf"));
        col.addView(toggle("Touch sensors", "touch"));
        col.addView(toggle("Log viewer", "logs"));

        col.addView(section("\u273F", "Touch"));
        touchMode = Kawaii.toggle(act, "Touch mode: Event");
        touchMode.setOnCheckedChangeListener((b, on) -> {
            touchMode.setText(on ? "Touch mode: Event" : "Touch mode: Per-frame");
            if (!syncing) Bridge.setTouchMode(on);
        });
        col.addView(touchMode);
        radiusLabel = label("", 13, Kawaii.PLUM);
        col.addView(radiusLabel);
        radius = new SeekBar(act);
        Kawaii.tint(radius);
        radius.setMax(100); // thousandths of the panel width, same clamp as port.ini's TouchRadius (0..0.1)
        radius.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar s, int v, boolean user) {
                radiusLabel.setText(String.format(Locale.US, "Finger size: %.3f%s", v / 1000f, v == 0 ? " (point)" : ""));
                if (user) Bridge.setTouchRadius(v);
            }
            @Override public void onStartTrackingTouch(SeekBar s) {}
            @Override public void onStopTrackingTouch(SeekBar s) {}
        });
        col.addView(radius);

        col.addView(section("\u2726", "Graphics"));
        LinearLayout gfx = row();
        gfx.addView(cycle("gfxFps", 60, new int[] {60, 120, 30, 0}, v -> v == 0 ? "FPS: vsync" : "FPS: " + v, this::pushGfx));
        gfx.addView(cycle("gfxMsaa", 4, new int[] {4, 2, 0}, v -> v == 0 ? "MSAA: off" : "MSAA: " + v + "x", this::pushGfx));
        gfx.addView(cycle("gfxRes", 100, new int[] {100, 75, 50}, v -> "Res: " + v + "%", this::pushGfx));
        col.addView(gfx);
        LinearLayout thr = row();
        thr.addView(cycle("gfxThread", 0, new int[] {0, 1, 2}, v -> "Render thread: " + THREAD_NAMES[v] + " (restart)", () -> toast("Applies after Restart")));
        col.addView(thr);

        col.addView(section("\u266A", "App"));
        Switch screen = Kawaii.toggle(act, "Keep screen on");
        screen.setChecked(prefs().getBoolean("keepScreenOn", true));
        screen.setOnCheckedChangeListener((b, on) -> { prefs().edit().putBoolean("keepScreenOn", on).apply(); act.keepScreenOn(on); });
        col.addView(screen);
        LinearLayout app = row();
        app.addView(chip("Save log", v -> saveLog()));
        Button quit = smallButton("Quit (hold)", Kawaii.RED, v -> toast("Hold to quit"));
        quit.setOnLongClickListener(v -> { act.finishAffinity(); Process.killProcess(Process.myPid()); return true; });
        app.addView(quit);
        Button restart = smallButton("Restart (hold)", Kawaii.PEACH, v -> toast("Hold to restart the game"));
        restart.setOnLongClickListener(v -> { act.restart(); return true; });
        app.addView(restart);
        app.addView(chip("Close", v -> showMenu(false)));
        col.addView(app);

        ScrollView sv = new ScrollView(act);
        sv.addView(col);
        sv.setBackground(Kawaii.round(0xF7FFFFFF, px(28), px(2), Kawaii.PINK_SOFT));
        sv.setClipToOutline(true);
        sv.setElevation(px(10));
        Kawaii.shadow(sv, Kawaii.PINK);
        sv.setClickable(true); // taps on the menu never reach the game
        return sv;
    }

    private Switch touchMode;
    private boolean syncing;
    private SeekBar radius;
    private TextView radiusLabel;

    private void showMenu(boolean on) {
        if (on) {
            // Both are -1 until the game starts reading touch (port.ini seeds them); locked until then.
            int m = Bridge.OK ? Bridge.touchMode() : -1;
            syncing = true;
            touchMode.setChecked(m != 0);
            syncing = false;
            touchMode.setEnabled(m >= 0);
            int r = Bridge.OK ? Bridge.touchRadius() : -1;
            radius.setProgress(Math.max(0, r));
            radius.setEnabled(r >= 0);
            if (r < 0) radiusLabel.setText("Finger size: (starts with the game)");
        }
        menu.animate().cancel();
        if (on) {
            menu.setVisibility(VISIBLE);
            menu.setAlpha(0f);
            menu.setScaleX(0.85f);
            menu.setScaleY(0.85f);
            menu.animate().alpha(1f).scaleX(1f).scaleY(1f).setDuration(280).setInterpolator(new OvershootInterpolator(1.6f));
        } else if (menu.getVisibility() == VISIBLE) {
            menu.animate().alpha(0f).scaleX(0.9f).scaleY(0.9f).setDuration(160).setInterpolator(new AccelerateInterpolator())
                .withEndAction(() -> menu.setVisibility(GONE));
        }
        fab.wake();
        fab.invalidate();
    }

    static final String[] THREAD_NAMES = {"default", "multi", "single"};

    interface Label { String of(int v); }

    /** A button that steps through values on each tap, saved in prefs under key. */
    private Button cycle(String key, int def, int[] values, Label label, Runnable changed) {
        Button b = chip(label.of(prefs().getInt(key, def)), null);
        b.setOnClickListener(v -> {
            int cur = prefs().getInt(key, def), i = 0;
            while (i < values.length && values[i] != cur) i++;
            int next = values[(i + 1) % values.length];
            prefs().edit().putInt(key, next).apply();
            b.setText(label.of(next));
            changed.run();
        });
        return b;
    }

    /** Sends the saved fps cap / MSAA / resolution to the game (applied on its next frame). */
    void pushGfx() {
        if (!Bridge.OK) return;
        SharedPreferences p = prefs();
        Bridge.setGfx(p.getInt("gfxFps", 60) | p.getInt("gfxMsaa", 4) << 8 | p.getInt("gfxRes", 100) << 16);
    }

    private Button holdButton(String text, int color, int bits) {
        Button b = smallButton(text, color, null);
        b.setEnabled(Bridge.OK);
        b.setOnTouchListener((v, e) -> {
            int a = e.getActionMasked();
            if (a == MotionEvent.ACTION_DOWN) { Bridge.press(bits, true); v.setPressed(true); }
            else if (a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL) { Bridge.press(bits, false); v.setPressed(false); }
            return true;
        });
        return b;
    }

    private Switch toggle(String text, String key) {
        Switch s = Kawaii.toggle(act, text);
        s.setEnabled(Bridge.OK || key.equals("logs"));
        s.setChecked(prefs().getBoolean(key, false));
        s.setOnCheckedChangeListener((b, on) -> setShown(key, on));
        s.setTag(key);
        return s;
    }

    private void setShown(String key, boolean on) {
        prefs().edit().putBoolean(key, on).apply();
        View sw = menu.findViewWithTag(key);
        if (sw instanceof Switch && ((Switch) sw).isChecked() != on) ((Switch) sw).setChecked(on);
        applyShown();
    }

    private void applyShown() {
        boolean p = Bridge.OK && prefs().getBoolean("perf", false);
        boolean t = Bridge.OK && prefs().getBoolean("touch", false);
        boolean l = prefs().getBoolean("logs", false);
        perf.setVisibility(p ? VISIBLE : GONE);
        touchMap.setVisibility(t ? VISIBLE : GONE);
        fingers.setVisibility(t ? VISIBLE : GONE);
        logPanel.setVisibility(l ? VISIBLE : GONE);
        if (l) refreshLog(true);
        if ((p || t || l) && !ticking) { ticking = true; ui.postDelayed(this::tick, TICK_MS); }
    }

    private void tick() {
        boolean p = perf.getVisibility() == VISIBLE, t = touchMap.getVisibility() == VISIBLE, l = logPanel.getVisibility() == VISIBLE;
        if (stopped || !(p || t || l)) { ticking = false; return; }
        if (p) perf.update();
        if (t) { touchMap.update(); fingers.invalidate(); } // picks up finger-size changes
        if (l) refreshLog(false);
        ui.postDelayed(this::tick, TICK_MS);
    }

    // ---- logs ----

    private List<String> logcatArgs(boolean tail) {
        List<String> a = new ArrayList<>();
        a.add("logcat"); a.add("-d"); a.add("-v"); a.add("time");
        if (tail) { a.add("-t"); a.add("400"); }
        a.add("--pid=" + Process.myPid());
        if (logErrorsOnly) a.add("*:W");
        return a;
    }

    private void refreshLog(boolean now) {
        long t = System.currentTimeMillis();
        if (logBusy || (!now && t - lastLogMs < 2000)) return;
        logBusy = true;
        lastLogMs = t;
        List<String> args = logcatArgs(true);
        new Thread(() -> {
            String text;
            try { text = run(args); } catch (Exception e) { text = "logcat failed: " + e; }
            String shown = text;
            ui.post(() -> {
                logBusy = false;
                boolean atBottom = !logScroll.canScrollVertically(1);
                logText.setText(shown);
                if (atBottom) logScroll.post(() -> logScroll.fullScroll(View.FOCUS_DOWN));
            });
        }, "dxroid-logcat").start();
    }

    private void saveLog() {
        List<String> args = logcatArgs(false);
        new Thread(() -> {
            String msg;
            try {
                File dir = new File(dataRoot(), "logs");
                if (!dir.isDirectory() && !dir.mkdirs()) dir = act.getExternalFilesDir("logs");
                File f = new File(dir, "dxroid-" + new SimpleDateFormat("yyyyMMdd-HHmmss", Locale.US).format(new Date()) + ".txt");
                try (OutputStream o = new FileOutputStream(f)) { o.write(run(args).getBytes("UTF-8")); }
                msg = "Log saved: " + f;
            } catch (Exception e) {
                msg = "Saving the log failed: " + e;
            }
            String m = msg;
            ui.post(() -> toast(m));
        }, "dxroid-savelog").start();
    }

    private static String run(List<String> args) throws Exception {
        java.lang.Process p = new ProcessBuilder(args).redirectErrorStream(true).start();
        StringBuilder sb = new StringBuilder();
        try (BufferedReader r = new BufferedReader(new InputStreamReader(p.getInputStream(), "UTF-8"))) {
            String line;
            while ((line = r.readLine()) != null) sb.append(line).append('\n');
        }
        p.waitFor();
        return sb.toString();
    }

    // ---- info ----

    private String backend() {
        return new File(act.getApplicationInfo().nativeLibraryDir, "libil2cpp.so").exists() ? "IL2CPP" : "Mono";
    }

    private String dataRoot() {
        File f = new File(act.getFilesDir(), "data_root.txt");
        try (InputStream in = new FileInputStream(f)) {
            byte[] b = new byte[(int) f.length()];
            int n = in.read(b);
            String s = new String(b, 0, Math.max(n, 0), "UTF-8").trim();
            if (!s.isEmpty()) return s;
        } catch (Exception ignored) {
        }
        File ext = act.getExternalFilesDir(null);
        return ext == null ? "?" : ext + "/game";
    }

    // ---- small widgets ----

    /** A pink bubble near the top that pops in and fades out after a few seconds; replaces plain toasts. */
    private void toast(String s) {
        if (stopped) return;
        bubble.setText(s);
        bubble.animate().cancel();
        if (bubble.getVisibility() != VISIBLE) {
            bubble.setVisibility(VISIBLE);
            bubble.setAlpha(0f);
            bubble.setScaleX(0.6f);
            bubble.setScaleY(0.6f);
            bubble.setTranslationY(-px(12));
        }
        bubble.animate().alpha(1f).scaleX(1f).scaleY(1f).translationY(0).setDuration(320)
            .setInterpolator(new OvershootInterpolator(2.2f));
        ui.removeCallbacks(hideBubble);
        ui.postDelayed(hideBubble, 3000);
    }

    private void fadeBubble() {
        bubble.animate().alpha(0f).scaleX(0.85f).scaleY(0.85f).setDuration(250).setInterpolator(new AccelerateInterpolator())
            .withEndAction(() -> bubble.setVisibility(GONE));
    }

    private LinearLayout row() {
        LinearLayout r = new LinearLayout(act);
        r.setOrientation(LinearLayout.HORIZONTAL);
        return r;
    }

    private TextView label(String s, int sp, int color) {
        return Kawaii.text(act, s, sp, color, false);
    }

    private TextView section(String icon, String s) {
        TextView t = Kawaii.text(act, icon + "  " + s, 13, Kawaii.PINK_DEEP, false);
        t.setTypeface(Kawaii.BLACK);
        t.setPadding(px(4), px(16), 0, px(6));
        return t;
    }

    private TextView note(String s) {
        TextView t = Kawaii.text(act, s, 11, Kawaii.PLUM_SOFT, false);
        t.setPadding(px(4), 0, 0, px(4));
        return t;
    }

    /** Filled candy button, a weighted cell of its row. */
    private Button smallButton(String text, int color, View.OnClickListener l) {
        return cell(Kawaii.pill(act, text, color), l);
    }

    /** Outlined white pill, a weighted cell of its row. */
    private Button chip(String text, View.OnClickListener l) {
        return cell(Kawaii.chip(act, text), l);
    }

    private Button cell(Button b, View.OnClickListener l) {
        if (l != null) b.setOnClickListener(l);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.setMargins(px(3), px(3), px(3), px(3));
        b.setLayoutParams(lp);
        return b;
    }

    // ---- floating button ----

    private final class Fab extends View {
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final int slop = ViewConfiguration.get(getContext()).getScaledTouchSlop();
        private float downX, downY, startX, startY;
        private boolean dragging;
        private final Runnable dim = () -> animate().alpha(0.4f).setDuration(300);

        Fab(Context c) {
            super(c);
            setClickable(true);
            setContentDescription("DXRoid menu");
        }

        void wake() {
            animate().cancel();
            setAlpha(1f);
            removeCallbacks(dim);
            postDelayed(dim, 3000);
        }

        @Override
        protected void onAttachedToWindow() {
            super.onAttachedToWindow();
            wake();
        }

        private void restore() {
            float w = Overlay.this.getWidth() - getWidth(), h = Overlay.this.getHeight() - getHeight();
            setX(prefs().getBoolean("fabLeft", false) ? 0 : w);
            setY(Math.max(0, Math.min(h, prefs().getFloat("fabY", 0.45f) * h)));
        }

        @Override
        protected void onDraw(Canvas c) {
            float r = getWidth() / 2f;
            p.setStyle(Paint.Style.FILL);
            p.setColor(0x55FFB3D4);
            c.drawCircle(r, r, r, p);
            boolean open = menu.getVisibility() == VISIBLE;
            Kawaii.drawMark(c, p, r, r, r * 0.86f, open ? SystemClock.uptimeMillis() % 12000 * 0.03f : 0);
            if (open) postInvalidateOnAnimation(); // dots spin while the menu is open
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    downX = e.getRawX(); downY = e.getRawY(); startX = getX(); startY = getY();
                    dragging = false;
                    wake();
                    return true;
                case MotionEvent.ACTION_MOVE:
                    float dx = e.getRawX() - downX, dy = e.getRawY() - downY;
                    if (!dragging && Math.hypot(dx, dy) > slop) dragging = true;
                    if (dragging) {
                        setX(clamp(startX + dx, 0, Overlay.this.getWidth() - getWidth()));
                        setY(clamp(startY + dy, 0, Overlay.this.getHeight() - getHeight()));
                    }
                    return true;
                case MotionEvent.ACTION_UP:
                    if (dragging) {
                        // Snap to the nearer side edge, like AssistiveTouch, and remember the spot.
                        float maxX = Overlay.this.getWidth() - getWidth(), maxY = Math.max(1, Overlay.this.getHeight() - getHeight());
                        boolean left = getX() + getWidth() / 2f < Overlay.this.getWidth() / 2f;
                        animate().x(left ? 0 : maxX).setDuration(150);
                        prefs().edit().putBoolean("fabLeft", left).putFloat("fabY", getY() / maxY).apply();
                    } else {
                        performClick();
                        showMenu(menu.getVisibility() != VISIBLE);
                    }
                    wake();
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    wake();
                    return true;
            }
            return false;
        }

        @Override
        public boolean performClick() { return super.performClick(); }

        private float clamp(float v, float lo, float hi) { return Math.max(lo, Math.min(hi, v)); }
    }

    // ---- performance graph ----

    private final class PerfHud extends View {
        private static final int N = 120;
        private final float[] frames = new float[240];
        private final Paint bar = new Paint(Paint.ANTI_ALIAS_FLAG), line = new Paint(), text = new Paint(Paint.ANTI_ALIAS_FLAG);
        private int count, lastTotal, lastSamples, lastSampleFrames;
        private long lastTotalChange, lastProcMs, lastCpuTicks;
        private String header = "waiting for game frames...", mem = "", cpu = "", heat = "", touch = "";

        PerfHud(Context c) {
            super(c);
            setBackground(Kawaii.round(Kawaii.NIGHT, px(18)));
            text.setColor(0xFFFFE6F1);
            text.setTextSize(px(11));
            text.setTypeface(Typeface.MONOSPACE);
            line.setStrokeWidth(Math.max(1, px(1)));
        }

        void update() {
            int total = Bridge.frames(frames);
            count = Math.min(total, frames.length);
            long now = System.currentTimeMillis();
            if (total != lastTotal) { lastTotal = total; lastTotalChange = now; }
            if (count > 0) {
                int k = Math.min(60, count);
                float sum = 0, max = 0;
                for (int i = count - k; i < count; i++) { sum += frames[i]; max = Math.max(max, frames[i]); }
                float avg = sum / k;
                boolean stalled = now - lastTotalChange > 1000;
                header = stalled ? "game paused / loading" : String.format(Locale.US, "%5.1f fps  avg %4.1f  max %5.1f ms", avg > 0 ? 1000f / avg : 0, avg, max);
            }
            if (now - lastProcMs >= 1000) readProc(now);
            invalidate();
        }

        // Process RSS and CPU (100% = one core) from /proc/self; refreshed once a second.
        private void readProc(long now) {
            try (BufferedReader r = new BufferedReader(new InputStreamReader(new FileInputStream("/proc/self/status")))) {
                String l;
                while ((l = r.readLine()) != null)
                    if (l.startsWith("VmRSS:")) { mem = "RAM " + Long.parseLong(l.replaceAll("[^0-9]", "")) / 1024 + " MB"; break; }
            } catch (Exception ignored) {
            }
            try (BufferedReader r = new BufferedReader(new InputStreamReader(new FileInputStream("/proc/self/stat")))) {
                String s = r.readLine();
                String[] f = s.substring(s.lastIndexOf(')') + 2).split(" ");
                long ticks = Long.parseLong(f[11]) + Long.parseLong(f[12]); // utime + stime (fields 14, 15)
                // ticks are 1/100 s (CLK_TCK); 100% = one core busy
                if (lastProcMs > 0) cpu = String.format(Locale.US, "CPU %.0f%%", (ticks - lastCpuTicks) * 1000f / (now - lastProcMs));
                lastCpuTicks = ticks;
            } catch (Exception ignored) {
            }
            lastProcMs = now;
            heat = act.thermal();
            // Touch samples Android delivered per game frame over the last second (>1 means event touch catches more).
            int s = Bridge.touchSamples(), fr = lastTotal - lastSampleFrames;
            touch = fr > 0 ? String.format(Locale.US, "touch %.1f samples/frame", (s - lastSamples) / (float) fr) : "";
            lastSamples = s;
            lastSampleFrames = lastTotal;
        }

        @Override
        protected void onDraw(Canvas c) {
            float pad = px(10), top = px(54), w = getWidth() - 2 * pad, h = getHeight() - top - pad;
            text.setColor(Kawaii.PINK_SOFT);
            c.drawText(header, pad, px(18), text);
            text.setColor(0xFFFFE6F1);
            c.drawText(mem + "   " + cpu + "   " + heat, pad, px(33), text);
            c.drawText(touch, pad, px(47), text);
            // 50 ms = full height; guide lines at 60 fps and 30 fps.
            line.setColor(0x66FF5FA2);
            float y60 = top + h - h * 16.7f / 50f, y30 = top + h - h * 33.3f / 50f;
            c.drawLine(pad, y60, pad + w, y60, line);
            line.setColor(0x66A98BFF);
            c.drawLine(pad, y30, pad + w, y30, line);
            int n = Math.min(N, count);
            float bw = w / N, br = Math.max(0.5f, (bw - 1) / 2);
            for (int i = 0; i < n; i++) {
                float ms = frames[count - n + i];
                bar.setColor(ms <= 17.5f ? Kawaii.MINT : ms <= 34f ? Kawaii.PEACH : Kawaii.RED);
                float bh = Math.min(h, h * ms / 50f);
                float x = pad + (N - n + i) * bw;
                c.drawRoundRect(x, top + h - bh, x + Math.max(1, bw - 1), top + h, br, br, bar);
            }
        }
    }

    // ---- finger circles: where each finger is and how big the game treats it (shown with the touch map) ----

    private final class Fingers extends View {
        private final Paint ring = new Paint(Paint.ANTI_ALIAS_FLAG), dot = new Paint(Paint.ANTI_ALIAS_FLAG), fill = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final float[] xs = new float[10], ys = new float[10];
        private int n;

        Fingers(Context c) {
            super(c);
            ring.setStyle(Paint.Style.STROKE);
            ring.setStrokeWidth(Math.max(2, px(2)));
            ring.setColor(0xDCFF5FA2);
            dot.setColor(Color.WHITE);
            fill.setColor(0x26FF5FA2);
        }

        void set(MotionEvent e) {
            int a = e.getActionMasked(), idx = e.getActionIndex(), k = 0;
            if (a != MotionEvent.ACTION_UP && a != MotionEvent.ACTION_CANCEL)
                for (int p = 0; p < e.getPointerCount() && k < xs.length; p++) {
                    if (a == MotionEvent.ACTION_POINTER_UP && p == idx) continue;
                    xs[k] = e.getX(p); ys[k] = e.getY(p); k++;
                }
            n = k;
            invalidate();
        }

        @Override
        protected void onDraw(Canvas c) {
            float r = Math.max(px(2), Bridge.radiusView() * getWidth()); // same circle the native hit test uses
            for (int i = 0; i < n; i++) {
                c.drawCircle(xs[i], ys[i], r, fill);
                c.drawCircle(xs[i], ys[i], r, ring);
                c.drawCircle(xs[i], ys[i], px(2), dot);
            }
        }
    }

    void onGameTouch(MotionEvent e) {
        if (fingers.getVisibility() == VISIBLE) fingers.set(e);
    }

    // ---- touch sensor map ----

    private final class TouchMap extends View {
        private final Paint on = new Paint(Paint.ANTI_ALIAS_FLAG), off = new Paint(Paint.ANTI_ALIAS_FLAG), text = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path[] shapes = new Path[34];
        private final float[] labelXY = new float[68];
        private long mask, shown = -1;

        TouchMap(Context c) {
            super(c);
            setBackground(Kawaii.oval(Kawaii.NIGHT));
            on.setColor(Kawaii.PINK);
            off.setColor(0x33FFFFFF);
            text.setColor(Color.WHITE);
            text.setTextSize(px(8));
            text.setTextAlign(Paint.Align.CENTER);
        }

        // Round cabinet layout, angles clockwise from 12 o'clock: A/B segments centred on 22.5 + 45i, D/E on 45i,
        // C split into halves. Bit order is the game's: A1 = 0 .. A8 = 7, B 8-15, C1 16, C2 17, D 18-25, E 26-33.
        // shortcut: angles and the C1/C2 sides are from memory of the cabinet, not the game's sensor data; labels let you check.
        @Override
        protected void onSizeChanged(int w, int h, int ow, int oh) {
            float cx = w / 2f, cy = h / 2f, R = Math.min(w, h) / 2f - px(4), gap = 3;
            for (int i = 0; i < 8; i++) {
                float a = 22.5f + 45 * i;
                shapes[i] = sector(cx, cy, R * 0.66f, R, a - 22.5f + gap * 2, 45 - gap * 4);
                shapes[8 + i] = sector(cx, cy, R * 0.22f, R * 0.46f, a - 22.5f + gap, 45 - gap * 2);
                shapes[18 + i] = circleAt(cx, cy, R * 0.86f, 45 * i, R * 0.085f);
                shapes[26 + i] = circleAt(cx, cy, R * 0.56f, 45 * i, R * 0.085f);
                at(i, cx, cy, R * 0.83f, a);
                at(8 + i, cx, cy, R * 0.35f, a);
                at(18 + i, cx, cy, R * 0.86f, 45 * i);
                at(26 + i, cx, cy, R * 0.56f, 45 * i);
            }
            shapes[16] = sector(cx, cy, 0, R * 0.19f, 0 + gap, 180 - gap * 2);
            shapes[17] = sector(cx, cy, 0, R * 0.19f, 180 + gap, 180 - gap * 2);
            at(16, cx, cy, R * 0.09f, 90);
            at(17, cx, cy, R * 0.09f, 270);
        }

        private Path sector(float cx, float cy, float r0, float r1, float startClock, float sweep) {
            Path p = new Path();
            float start = startClock - 90; // Android arcs start at 3 o'clock
            p.arcTo(new RectF(cx - r1, cy - r1, cx + r1, cy + r1), start, sweep, true);
            if (r0 > 0) p.arcTo(new RectF(cx - r0, cy - r0, cx + r0, cy + r0), start + sweep, -sweep);
            else p.lineTo(cx, cy);
            p.close();
            return p;
        }

        private Path circleAt(float cx, float cy, float r, float clock, float size) {
            Path p = new Path();
            double a = Math.toRadians(clock);
            p.addCircle(cx + (float) Math.sin(a) * r, cy - (float) Math.cos(a) * r, size, Path.Direction.CW);
            return p;
        }

        private void at(int bit, float cx, float cy, float r, float clock) {
            double a = Math.toRadians(clock);
            labelXY[bit * 2] = cx + (float) Math.sin(a) * r;
            labelXY[bit * 2 + 1] = cy - (float) Math.cos(a) * r + px(3);
        }

        void update() {
            mask = Bridge.touch();
            if (mask != shown) { shown = mask; invalidate(); }
        }

        @Override
        protected void onDraw(Canvas c) {
            if (shapes[0] == null) return;
            for (int bit = 0; bit < 34; bit++) {
                c.drawPath(shapes[bit], ((mask >> bit) & 1) != 0 ? on : off);
                String name = bit < 8 ? "A" + (bit + 1) : bit < 16 ? "B" + (bit - 7) : bit < 18 ? "C" + (bit - 15) : bit < 26 ? "D" + (bit - 17) : "E" + (bit - 25);
                c.drawText(name, labelXY[bit * 2], labelXY[bit * 2 + 1], text);
            }
        }
    }
}
