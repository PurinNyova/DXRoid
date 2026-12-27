// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import android.animation.ObjectAnimator;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Shader;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.Settings;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.animation.OvershootInterpolator;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Pre-start screen: pick the game data folder, then start Unity. The chosen path is written to
 * <app files>/data_root.txt, which PortPaths.ResolveRoot reads first.
 */
public class LauncherActivity extends Activity {
    static final String MARKER = "Sinmai_Data";
    static final String NET_INI = "network.ini";
    private LinearLayout list;
    private TextView status, accessInfo;
    private Button access;
    private ScrollView scroll;
    private EditText custom, server, accessCode, keychip;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        FrameLayout root = new FrameLayout(this);
        root.setBackground(new GradientDrawable(GradientDrawable.Orientation.TL_BR, new int[] {0xFFFFF2F8, 0xFFFFE0EE, 0xFFEFE3FF}));
        root.addView(new Kawaii.Backdrop(this), new FrameLayout.LayoutParams(-1, -1));

        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.setPadding(px(20), px(30), px(20), px(30));
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setVerticalScrollBarEnabled(false);
        scroll.setOverScrollMode(View.OVER_SCROLL_NEVER);
        scroll.addView(col);
        root.addView(scroll, new FrameLayout.LayoutParams(-1, -1));

        col.addView(header());
        status = Kawaii.text(this, "", 13, Kawaii.RED, true);
        status.setGravity(Gravity.CENTER);
        status.setPadding(px(16), px(10), px(16), px(10));
        status.setBackground(Kawaii.round(Color.WHITE, px(50), px(2), Kawaii.RED));
        status.setVisibility(View.GONE);
        col.addView(status, gap(16));

        LinearLayout files = Kawaii.card(this);
        files.addView(cardTitle("\u2661", "Storage"));
        accessInfo = Kawaii.text(this, "", 13, Kawaii.PLUM_SOFT, true);
        files.addView(accessInfo);
        access = Kawaii.pill(this, "", Kawaii.LAVENDER);
        access.setOnClickListener(v -> requestAllFiles());
        files.addView(access, gap(12));
        col.addView(files, gap(16));

        // Online play: saved into <data folder>/network.ini on start. Empty server = offline.
        // Above the folder list because tapping a folder starts the game immediately.
        String[] net = readNet(new File(prefs().getString("root", ""), NET_INI));
        LinearLayout online = Kawaii.card(this);
        online.addView(cardTitle("\u266A", "Online play"));
        online.addView(hint("Optional. Leave the server empty to play offline."));
        server = labeled(online, "Server", net[0], "ALL.Net + Aime host, e.g. 192.168.1.90",
            InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        accessCode = labeled(online, "Access code", net[1], "20 digits for the on-screen Aime reader", InputType.TYPE_CLASS_NUMBER);
        keychip = labeled(online, "Keychip (optional)", net[2], "e.g. A69E-01A88888888",
            InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS);
        TextView chipHint = hint("Servers like AquaNet link the keychip to your account.");
        chipHint.setPadding(px(4), px(6), 0, 0);
        online.addView(chipHint);
        col.addView(online, gap(16));

        LinearLayout data = Kawaii.card(this);
        data.addView(cardTitle("\u2605", "Game data"));
        data.addView(hint("Tap Settings to edit mai2.ini, or tap a folder to play."));
        list = new LinearLayout(this);
        list.setOrientation(LinearLayout.VERTICAL);
        data.addView(list);
        custom = labeled(data, "Or type a path", prefs().getString("root", ""), "/storage/emulated/0/DXRoid",
            InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        Button settings = Kawaii.chip(this, "Settings for this path");
        settings.setOnClickListener(v -> gameSettings(custom.getText().toString().trim()));
        data.addView(settings, gap(10));
        col.addView(data, gap(16));

        Button go = Kawaii.pill(this, "Let's play!  \u266A", Kawaii.PINK);
        go.setTextSize(18);
        go.setTypeface(Kawaii.BLACK);
        go.setMinHeight(px(58));
        go.setMinimumHeight(px(58));
        go.setElevation(px(8));
        go.setOnClickListener(v -> start(custom.getText().toString().trim()));
        col.addView(go, gap(22));

        TextView foot = Kawaii.text(this, "made with \u2661 for the circle", 11, Kawaii.PLUM_SOFT, false);
        foot.setGravity(Gravity.CENTER);
        col.addView(foot, gap(14));

        setContentView(root);

        // Cards pop in one after another.
        for (int i = 0; i < col.getChildCount(); i++) {
            View v = col.getChildAt(i);
            v.setAlpha(0f);
            v.setTranslationY(px(32));
            v.animate().alpha(1f).translationY(0).setStartDelay(70L * i).setDuration(450).setInterpolator(new OvershootInterpolator(1.3f));
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        refresh();
    }

    private int px(float v) { return Kawaii.px(this, v); }

    private LinearLayout.LayoutParams gap(int topDp) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.topMargin = px(topDp);
        return lp;
    }

    private View header() {
        LinearLayout h = new LinearLayout(this);
        h.setGravity(Gravity.CENTER_VERTICAL);
        Kawaii.Mark mark = new Kawaii.Mark(this, true);
        mark.setElevation(px(8));
        h.addView(mark, new LinearLayout.LayoutParams(px(76), px(76)));

        LinearLayout words = new LinearLayout(this);
        words.setOrientation(LinearLayout.VERTICAL);
        TextView title = Kawaii.text(this, "DXRoid", 38, Kawaii.PINK_DEEP, false);
        title.setTypeface(Kawaii.BLACK);
        title.setIncludeFontPadding(false);
        float w = title.getPaint().measureText("DXRoid");
        title.getPaint().setShader(new LinearGradient(0, 0, w, 0, Kawaii.PINK, Kawaii.LAVENDER, Shader.TileMode.CLAMP));
        words.addView(title);
        TextView sub = Kawaii.text(this, "a rhythm cabinet in your pocket \u266A", 13, Kawaii.PLUM_SOFT, true);
        words.addView(sub);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.leftMargin = px(16);
        h.addView(words, lp);
        return h;
    }

    private TextView cardTitle(String icon, String s) {
        TextView t = Kawaii.heading(this, icon + "  " + s);
        t.setPadding(0, 0, 0, px(4));
        return t;
    }

    private TextView hint(String s) {
        return Kawaii.text(this, s, 12, Kawaii.PLUM_SOFT, false);
    }

    private EditText labeled(LinearLayout parent, String label, String value, String hint, int type) {
        TextView l = Kawaii.text(this, label, 12, Kawaii.PINK_DEEP, true);
        l.setPadding(px(6), px(14), 0, px(6));
        parent.addView(l);
        EditText e = Kawaii.field(this, value, hint, type);
        parent.addView(e);
        return e;
    }

    /** Shows a problem in the bubble under the title, scrolls up to it and gives it a little shake. */
    private void say(String msg) {
        status.setText(msg);
        status.setVisibility(View.VISIBLE);
        scroll.smoothScrollTo(0, 0);
        ObjectAnimator.ofFloat(status, View.TRANSLATION_X, 0, px(10), -px(8), px(6), -px(3), 0).setDuration(420).start();
    }

    private View folderRow(String path, boolean ok) {
        LinearLayout r = new LinearLayout(this);
        r.setGravity(Gravity.CENTER_VERTICAL);
        r.setPadding(px(12), px(10), px(12), px(10));
        float rad = px(20);
        int s = Math.max(1, px(1.5f));
        r.setBackground(Kawaii.states(Kawaii.round(Kawaii.PINK_PALE, rad, s, Kawaii.PINK),
            Kawaii.round(0xB3FFF7FB, rad, s, 0x55E6CCD9), Kawaii.round(0xFFFFF7FB, rad, s, Kawaii.PINK_SOFT)));
        r.setStateListAnimator(Kawaii.squish());

        TextView dot = Kawaii.text(this, ok ? "\u266A" : "?", 16, Color.WHITE, true);
        dot.setGravity(Gravity.CENTER);
        dot.setBackground(Kawaii.oval(ok ? Kawaii.MINT : 0xFFE6CCD9));
        r.addView(dot, new LinearLayout.LayoutParams(px(36), px(36)));

        LinearLayout t = new LinearLayout(this);
        t.setOrientation(LinearLayout.VERTICAL);
        t.addView(Kawaii.text(this, ok ? "Game data found!" : "Nothing here yet", 14, ok ? Kawaii.PLUM : Kawaii.PLUM_SOFT, true));
        TextView p = Kawaii.text(this, path, 11, Kawaii.PLUM_SOFT, false);
        p.setSingleLine(true);
        p.setEllipsize(TextUtils.TruncateAt.START);
        t.addView(p);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.leftMargin = px(12);
        lp.rightMargin = px(8);
        r.addView(t, lp);

        if (ok) {
            Button settings = Kawaii.chip(this, "Settings");
            settings.setContentDescription("Game settings for " + path);
            settings.setOnClickListener(v -> gameSettings(path));
            t.addView(settings, gap(6));
            TextView play = Kawaii.text(this, "PLAY", 12, Color.WHITE, false);
            play.setTypeface(Kawaii.BLACK);
            play.setPadding(px(14), px(6), px(14), px(6));
            play.setBackground(Kawaii.glossy(Kawaii.PINK, px(50)));
            r.addView(play);
        }
        r.setOnClickListener(v -> start(path));
        r.setEnabled(ok);
        r.setAlpha(ok ? 1f : 0.65f);
        return r;
    }

    private Switch setting(LinearLayout parent, String label, boolean enabled) {
        Switch toggle = Kawaii.toggle(this, label);
        toggle.setChecked(enabled);
        toggle.setMinHeight(px(48));
        parent.addView(toggle, gap(0));
        return toggle;
    }

    private void gameSettings(String path) {
        if (path.isEmpty() || !new File(path, MARKER).isDirectory()) {
            say("Choose a game data folder first.");
            return;
        }
        Mai2Ini ini;
        try {
            ini = new Mai2Ini(new File(path, "mai2.ini").toPath());
        } catch (IOException | SecurityException e) {
            say("Cannot read mai2.ini: " + e.getMessage());
            return;
        }

        LinearLayout panel = Kawaii.card(this);
        panel.addView(cardTitle("\u266A", "Game settings"));
        panel.addView(hint(path + "/mai2.ini"));
        panel.addView(Kawaii.text(this, "Free Play is always on", 14, Kawaii.PLUM, true), gap(16));
        int original = ini.get("MaxTrack");
        EditText tracks = labeled(panel, "Tracks in normal mode", Integer.toString(original), "0", InputType.TYPE_CLASS_NUMBER);
        tracks.setContentDescription("Tracks in normal mode");
        tracks.setSelectAllOnFocus(true);
        panel.addView(hint("0 uses the game default. Choose 1 to 6 to override it."), gap(4));
        Switch allOpen = setting(panel, "Open all charts", ini.get("AllOpen") != 0);
        Switch autoPlay = setting(panel, "AutoPlay (test mode)", ini.get("AutoPlay") != 0);
        Switch debugDisp = setting(panel, "Debug display", ini.get("DebugDisp") != 0);
        TextView error = Kawaii.text(this, "", 13, Kawaii.RED, true);
        error.setVisibility(View.GONE);
        error.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        panel.addView(error);
        ScrollView content = new ScrollView(this);
        content.addView(panel);
        AlertDialog dialog = new AlertDialog.Builder(this, android.R.style.Theme_Material_Light_Dialog_Alert)
            .setView(content).setNegativeButton("Cancel", null).setPositiveButton("Save", null).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            String value = tracks.getText().toString().trim();
            if (!value.equals(Integer.toString(original)) && !value.matches("[0-6]")) {
                tracks.setError("Enter a number from 0 to 6");
                tracks.requestFocus();
                return;
            }
            try {
                ini.save(Integer.parseInt(value), allOpen.isChecked(), autoPlay.isChecked(), debugDisp.isChecked());
                dialog.dismiss();
                Toast.makeText(this, "Settings saved for the next launch", Toast.LENGTH_SHORT).show();
            } catch (IOException | SecurityException e) {
                error.setText("Cannot save mai2.ini: " + e.getMessage());
                error.setVisibility(View.VISIBLE);
                content.post(() -> content.fullScroll(View.FOCUS_DOWN));
            }
        });
    }

    // network.ini keys the start screen edits, in field order.
    static final String[] NET_KEYS = {"Server", "AccessCode", "Keychip"};

    private static String[] readNet(File ini) {
        String[] out = {"", "", ""};
        if (!ini.isFile()) return out;
        try {
            for (String line : Files.readAllLines(ini.toPath(), StandardCharsets.UTF_8)) {
                int k = netKey(line);
                if (k >= 0) out[k] = line.substring(line.indexOf('=') + 1).trim();
            }
        } catch (Exception ignored) { }
        return out;
    }

    private static int netKey(String line) {
        int eq = line.indexOf('=');
        String key = eq > 0 ? line.substring(0, eq).trim() : "";
        for (int i = 0; i < NET_KEYS.length; i++) if (NET_KEYS[i].equalsIgnoreCase(key)) return i;
        return -1;
    }

    // Replaces the NET_KEYS lines and keeps every other line (comments etc.). No lines left = file removed.
    static void writeNet(File ini, String... values) throws IOException {
        List<String> lines = new ArrayList<>();
        if (ini.isFile())
            for (String line : Files.readAllLines(ini.toPath(), StandardCharsets.UTF_8))
                if (netKey(line) < 0) lines.add(line);
        for (int i = 0; i < NET_KEYS.length; i++)
            if (!values[i].isEmpty()) lines.add(NET_KEYS[i] + "=" + values[i]);
        if (lines.isEmpty()) { ini.delete(); return; }
        Files.write(ini.toPath(), lines, StandardCharsets.UTF_8);
    }

    private SharedPreferences prefs() { return getSharedPreferences("dxroid", MODE_PRIVATE); }

    private boolean allFiles() {
        return Build.VERSION.SDK_INT < 30 || Environment.isExternalStorageManager();
    }

    private void requestAllFiles() {
        if (Build.VERSION.SDK_INT < 30) {
            requestPermissions(new String[]{"android.permission.READ_EXTERNAL_STORAGE", "android.permission.WRITE_EXTERNAL_STORAGE"}, 1);
            return;
        }
        try {
            startActivity(new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:" + getPackageName())));
        } catch (Exception e) {
            startActivity(new Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION));
        }
    }

    // Candidate roots: <volume>/DXRoid on every mounted volume, plus the app's own folder on each.
    private List<String> candidates() {
        List<String> out = new ArrayList<>();
        for (File d : getExternalFilesDirs(null)) {
            if (d == null) continue;
            String p = d.getAbsolutePath();
            int i = p.indexOf("/Android/data/");
            if (i > 0) out.add(p.substring(0, i) + "/DXRoid");
            out.add(p + "/game");
        }
        return out;
    }

    private void refresh() {
        boolean granted = allFiles();
        status.setVisibility(View.GONE);
        accessInfo.setText(granted ? "All files access is on \u2661 every folder is readable."
            : "All files access is off, so only the app's own folders are readable.");
        accessInfo.setTextColor(granted ? Kawaii.MINT : Kawaii.PEACH);
        access.setText(granted ? "Granted  \u2713" : "Grant All files access");
        access.setEnabled(!granted);
        list.removeAllViews();
        for (String c : candidates()) {
            View row = folderRow(c, new File(c, MARKER).isDirectory());
            list.addView(row, gap(10));
        }
    }

    private void start(String path) {
        if (path.isEmpty() || !new File(path, MARKER).isDirectory()) {
            say("No " + MARKER + " folder in: " + path + (allFiles() ? "" : " (grant All files access?)"));
            return;
        }
        String host = server.getText().toString().trim();
        String code = accessCode.getText().toString().trim();
        if (!code.isEmpty() && !code.matches("[0-9]{20}")) {
            say("Access code must be exactly 20 digits (or empty)");
            return;
        }
        String chip = keychip.getText().toString().trim().toUpperCase(Locale.ROOT);
        // Servers match the first 11 characters (segatools' short serial); AquaNet shows 15 as XXXX-XXXXXXXXXXX.
        if (!chip.isEmpty() && !chip.replace("-", "").matches("[A-Z0-9]{11,15}")) {
            say("Keychip must be 11-15 letters/digits, e.g. A69E-01A88888888 (or empty)");
            return;
        }
        // A fresh install hasn't loaded this folder's network settings into the form yet.
        boolean keepExisting = !prefs().contains("root") && host.isEmpty() && code.isEmpty() && chip.isEmpty();
        prefs().edit().putString("root", path).apply();
        try (FileOutputStream f = new FileOutputStream(new File(getFilesDir(), "data_root.txt"))) {
            f.write(path.getBytes("UTF-8"));
        } catch (Exception e) {
            say("Cannot save choice: " + e);
            return;
        }
        try {
            if (!keepExisting) writeNet(new File(path, NET_INI), host, code, chip);
        } catch (Exception e) {
            say("Cannot save " + NET_INI + ": " + e);
            return;
        }
        startActivity(new Intent(this, GameActivity.class));
        finish();
    }
}
