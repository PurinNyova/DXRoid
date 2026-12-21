// SPDX-License-Identifier: GPL-3.0-only
package dxroid;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;

public class Mai2IniTest {
    public static void main(String[] args) throws IOException {
        Path file = Files.createTempFile(Paths.get("work"), "settings-", ".ini");
        try {
            String input = "\ufeff[Debug]\r\nMaxTrack = 6 ; keep\r\nMaxTrack=3\r\nAllOpen=1\r\n"
                + "[AM]\r\nMaxTrack=4\r\n; \u97f3\r\n[Debug]\r\nAutoPlay=1";
            byte[] bytes = input.getBytes(StandardCharsets.UTF_8);
            Files.write(file, bytes);
            Mai2Ini ini = new Mai2Ini(file);
            assert ini.get("MaxTrack") == 6 && ini.get("AutoPlay") == 0;
            ini.save(6, true, false, false);
            assert Arrays.equals(bytes, Files.readAllBytes(file));
            ini.save(0, false, true, true);
            String expected = input.replace("6 ;", "0 ;").replace("AllOpen=1", "AllOpen=0\r\nAutoPlay=1\r\nDebugDisp=1");
            assert Arrays.equals(expected.getBytes(StandardCharsets.UTF_8), Files.readAllBytes(file));

            Files.write(file, "[AM]\nTarget=0".getBytes(StandardCharsets.UTF_8));
            try {
                ini.save(2, true, false, false);
                throw new AssertionError("Overwrote a concurrent edit");
            } catch (IOException expectedConflict) {
                assert expectedConflict.getMessage().contains("changed");
            }
            new Mai2Ini(file).save(1, false, false, true);
            assert new String(Files.readAllBytes(file), StandardCharsets.UTF_8)
                .equals("[AM]\nTarget=0\n[Debug]\nMaxTrack=1\nDebugDisp=1\n");
            assert new Mai2Ini(file).get("DebugDisp") == 1;

            String custom = "[debug]\nMaxTrack=3\n[Debug]\nMaxTrack=12\nAllOpen=2\nAutoPlay=bad";
            Files.write(file, custom.getBytes(StandardCharsets.UTF_8));
            ini = new Mai2Ini(file);
            assert ini.get("MaxTrack") == 12 && ini.get("AutoPlay") == 0;
            ini.save(12, true, true, false);
            assert new String(Files.readAllBytes(file), StandardCharsets.UTF_8).equals(custom.replace("bad", "1"));

            Files.write(file, new byte[]{(byte) 0xff});
            try {
                new Mai2Ini(file);
                throw new AssertionError("Accepted invalid UTF-8");
            } catch (java.nio.charset.CharacterCodingException expectedEncodingError) {
                assert Files.size(file) == 1;
            }
        } finally {
            Files.deleteIfExists(file);
        }
    }
}
