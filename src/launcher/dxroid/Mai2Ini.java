// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.util.Arrays;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** The game reads the first exact, case-sensitive section and key. */
final class Mai2Ini {
    private final Path file;
    private final byte[] original;
    private final String before, debug, after, newline;

    Mai2Ini(Path file) throws IOException {
        this.file = file;
        if (!Files.isRegularFile(file)) throw new IOException("Missing mai2.ini in " + file.getParent());
        if (Files.size(file) > 1024 * 1024) throw new IOException("mai2.ini is too large");
        original = Files.readAllBytes(file);
        String text = StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(original)).toString();
        if (text.indexOf('\0') >= 0) throw new IOException("Expected a UTF-8 mai2.ini");
        newline = text.contains("\r\n") ? "\r\n" : text.contains("\r") ? "\r" : "\n";
        Matcher sections = Pattern.compile("(?m)^\\[(\\w+)\\]").matcher(text);
        sections.region(text.startsWith("\ufeff") ? 1 : 0, text.length());
        int start = text.length(), end = start;
        while (sections.find()) {
            if (sections.group(1).equals("Debug")) {
                start = sections.start();
                if (sections.find()) end = sections.start();
                break;
            }
        }
        before = text.substring(0, start);
        debug = text.substring(start, end);
        after = text.substring(end);
    }

    private static Matcher key(String section, String name) {
        return Pattern.compile("(?m)^" + name + "[ \\t]*=[ \\t]*(\\S+)").matcher(section);
    }

    int get(String name) {
        Matcher m = key(debug, name);
        if (m.find()) {
            try { return Integer.parseInt(m.group(1)); }
            catch (NumberFormatException ignored) { } // The game's default is zero.
        }
        return 0;
    }

    private String lineEnd(String s) {
        return s.isEmpty() || s.endsWith("\n") || s.endsWith("\r") ? "" : newline;
    }

    private String put(String section, String name, int value) {
        int old = get(name);
        if (old == value || (value == 1 && old != 0 && !name.equals("MaxTrack"))) return section;
        Matcher m = key(section, name);
        if (m.find()) return section.substring(0, m.start(1)) + value + section.substring(m.end(1));
        if (section.isEmpty()) section = lineEnd(before) + "[Debug]";
        return section + lineEnd(section) + name + "=" + value + newline;
    }

    void save(int tracks, boolean allOpen, boolean autoPlay, boolean debugDisp) throws IOException {
        String out = put(debug, "MaxTrack", tracks);
        out = put(out, "AllOpen", allOpen ? 1 : 0);
        out = put(out, "AutoPlay", autoPlay ? 1 : 0);
        out = put(out, "DebugDisp", debugDisp ? 1 : 0);
        if (out.equals(debug)) return;

        Path tmp = Files.createTempFile(file.getParent(), "mai2-", ".tmp");
        try {
            Files.write(tmp, (before + out + after).getBytes(StandardCharsets.UTF_8));
            if (!Arrays.equals(original, Files.readAllBytes(file)))
                throw new IOException("mai2.ini changed. Reopen settings and try again.");
            Files.move(tmp, file, StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING);
        } finally {
            Files.deleteIfExists(tmp);
        }
    }
}
