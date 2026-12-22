// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import android.animation.ObjectAnimator;
import android.animation.PropertyValuesHolder;
import android.animation.StateListAnimator;
import android.animation.TimeInterpolator;
import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.Matrix;
import android.graphics.Outline;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Build;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewOutlineProvider;
import android.view.animation.OvershootInterpolator;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

/** The pink look shared by the launcher and the in-game overlay: palette, rounded drawables, widgets and the ring mark. */
final class Kawaii {
    static final int PINK = 0xFFFF5FA2, PINK_DEEP = 0xFFE8407E, PINK_SOFT = 0xFFFFB3D4, PINK_PALE = 0xFFFFE6F1,
        LAVENDER = 0xFFA98BFF, SKY = 0xFF62B6FF, MINT = 0xFF3FC79C, PEACH = 0xFFFF9A6B, RED = 0xFFFF4D6D,
        PLUM = 0xFF5A2A4A, PLUM_SOFT = 0xFF9A6A88, NIGHT = 0xE04A1D3E;
    static final Typeface BLACK = Typeface.create("sans-serif-black", Typeface.NORMAL),
        BOLD = Typeface.create("sans-serif", Typeface.BOLD);

    private Kawaii() {}

    static int px(Context c, float v) { return Math.round(v * c.getResources().getDisplayMetrics().density); }

    static int mix(int a, int b, float t) {
        return Color.argb(
            Math.round(Color.alpha(a) + (Color.alpha(b) - Color.alpha(a)) * t),
            Math.round(Color.red(a) + (Color.red(b) - Color.red(a)) * t),
            Math.round(Color.green(a) + (Color.green(b) - Color.green(a)) * t),
            Math.round(Color.blue(a) + (Color.blue(b) - Color.blue(a)) * t));
    }

    // ---- drawables ----

    static GradientDrawable round(int color, float radius) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(radius);
        return d;
    }

    static GradientDrawable round(int color, float radius, int stroke, int strokeColor) {
        GradientDrawable d = round(color, radius);
        d.setStroke(stroke, strokeColor);
        return d;
    }

    static GradientDrawable oval(int color) {
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.OVAL);
        d.setColor(color);
        return d;
    }

    /** Diagonal light-to-color fill, the "candy" look of the buttons. */
    static GradientDrawable glossy(int color, float radius) {
        GradientDrawable d = new GradientDrawable(GradientDrawable.Orientation.TL_BR, new int[] {mix(color, Color.WHITE, 0.32f), color});
        d.setCornerRadius(radius);
        return d;
    }

    static StateListDrawable states(Drawable pressed, Drawable disabled, Drawable normal) {
        StateListDrawable s = new StateListDrawable();
        s.addState(new int[] {-android.R.attr.state_enabled}, disabled);
        s.addState(new int[] {android.R.attr.state_pressed}, pressed);
        s.addState(new int[0], normal);
        return s;
    }

    static ColorStateList colors(int disabled, int checked, int normal) {
        return new ColorStateList(new int[][] {{-android.R.attr.state_enabled}, {android.R.attr.state_checked}, {}},
            new int[] {disabled, checked, normal});
    }

    static void shadow(View v, int color) {
        if (Build.VERSION.SDK_INT >= 28) { v.setOutlineSpotShadowColor(color); v.setOutlineAmbientShadowColor(color); }
    }

    /** Pressed views squish a little and bounce back. One instance per view. */
    static StateListAnimator squish() {
        StateListAnimator s = new StateListAnimator();
        s.addState(new int[] {android.R.attr.state_pressed}, scale(0.93f, 70, null));
        s.addState(new int[0], scale(1f, 260, new OvershootInterpolator(3f)));
        return s;
    }

    private static ObjectAnimator scale(float to, long ms, TimeInterpolator interp) {
        ObjectAnimator a = new ObjectAnimator();
        a.setValues(PropertyValuesHolder.ofFloat(View.SCALE_X, to), PropertyValuesHolder.ofFloat(View.SCALE_Y, to));
        a.setDuration(ms);
        if (interp != null) a.setInterpolator(interp);
        return a;
    }

    // ---- widgets ----

    static TextView text(Context c, String s, float sp, int color, boolean bold) {
        TextView t = new TextView(c);
        t.setText(s);
        t.setTextSize(sp);
        t.setTextColor(color);
        if (bold) t.setTypeface(BOLD);
        return t;
    }

    static TextView heading(Context c, String s) {
        TextView t = text(c, s, 18, PINK_DEEP, false);
        t.setTypeface(BLACK);
        return t;
    }

    /** Filled candy pill with white text. */
    static Button pill(Context c, String text, int color) {
        Button b = new Button(c);
        b.setText(text);
        b.setTextSize(13);
        b.setTextColor(colors(0xCCFFFFFF, Color.WHITE, Color.WHITE));
        b.setShadowLayer(px(c, 2), 0, px(c, 1), 0x40000000);
        float r = px(c, 50);
        b.setBackground(states(glossy(mix(color, PLUM, 0.2f), r), round(mix(color, Color.WHITE, 0.55f), r), glossy(color, r)));
        tidy(c, b, 40);
        b.setElevation(px(c, 3));
        shadow(b, color);
        return b;
    }

    /** Outlined white pill with pink text, for settings that cycle on tap. */
    static Button chip(Context c, String text) {
        Button b = new Button(c);
        b.setText(text);
        b.setTextSize(12);
        b.setTextColor(colors(0x80E8407E, PINK_DEEP, PINK_DEEP));
        float r = px(c, 50);
        int s = Math.max(1, px(c, 1.5f));
        b.setBackground(states(round(PINK_PALE, r, s, PINK), round(0x80FFFFFF, r, s, 0x66FFB3D4), round(Color.WHITE, r, s, PINK_SOFT)));
        tidy(c, b, 36);
        return b;
    }

    private static void tidy(Context c, Button b, int minDp) {
        b.setAllCaps(false);
        b.setTypeface(BOLD);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setMinHeight(px(c, minDp));
        b.setMinimumHeight(px(c, minDp));
        b.setPadding(px(c, 12), px(c, 6), px(c, 12), px(c, 6));
        b.setStateListAnimator(squish());
    }

    static EditText field(Context c, String value, String hint, int type) {
        EditText e = new EditText(c);
        e.setSingleLine(true);
        e.setInputType(type);
        e.setText(value);
        e.setHint(hint);
        e.setTextSize(15);
        e.setTextColor(PLUM);
        e.setHintTextColor(0x809A6A88);
        e.setHighlightColor(0x66FFB3D4);
        float r = px(c, 16);
        StateListDrawable bg = new StateListDrawable();
        bg.addState(new int[] {android.R.attr.state_focused}, round(Color.WHITE, r, px(c, 2), PINK));
        bg.addState(new int[0], round(0xFFFFF7FB, r, Math.max(1, px(c, 1.5f)), PINK_SOFT));
        e.setBackground(bg);
        e.setPadding(px(c, 14), px(c, 11), px(c, 14), px(c, 11));
        if (Build.VERSION.SDK_INT >= 29) {
            GradientDrawable cursor = round(PINK, 0);
            cursor.setSize(px(c, 2), px(c, 20));
            e.setTextCursorDrawable(cursor);
        }
        return e;
    }

    static Switch toggle(Context c, String text) {
        Switch s = new Switch(c);
        s.setText(text);
        s.setTextSize(14);
        s.setTextColor(colors(0x809A6A88, PLUM, PLUM));
        s.setThumbTintList(colors(0xFFF3E3EC, PINK, Color.WHITE));
        s.setTrackTintList(colors(0x33B08AA0, PINK_SOFT, 0xFFE6CCD9));
        s.setSwitchPadding(px(c, 12));
        s.setPadding(0, px(c, 6), 0, px(c, 6));
        return s;
    }

    static void tint(SeekBar s) {
        s.setProgressTintList(ColorStateList.valueOf(PINK));
        s.setProgressBackgroundTintList(ColorStateList.valueOf(PINK_SOFT));
        s.setThumbTintList(colors(0xFFE6CCD9, PINK_DEEP, PINK_DEEP));
    }

    /** White rounded card with a soft pink shadow. */
    static LinearLayout card(Context c) {
        LinearLayout l = new LinearLayout(c);
        l.setOrientation(LinearLayout.VERTICAL);
        l.setPadding(px(c, 18), px(c, 16), px(c, 18), px(c, 18));
        l.setBackground(round(0xF2FFFFFF, px(c, 26), Math.max(1, px(c, 1.5f)), PINK_SOFT));
        l.setElevation(px(c, 6));
        shadow(l, PINK);
        return l;
    }

    // ---- shapes ----

    // Material "favorite" icon outline in its 24-unit box (20 units wide, centred near 12, 12.2).
    private static final Path HEART = new Path();
    static {
        HEART.moveTo(12, 21.35f);
        HEART.lineTo(10.55f, 20.03f);
        HEART.cubicTo(5.4f, 15.36f, 2, 12.28f, 2, 8.5f);
        HEART.cubicTo(2, 5.42f, 4.42f, 3, 7.5f, 3);
        HEART.cubicTo(9.24f, 3, 10.91f, 3.81f, 12, 5.09f);
        HEART.cubicTo(13.09f, 3.81f, 14.76f, 3, 16.5f, 3);
        HEART.cubicTo(19.58f, 3, 22, 5.42f, 22, 8.5f);
        HEART.cubicTo(22, 12.28f, 18.6f, 15.36f, 13.45f, 20.04f);
        HEART.close();
    }

    static Path heart(float cx, float cy, float width) {
        float k = width / 20f;
        Matrix m = new Matrix();
        m.setScale(k, k);
        m.postTranslate(cx - 12 * k, cy - 12.2f * k);
        Path p = new Path();
        HEART.transform(m, p);
        return p;
    }

    /** Four-point twinkle. */
    static Path sparkle(float cx, float cy, float r) {
        Path p = new Path();
        p.moveTo(cx, cy - r);
        p.quadTo(cx, cy, cx + r, cy);
        p.quadTo(cx, cy, cx, cy + r);
        p.quadTo(cx, cy, cx - r, cy);
        p.quadTo(cx, cy, cx, cy - r);
        p.close();
        return p;
    }

    // The "D" of assets/dxroid.svg in its 48-unit box.
    private static final Path D = new Path();
    static {
        D.moveTo(17, 14);
        D.lineTo(25, 14);
        D.arcTo(15, 14, 35, 34, -90, 180, false);
        D.lineTo(13, 34);
        D.lineTo(16, 29);
        D.lineTo(25, 29);
        D.arcTo(20, 19, 30, 29, 90, -180, false);
        D.lineTo(14, 19);
        D.close();
    }

    /** The app mark (assets/dxroid.svg): a dark disc, a dashed ring of the eight cabinet buttons and a D. r is half the 48-unit box. */
    static void drawMark(Canvas c, Paint p, float cx, float cy, float r, float spinDeg) {
        float k = r / 24;
        p.setStyle(Paint.Style.FILL);
        p.setColor(0xFF392836);
        c.drawCircle(cx, cy, 21 * k, p);
        p.setStyle(Paint.Style.STROKE);
        p.setStrokeWidth(4 * k);
        p.setColor(0xFFFF8AB8);
        p.setPathEffect(new DashPathEffect(new float[] {14 * k, 2.49f * k}, 0));
        c.save();
        c.rotate(spinDeg, cx, cy);
        c.drawCircle(cx, cy, 21 * k, p);
        c.restore();
        p.setPathEffect(null);
        p.setStyle(Paint.Style.FILL);
        p.setColor(0xFFFFACD0);
        Matrix m = new Matrix();
        m.setScale(k, k);
        m.postTranslate(cx - 24 * k, cy - 24 * k);
        Path d = new Path();
        D.transform(m, d);
        c.drawPath(d, p);
    }

    /** Launcher wallpaper: two faint cabinet rings turning in the corners and hearts/twinkles drifting up. */
    static final class Backdrop extends View {
        private static final int N = 16;
        private static final int[] TINTS = {0x40FF5FA2, 0x38A98BFF, 0x3362B6FF, 0x40FF9A6B};
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final float[] seed = new float[N * 4]; // x, speed, size, phase
        private final float dp;

        Backdrop(Context c) {
            super(c);
            dp = c.getResources().getDisplayMetrics().density;
            java.util.Random r = new java.util.Random(39);
            for (int i = 0; i < seed.length; i += 4) {
                seed[i] = r.nextFloat();
                seed[i + 1] = 0.025f + r.nextFloat() * 0.04f;
                seed[i + 2] = (10 + r.nextFloat() * 16) * dp;
                seed[i + 3] = r.nextFloat();
            }
        }

        @Override
        protected void onDraw(Canvas c) {
            float w = getWidth(), h = getHeight(), t = SystemClock.uptimeMillis() % 3_600_000L / 1000f;
            ring(c, w * 0.95f, h * 0.06f, w * 0.5f, t * 4, 0x2EFF5FA2);
            ring(c, w * 0.02f, h * 0.97f, w * 0.38f, -t * 5, 0x26A98BFF);
            p.setStyle(Paint.Style.FILL);
            for (int i = 0; i < N; i++) {
                float size = seed[i * 4 + 2], ph = seed[i * 4 + 3];
                float y = h + size - (t * seed[i * 4 + 1] + ph) % 1f * (h + 2 * size);
                float x = seed[i * 4] * w + (float) Math.sin(t * 0.9f + ph * 6.28f) * size * 0.7f;
                p.setColor(TINTS[i % TINTS.length]);
                c.drawPath(i % 3 == 0 ? sparkle(x, y, size * 0.6f) : heart(x, y, size), p);
            }
            postInvalidateOnAnimation();
        }

        private void ring(Canvas c, float cx, float cy, float r, float deg, int color) {
            p.setColor(color);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(r * 0.05f);
            c.drawCircle(cx, cy, r, p);
            p.setStyle(Paint.Style.FILL);
            for (int i = 0; i < 8; i++) {
                double a = Math.toRadians(deg + 22.5 + 45 * i);
                c.drawCircle(cx + (float) Math.sin(a) * r, cy - (float) Math.cos(a) * r, r * 0.07f, p);
            }
        }
    }

    static final class Mark extends View {
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final boolean spin;

        Mark(Context c, boolean spin) {
            super(c);
            this.spin = spin;
            setOutlineProvider(new ViewOutlineProvider() { // elevation shadow follows the ring's outer edge
                @Override
                public void getOutline(View v, Outline o) {
                    int w = v.getWidth(), h = v.getHeight(), s = Math.min(w, h) * 23 / 48;
                    o.setOval(w / 2 - s, h / 2 - s, w / 2 + s, h / 2 + s);
                }
            });
            shadow(this, PINK_DEEP);
        }

        @Override
        protected void onDraw(Canvas c) {
            float r = Math.min(getWidth(), getHeight()) / 2f;
            drawMark(c, p, getWidth() / 2f, getHeight() / 2f, r, spin ? SystemClock.uptimeMillis() % 12000 * 0.03f : 0);
            if (spin) postInvalidateOnAnimation(); // stops by itself while hidden or detached
        }
    }
}
