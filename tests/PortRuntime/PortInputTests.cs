// SPDX-License-Identifier: GPL-3.0-only
// Host self-checks for PortRuntime's standalone input latch, touch tracker, Select pulse and config.
// PortInputState cases are ported from src/native/tests/input_state_test.cpp (KanadeDX-Oniimai, GPL-3.0-only).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AMDaemonFake;
using PortRuntime;

namespace PortRuntime.Tests
{
    internal static class Program
    {
        private static int _checks;

        private static void Check(bool cond, string label)
        {
            _checks++;
            if (!cond)
                throw new Exception("FAIL: " + label);
        }

        private static int Main()
        {
            try
            {
                TestPortInputStateParity();
                TestTouchFrameTracker();
                TestSelectPulse();
                TestCabinet();
                TestPortConfig();
                TestPortFs();
                TestLoadWorkers();
                TestBundleLoader();
                TestPortXml();
                TestAllnetClient();
                Console.WriteLine("port_input: " + _checks + " checks passed");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }

        private static void TestBundleLoader()
        {
            var loaded = new Dictionary<string, string>();
            var opened = new List<string>(); // Unity refuses to open a bundle twice
            var ready = new HashSet<string>();
            Func<string, string> open = n => { opened.Add(n); return n == "bad.ab" ? null : n; };
            var loader = new BundleLoader<string, string>(new[] { "Map/A.ab", "b.ab", "bad.ab", "missing.ab", "part.ab", "prefab.ab", "z.ab" }, loaded,
                n => n == "missing.ab" ? null : open(n) ?? "bad", ready.Contains, r => r == "bad" ? null : r, open,
                n => n == "prefab.ab" ? new[] { "part.ab", "b.ab" } : new string[0]);

            Check(loader.Update(2) && opened.SequenceEqual(new[] { "Map/A.ab", "b.ab" }) && loaded.Count == 0, "bundles start in order, up to the slot limit");
            loader.Require("prefab");
            Check(opened.Count == 4 && loaded.Count == 3 && loaded["b"] == "b.ab" && loaded["part"] == "part.ab", "an early request loads dependencies, reusing a running load");
            loader.Require("unknown");
            loader.Require("prefab");
            Check(opened.Count == 4, "unknown and loaded bundles open nothing");
            ready.UnionWith(new[] { "Map/A.ab", "bad", "z.ab" });
            while (loader.Update(2)) { }
            Check(opened.Count == 6 && opened.Distinct().Count() == 6, "every bundle opens exactly once");
            Check(loaded["map/a"] == "Map/A.ab" && loaded["z"] == "z.ab" && loaded.Count == 5, "unreadable and missing bundles stay out of the table");
        }

        // 1:1 parity checks with src/native/tests/input_state_test.cpp.
        private static void TestCabinet()
        {
            // Worked examples in docs/landscape-subscreen.md (render pixels).
            foreach (var (width,height,edge,readerX) in new[] {
                (2560,1600,1600,240), (1920,1200,1200,180), (1920,1080,1080,258),
                (2400,1080,1080,498), (1600,1200,1000,150) })
            {
                var layout = new CabinetLayout(width,height,true);
                Check(Math.Abs(layout.Width*width-edge)<.01 && Math.Abs(layout.Height*height-edge)<.01,"landscape square size");
                Check(Math.Abs(width/2f-1040*layout.Scale-readerX)<.01 && layout.Scanner(readerX,height/2f),"landscape scanner center");
            }
            Check(!new CabinetLayout(1200,1200,true).Wide && new CabinetLayout(1201,1200,true).Wide,"square orientation boundary");
            foreach (var dims in new[] { (1600,2560), (1200,1920), (800,1280), (1080,2400), (1200,1600), (720,1280) })
            {
                int w = dims.Item1, h = dims.Item2;
                var p = new CabinetLayout(w,h,true);
                var l = new CabinetLayout(h,w,true);
                Check(!p.Wide && l.Wide && !new CabinetLayout(h,w,false).Wide, "orientation and unframed boot");
                Check(Math.Abs(l.Width*h-l.Height*w)<.01 && l.Height<=1, "square landscape camera");
                Check(2*1267*l.Scale <= h, "both landscape panels fit");
                Check(Math.Abs(p.Width*w*1920-p.Height*h*1080)<1, "portrait aspect");
                Check(p.Select(w/2,h/2+1000*p.Scale,true,.77f)==1, "sub screen shortcut");
                Check(l.Select(h/2,w*.96f,true,.77f)==0, "top of ring is not select");
                Check(p.Scanner(w/2,h/2+416*p.Scale) && !p.Scanner(w/2,h/2+600*p.Scale),"portrait reader bounds");
                Check(l.Scanner(h/2-1040*l.Scale,w/2) && !l.Scanner(h/2-800*l.Scale,w/2),"left reader clears playfield");
                Check(!p.Scanner(w/2-520*p.Scale,h/2+416*p.Scale) && !l.Scanner(h/2-1040*l.Scale,w/2-596*l.Scale),"select clears reader");
                for(int side=-1;side<=1;side+=2)
                {
                    int expected=side<0?1:2;
                    Check(p.Select(w/2+side*520*p.Scale,h/2+416*p.Scale,true,.77f)==expected,"portrait select");
                    Check(l.Select(h/2+side*1040*l.Scale,w/2-596*l.Scale,true,.77f)==expected,"landscape select");
                }
            }
        }

        private static void TestPortInputStateParity()
        {
            var s = new PortInputState();
            s.Submit(1, 1, 0, false, 100); s.Frame(100);
            Check(s.TakeTouch(0, 100) == 0, "disabled touch");
            Check(!s.Button(2, false, 100), "disabled button");

            s.Submit(1, 1, 0, true, 110); s.Frame(110);
            Check(s.TakeTouch(0, 110) == 1, "active touch");
            Check(s.Button(2, false, 110), "active button held");
            Check(s.Button(2, true, 110), "active button edge");
            Check(s.Button(2, true, 110), "repeated queries in a frame see same edge");

            s.Submit(1, 1, 0, true, 120); s.Frame(120);
            Check(s.Button(2, false, 120), "held next frame");
            Check(!s.Button(2, true, 120), "no rising edge next frame");
            Check(s.TakeTouch(0, 120) == 1, "held touch next frame");

            s.Submit(0, 0, 0, true, 130); s.Frame(130);
            Check(!s.Button(2, false, 130), "released button");
            Check(s.TakeTouch(0, 130) == 0, "released touch");

            s.Submit(0, 1, 0, true, 131); s.Frame(131);
            Check(s.Button(2, true, 131), "re-pressed edge");

            // A short complete pulse between game frames survives for exactly one frame.
            s.Submit(0, 0, 0, true, 140); s.Frame(140);
            s.Submit(1UL << 33, 128, 0, true, 141);
            s.Submit(0, 0, 0, true, 142);
            s.Frame(150);
            Check(s.Button(9, false, 150), "sub-frame pulse held");
            Check(s.Button(9, true, 150), "sub-frame pulse edge");
            Check(s.TakeTouch(0, 150) == (1UL << 33), "sub-frame pulse touch");
            s.Frame(160);
            Check(!s.Button(9, false, 160), "sub-frame pulse clears next frame");
            Check(s.TakeTouch(0, 160) == 0, "sub-frame pulse touch clears next frame");

            s.Submit((1UL << 34) - 1, 255, 0, true, 170); s.Frame(170);
            Check(s.TakeTouch(0, 170) == ((1UL << 34) - 1), "all 34 touch bits");
            for (int i = 2; i <= 9; i++) Check(s.Button(i, false, 170), "p1 ring button " + i);
            int[] otherIds = { 0, 1, 10, 11, 18, 19, -1, 20 };
            foreach (int id in otherIds) Check(!s.Button(id, false, 170), "other id " + id + " inactive");

            s.Submit(5, 129, 1, true, 180); s.Frame(180);
            Check(s.TakeTouch(0, 180) == 0, "p0 touch zero when p1 active");
            Check(s.TakeTouch(1, 180) == 5, "p1 touch active");
            Check(s.Button(11, false, 180), "p1 b1");
            Check(s.Button(18, false, 180), "p1 b8");
            Check(!s.Button(2, false, 180), "p0 b1 off");

            s.Submit(5, 129, 1, false, 181);
            Check(!s.Button(11, false, 181), "disarm clears button");
            Check(s.TakeTouch(1, 181) == 0, "disarm clears touch");

            s.Submit(~0UL, ~0u, 0, true, 200); s.Frame(200);
            Check(s.TakeTouch(0, 200) == ((1UL << 34) - 1), "touch bits above 33 masked");
            s.Frame(701);
            Check(!s.Active, "expires after >500ms");
            Check(!s.Button(2, false, 701), "expired button off");
            Check(s.TakeTouch(0, 701) == 0, "expired touch off");

            s.Submit(1, 1, 0, true, 800); s.Frame(800); s.Frame(1);
            Check(!s.Active, "clock backwards expires");

            s.Submit(0, 0, 0, true, 900); s.Frame(900);
            Check(s.Rising == 0, "idle rising zero");
            Check(s.TouchUpdate(0, false), "p0 touchUpdate active");
            Check(!s.TouchUpdate(1, false), "p1 touchUpdate inactive");
            s.Submit(0, 0, 0, false, 910);
            Check(s.TouchUpdate(0, false), "flush 1");
            Check(s.TouchUpdate(0, false), "flush 2");
            Check(s.TouchUpdate(0, false), "flush 3");
            Check(!s.TouchUpdate(0, false), "flush done");
            Check(s.TouchUpdate(0, true), "realUpdate passthrough");

            s.Submit(1, 0, 0, true, 920); Check(s.TouchUpdate(0, false), "p0 touchUpdate on");
            s.Submit(1, 0, 1, true, 930); Check(s.TouchUpdate(0, false), "p0 flush after player switch"); Check(s.TouchUpdate(1, false), "p1 touchUpdate on");
            Check(s.TakeTouch(1, 1500) == 0, "p1 expired");
            Check(s.TouchUpdate(1, false), "p1 flush 1");
            Check(s.TouchUpdate(1, false), "p1 flush 2");
            Check(s.TouchUpdate(1, false), "p1 flush 3");
            Check(!s.TouchUpdate(1, false), "p1 flush done");

            // Select bit (bit 8 = 256), isolated per player.
            s.Submit(0, 256, 0, true, 1600); s.Frame(1600);
            Check(s.Button(10, false, 1600), "p0 select held");
            Check(s.Button(10, true, 1600), "p0 select edge");
            Check(!s.Button(19, false, 1600), "p1 select off");
            s.Frame(1601);
            Check(s.Button(10, false, 1601), "p0 select still held");
            Check(!s.Button(10, true, 1601), "p0 select edge cleared");
            s.Submit(0, 0, 0, true, 1602); s.Frame(1602);
            Check(!s.Button(10, false, 1602), "p0 select released");
            s.Submit(0, 256, 1, true, 1603); s.Frame(1603);
            Check(s.Button(19, true, 1603), "p1 select edge");
            Check(!s.Button(10, false, 1603), "p0 select off on p1");
            s.Submit(0, 512, 1, true, 1604); s.Frame(1604);
            Check(!s.Button(20, false, 1604) && !s.Button(19, false, 1604), "bit 9 is TEST, not player bit");
            s.Submit(0, 256, 1, true, 1605); s.Submit(0, 0, 1, true, 1606); s.Frame(1607);
            Check(s.Button(19, true, 1607), "p1 select sub-frame pulse");
            s.Frame(1608);
            Check(!s.Button(19, false, 1608), "p1 select pulse cleared");

            // Cabinet TEST (bit 9 = 512) / SERVICE (bit 10 = 1024).
            for (int p = 0; p < 2; p++)
            {
                var cabinet = new PortInputState();
                for (int system = 0; system < 2; system++)
                {
                    uint mask = system == 0 ? 512u : 1024u;
                    cabinet.Submit(0, mask, p, true, 100); cabinet.Frame(100);
                    Check(cabinet.Button(system, false, 100), "sys held");
                    Check(cabinet.Button(system, true, 100), "sys edge");
                    Check(!cabinet.Button(1 - system, false, 100), "other sys off");
                    for (int id = 2; id <= 20; id++) Check(!cabinet.Button(id, false, 100), "non-sys off");
                    Check(!cabinet.Button(-1, false, 100), "negative id off");
                    cabinet.Submit(0, mask, p, true, 110); cabinet.Frame(110);
                    Check(cabinet.Button(system, false, 110), "sys held next");
                    Check(!cabinet.Button(system, true, 110), "sys edge cleared");
                    cabinet.Submit(0, 0, p, true, 111); cabinet.Frame(120);
                    Check(!cabinet.Button(system, false, 120) && !cabinet.Button(system, true, 120), "sys released");
                    cabinet.Submit(0, mask, p, true, 121); cabinet.Submit(0, 0, p, true, 122); cabinet.Frame(130);
                    Check(cabinet.Button(system, true, 130) && cabinet.Button(system, false, 130), "sys sub-frame pulse");
                    cabinet.Frame(140);
                    Check(!cabinet.Button(system, false, 140), "sys pulse cleared");
                }
                cabinet.Submit(1, 1793, p, true, 200); cabinet.Frame(200);
                Check(cabinet.Button(0, true, 200) && cabinet.Button(1, true, 200), "test+service together");
                Check(cabinet.Button(p == 0 ? 2 : 11, true, 200), "b1 with sys");
                Check(cabinet.Button(p == 0 ? 10 : 19, true, 200), "select with sys");
                cabinet.Submit(0, 1536, p, false, 201); cabinet.Frame(201);
                Check(!cabinet.Button(0, false, 201) && !cabinet.Button(1, true, 201), "disarm clears sys");
                cabinet.Submit(0, 1536, p, true, 300); cabinet.Frame(300);
                Check(!cabinet.Button(0, false, 801) && !cabinet.Button(1, true, 801), "stale sys expires");
                cabinet.Submit(0, 1536, p, true, 900); cabinet.Frame(900); cabinet.Reset();
                Check(!cabinet.Button(0, false, 900) && !cabinet.Button(1, true, 900), "reset clears sys");
                cabinet.Submit(0, 1u << 11, p, true, 1000); cabinet.Frame(1000);
                Check(cabinet.FrameButtons == 0, "no unspecified transport bits");
            }
        }

        private static void TestTouchFrameTracker()
        {
            var t = new TouchFrameTracker();
            ulong mask;
            bool sel;

            // 1. Sub-frame tap: finger starts and ends within one frame (seen only as Ended).
            t.BeginFrame();
            t.Feed(1, TouchSamplePhase.Ended, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == 1UL && !sel && t.TrackedCount == 0, "sub-frame Ended tap preserved for 1 frame");

            t.BeginFrame();
            t.EndFrame(out mask, out sel);
            Check(mask == 0 && !sel, "sub-frame tap clears next frame");

            // 2. Multi-frame hold releases immediately on Ended (zero 1-frame release lag for fast jacks).
            t.BeginFrame();
            t.Feed(10, TouchSamplePhase.Active, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == 1UL && t.TrackedCount == 1, "frame 1 hold emits A1");

            t.BeginFrame();
            t.Feed(10, TouchSamplePhase.Ended, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == 0 && t.TrackedCount == 0, "frame 2 Ended on same sensor releases immediately");

            // Frame 3 rapid re-tap produces clean 1 -> 0 -> 1 rising edge.
            t.BeginFrame();
            t.Feed(11, TouchSamplePhase.Active, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == 1UL, "frame 3 re-tap emits clean rising edge");

            // 3. Slide onto new sensor and end in same frame: old sensor releases, new sensor emits.
            t.BeginFrame();
            t.Feed(11, TouchSamplePhase.Ended, 1UL << 1, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 1) && t.TrackedCount == 0, "slide-end onto new sensor preserves new hit");

            // 4. Circular slide revisiting A1: Active A1 -> Active A2 -> Ended A1 emits A1 again.
            t.BeginFrame();
            t.Feed(20, TouchSamplePhase.Active, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 0), "circular slide frame 1 A1");

            t.BeginFrame();
            t.Feed(20, TouchSamplePhase.Active, 1UL << 1, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 1), "circular slide frame 2 A2");

            t.BeginFrame();
            t.Feed(20, TouchSamplePhase.Ended, 1UL << 0, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 0) && t.TrackedCount == 0, "circular slide frame 3 Ended back on A1 emits A1");

            // 5. Two fingers on same sensor: finger 1 ending does not drop finger 2's active hold.
            t.BeginFrame();
            t.Feed(1, TouchSamplePhase.Active, 1UL << 3, false);
            t.Feed(2, TouchSamplePhase.Active, 1UL << 3, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 3) && t.TrackedCount == 2, "two fingers active");

            t.BeginFrame();
            t.Feed(1, TouchSamplePhase.Ended, 1UL << 3, false);
            t.Feed(2, TouchSamplePhase.Active, 1UL << 3, false);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 3) && t.TrackedCount == 1, "remaining finger keeps sensor active");

            // 6. Canceled releases without emitting.
            t.BeginFrame();
            t.Feed(2, TouchSamplePhase.Canceled, 1UL << 3, true);
            t.EndFrame(out mask, out sel);
            Check(mask == 0 && !sel && t.TrackedCount == 0, "canceled emits nothing and clears finger");

            // 7. Missing Ended event (focus loss): unseen finger is pruned on EndFrame.
            t.BeginFrame();
            t.Feed(5, TouchSamplePhase.Active, 1UL << 4, true);
            t.EndFrame(out mask, out sel);
            Check(mask == (1UL << 4) && sel && t.TrackedCount == 1, "finger 5 active");

            t.BeginFrame();
            t.EndFrame(out mask, out sel);
            Check(mask == 0 && !sel && t.TrackedCount == 0, "unseen finger pruned");

            // 8. Select Ended semantics mirror touch Ended semantics.
            t.BeginFrame();
            t.Feed(6, TouchSamplePhase.Ended, 0, true);
            t.EndFrame(out mask, out sel);
            Check(sel, "sub-frame Ended select tap preserved");

            t.BeginFrame();
            t.Feed(7, TouchSamplePhase.Active, 0, true);
            t.EndFrame(out mask, out sel);
            Check(sel, "held select frame 1");

            t.BeginFrame();
            t.Feed(7, TouchSamplePhase.Ended, 0, true);
            t.EndFrame(out mask, out sel);
            Check(!sel, "held select releases immediately on Ended");

            // 9. Overflow beyond MaxFingers (>16) still emits without throwing, and high bits are masked.
            t.BeginFrame();
            for (int f = 0; f < 20; f++)
                t.Feed(100 + f, TouchSamplePhase.Active, (1UL << (f % 34)) | (1UL << 60), false);
            t.EndFrame(out mask, out sel);
            Check((mask & ~PortInputState.TouchMask) == 0, "high bits masked");
            Check((mask & (1UL << 19)) != 0, "overflow finger still contributes touch");
            Check(t.TrackedCount == TouchFrameTracker.MaxFingers, "tracked table capped at MaxFingers");
            t.Reset();
            Check(t.TrackedCount == 0, "reset clears tracker");
        }

        private static void TestSelectPulse()
        {
            var p = new SelectPulse();

            // 1-frame quick tap stretched to exactly 4 frames.
            Check(p.Step(true, 4), "pulse frame 1");
            Check(p.Step(false, 4), "pulse frame 2");
            Check(p.Step(false, 4), "pulse frame 3");
            Check(p.Step(false, 4), "pulse frame 4");
            Check(!p.Step(false, 4), "pulse releases on frame 5");

            // 6-frame physical hold releases immediately on frame 7 (zero tail lag).
            for (int f = 0; f < 6; f++)
                Check(p.Step(true, 4), "physical hold frame " + f);
            Check(!p.Step(false, 4), "physical hold releases immediately on lift");

            // minHoldFrames=1 passes raw state verbatim.
            Check(p.Step(true, 1), "minHold=1 on");
            Check(!p.Step(false, 1), "minHold=1 off immediately");

            // minHoldFrames=0 disables Select.
            Check(!p.Step(true, 0), "minHold=0 disabled");

            // Reset clears active pulse.
            Check(p.Step(true, 4), "pulse starts");
            p.Reset();
            Check(!p.Step(false, 4), "reset cancels remaining pulse");
        }

        private static void TestPortConfig()
        {
            // Defaults when file does not exist and no env vars set.
            var def = PortConfig.Load(null, k => null);
            Check(!def.InputTrace, "default InputTrace=false");
            Check(def.MirrorRingButtons, "default MirrorRingButtons=true");
            Check(def.SelectHoldFrames == 4, "default SelectHoldFrames=4");
            Check(Math.Abs(def.SelectViewportY - 0.77f) < 0.0001f, "default SelectViewportY=0.77");
            Check(def.StopgapLayout, "default StopgapLayout=true");
            Check(def.LoadMods, "default LoadMods=true");
            Check(def.HarmonyProbe, "default HarmonyProbe=true");
            Check(def.ModLogToUnity, "default ModLogToUnity=true");
            Check(def.TouchEvents, "default TouchEvents=true");
            Check(Math.Abs(def.TouchRadius - 0.02f) < 0.0001f, "default TouchRadius=0.02");
            var touchIni = PortConfig.Parse(new StringReader("TouchEvents = off\nTouchRadius = 0.035\n"));
            Check(!touchIni.TouchEvents, "parsed TouchEvents");
            Check(Math.Abs(touchIni.TouchRadius - 0.035f) < 0.0001f, "parsed TouchRadius");
            Check(PortConfig.Parse(new StringReader("TouchRadius = 5\n")).TouchRadius == 0.1f, "TouchRadius upper clamp");
            Check(PortConfig.Parse(new StringReader("TouchRadius = -1\n")).TouchRadius == 0.0f, "TouchRadius lower clamp");
            var touchEnv = PortConfig.Load(null, k => k == "MAIMAI_PORT_TOUCH_EVENTS" ? "0" : k == "MAIMAI_PORT_TOUCH_RADIUS" ? "0" : null);
            Check(!touchEnv.TouchEvents && touchEnv.TouchRadius == 0.0f, "env overrides TouchEvents/TouchRadius");

            // Parse INI syntax: sections, comments, whitespace, case-insensitivity.
            const string ini =
                "# comment\n" +
                "[Input]\n" +
                "  inputtrace = yes ; inline comment\n" +
                "MirrorRingButtons=0\n" +
                "SelectHoldFrames = 8\n" +
                "SelectViewportY = 0.82 # trailing\n" +
                "StopgapLayout = false\n" +
                "LoadMods = 0\n" +
                "HarmonyProbe = off\n" +
                "ModLogToUnity = no\n";
            var parsed = PortConfig.Parse(new StringReader(ini));
            Check(parsed.InputTrace, "parsed InputTrace");
            Check(!parsed.MirrorRingButtons, "parsed MirrorRingButtons");
            Check(parsed.SelectHoldFrames == 8, "parsed SelectHoldFrames");
            Check(Math.Abs(parsed.SelectViewportY - 0.82f) < 0.0001f, "parsed SelectViewportY");
            Check(!parsed.StopgapLayout, "parsed StopgapLayout");
            Check(!parsed.LoadMods, "parsed LoadMods");
            Check(!parsed.HarmonyProbe, "parsed HarmonyProbe");
            Check(!parsed.ModLogToUnity, "parsed ModLogToUnity");

            // Clamping and invalid values.
            const string clampIni =
                "SelectHoldFrames = 999\n" +
                "SelectViewportY = -0.5\n" +
                "InputTrace = notabool\n";
            var clamped = PortConfig.Parse(new StringReader(clampIni));
            Check(clamped.SelectHoldFrames == 60, "SelectHoldFrames upper clamp");
            Check(clamped.SelectViewportY == 0.0f, "SelectViewportY lower clamp");
            Check(!clamped.InputTrace, "invalid bool keeps default");

            // Real file load + environment variable overrides take precedence.
            string tmp = Path.Combine(Path.GetTempPath(), "port_cfg_test_" + Guid.NewGuid().ToString("N") + ".ini");
            try
            {
                File.WriteAllText(tmp, "InputTrace=0\nMirrorRingButtons=1\nSelectHoldFrames=3\nSelectViewportY=0.75\nStopgapLayout=1\nLoadMods=1\nHarmonyProbe=1\nModLogToUnity=1\n");
                var env = new Dictionary<string, string>
                {
                    { "MAIMAI_PORT_INPUT_TRACE", "1" },
                    { "MAIMAI_PORT_MIRROR_BUTTONS", "off" },
                    { "MAIMAI_PORT_SELECT_HOLD_FRAMES", "-10" },
                    { "MAIMAI_PORT_SELECT_VIEWPORT_Y", "1.5" },
                    { "MAIMAI_PORT_STOPGAP_LAYOUT", "no" },
                    { "MAIMAI_PORT_LOAD_MODS", "0" },
                    { "MAIMAI_PORT_HARMONY_PROBE", "false" },
                    { "MAIMAI_PORT_MOD_LOG", "off" }
                };
                var loaded = PortConfig.Load(tmp, k => env.ContainsKey(k) ? env[k] : null);
                Check(loaded.InputTrace, "env overrides InputTrace");
                Check(!loaded.MirrorRingButtons, "env overrides MirrorRingButtons");
                Check(loaded.SelectHoldFrames == 0, "env clamps negative SelectHoldFrames to 0");
                Check(loaded.SelectViewportY == 1.0f, "env clamps >1 SelectViewportY to 1");
                Check(!loaded.StopgapLayout, "env overrides StopgapLayout");
                Check(!loaded.LoadMods, "env overrides LoadMods");
                Check(!loaded.HarmonyProbe, "env overrides HarmonyProbe");
                Check(!loaded.ModLogToUnity, "env overrides ModLogToUnity");
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        // Case-insensitive data lookup (Android filesystems are case-sensitive, the game's paths assume Windows).
        private static void TestPortFs()
        {
            var root = Path.Combine(Path.GetTempPath(), "portfs-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "A000", "partner", "partner000001"));
            File.WriteAllText(Path.Combine(root, "A000", "partner", "partner000001", "Partner.xml"), "x");
            File.WriteAllText(Path.Combine(root, "A000", "partner", "PartnerSort.xml"), "x");
            try
            {
                Check(PortFs.DirectoryExists(Path.Combine(root, "A000", "Partner")), "dir case-insensitive");
                Check(!PortFs.DirectoryExists(Path.Combine(root, "A000", "Nope")), "missing dir");
                var files = PortFs.GetFiles(Path.Combine(root, "A000", "PARTNER"), "partner.xml", SearchOption.AllDirectories);
                Check(files.Length == 1 && files[0].EndsWith("Partner.xml"), "file pattern case-insensitive");
                Check(PortFs.GetFiles(Path.Combine(root, "A000", "partner"), "*.xml", SearchOption.TopDirectoryOnly).Length == 1, "wildcard top-only");
                Check(PortFs.Matches("music000008.acb", "music??????.acb") && !PortFs.Matches("a.xml.bak", "*.xml"), "pattern anchors");

                var dir = Path.Combine(root, "A000", "partner");
                var nested = Directory.CreateDirectory(Path.Combine(dir, "partner000002", "nested"));
                var duplicate = Path.Combine(nested.FullName, "Partner.xml");
                File.WriteAllText(duplicate, "x");
                File.WriteAllText(Path.Combine(nested.FullName, "extra.XmL"), "x");
                File.WriteAllText(Path.Combine(dir, "README"), "x");
                foreach (var depth in new[] { SearchOption.TopDirectoryOnly, SearchOption.AllDirectories })
                foreach (var pattern in new[] { "PARTNER.XML", "*.xml", "Partner*.x?l", "*", "*.missing" })
                {
                    var expected = Directory.GetFiles(dir, "*", depth)
                        .Where(f => PortFs.Matches(Path.GetFileName(f), pattern)).ToArray();
                    var actual = PortFs.GetFiles(dir, pattern, depth);
                    Check(actual.SequenceEqual(expected), "path spelling and order: " + depth + " " + pattern);
                }
                var both = PortFs.GetFiles(dir, "partner.xml", SearchOption.AllDirectories);
                Check(both.Length == 2 && both.Contains(duplicate), "same basename in different folders");
                System.Threading.Tasks.Parallel.For(0, 8, i =>
                {
                    if (!PortFs.GetFiles(dir, "partner.xml", SearchOption.AllDirectories).SequenceEqual(both))
                        throw new Exception("concurrent directory scan changed results");
                });
                File.Delete(duplicate);
                Check(PortFs.GetFiles(dir, "partner.xml", SearchOption.AllDirectories).SequenceEqual(both.Where(f => f != duplicate)), "reload after removal");
                try
                {
                    PortFs.GetFiles(Path.Combine(root, "absent"), "*.xml", SearchOption.AllDirectories);
                    throw new Exception("missing directory accepted");
                }
                catch (DirectoryNotFoundException) { }
            }
            finally { Directory.Delete(root, true); }
        }

        private static void TestLoadWorkers()
        {
            int active = 0, peak = 0;
            var completed = new int[16];
            using (var release = new ManualResetEventSlim())
            {
                var workers = Enumerable.Range(0, completed.Length).Select(i => PortLoad.CreateWorker(() =>
                {
                    lock (completed) peak = Math.Max(peak, ++active);
                    release.Wait();
                    lock (completed) { completed[i]++; active--; }
                })).ToArray();
                foreach (var worker in workers) worker.Start();
                bool filled = SpinWait.SpinUntil(() => Volatile.Read(ref active) >= 4, 5000);
                bool loading = PortLoad.IsLoading;
                release.Set();
                foreach (var worker in workers) Check(worker.Join(5000), "loader finished");
                Check(loading && !PortLoad.IsLoading, "loading cap ends with the last worker");
                Check(filled && peak == 4, "four concurrent readers");
                Check(completed.All(n => n == 1), "every loader ran exactly once");
            }
        }

        // Cached serializer must be reused per type and still deserialize every file correctly.
        private static void TestPortXml()
        {
            var a = PortXml.Serializer(typeof(XmlRow));
            Check(ReferenceEquals(a, PortXml.Serializer(typeof(XmlRow))), "serializer cached per type");
            Check(!ReferenceEquals(a, PortXml.Serializer(typeof(Wrap))), "distinct types distinct serializers");
            System.Xml.Serialization.XmlSerializer other = null;
            var t = new System.Threading.Thread(() => other = PortXml.Serializer(typeof(XmlRow)));
            t.Start(); t.Join();
            Check(other != null && !ReferenceEquals(a, other), "per-thread cache");
            for (int i = 0; i < 3; i++)
            {
                var row = (XmlRow)a.Deserialize(new StringReader("<XmlRow><id>" + i + "</id><name>n" + i + "</name></XmlRow>"));
                Check(row.id == i && row.name == "n" + i, "reused serializer deserializes file " + i);
            }
            TestPortCache();
        }

        // A boot with a valid index replays searches and reads copies; signature changes and reloads use the card.
        private static void TestPortCache()
        {
            var root = Path.Combine(Path.GetTempPath(), "portcache-" + Guid.NewGuid().ToString("N"));
            var sa = Path.Combine(root, "Sinmai_Data", "StreamingAssets");
            var music = Path.Combine(sa, "A000", "music");
            var cache = Path.Combine(root, "cache");
            var warnings = new List<string>();
            Action<string> warn = warnings.Add;
            Func<string[]> search = () => PortFs.GetFiles(music, "Music.xml", SearchOption.AllDirectories);
            Action finishLoad = () =>
            {
                var w = PortLoad.CreateWorker(() => { });
                w.Start();
                Check(w.Join(5000), "cache worker finished");
            };
            try
            {
                foreach (var id in new[] { "m2", "m1" })
                {
                    Directory.CreateDirectory(Path.Combine(music, id));
                    File.WriteAllText(Path.Combine(music, id, "Music.xml"), "<a>" + id + "</a>");
                }
                var musicTime = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc); // NTFS updates parent times lazily
                Action pin = () =>
                {
                    Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(music), musicTime);
                    Directory.SetLastWriteTimeUtc(music, musicTime);
                };
                pin();
                // First boot records results and copies files.
                PortCache.Start(root, cache, sa, "build1", warn);
                var first = search();
                Check(PortFs.DirectoryExists(music) && LoadText(first[0]) == Path.GetFileName(Path.GetDirectoryName(first[0])), "first boot reads the card");
                finishLoad();
                Check(File.Exists(Path.Combine(cache, "index.txt")) && warnings.Count == 0, "index saved after the last worker");
                var copy = Path.Combine(cache, "files", first[0].Substring(root.Length + 1));
                Check(File.Exists(copy), "copy keeps the relative path");

                // Deep edits are not checked on a valid index: the second boot replays both.
                File.WriteAllText(copy, "<a>cached</a>");
                Directory.CreateDirectory(Path.Combine(music, "m3"));
                File.WriteAllText(Path.Combine(music, "m3", "Music.xml"), "<a>m3</a>");
                pin(); // as if the file system kept the parent times
                PortCache.Start(root, cache, sa, "build1", warn);
                Check(search().SequenceEqual(first) && LoadText(first[0]) == "cached", "valid index replays results and copies");
                var mutated = search();
                mutated[0] = "x";
                Check(search()[0] == first[0], "callers get their own array");
                finishLoad();
                Check(search().Length == 3 && LoadText(first[0]) != "cached", "reload after the first load reads the card");

                // A changed second level entry (A000/music) rebuilds everything.
                pin();
                Directory.SetLastWriteTimeUtc(music, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                PortCache.Start(root, cache, sa, "build1", warn);
                Check(search().Length == 3 && LoadText(first[0]) != "cached", "signature change discards the cache");
                bool threw = false;
                try { PortFs.GetFiles(Path.Combine(sa, "absent"), "*.xml", SearchOption.AllDirectories); }
                catch (DirectoryNotFoundException) { threw = true; }
                Check(threw, "missing directory still throws with the cache on");
                finishLoad();
                PortCache.Start(root, cache, sa, "build1", warn);
                Check(search().Length == 3, "rebuilt index has the new results");
                finishLoad();
                File.WriteAllText(copy, "<a>cached</a>");
                PortCache.Start(root, cache, sa, "build2", warn);
                Check(LoadText(first[0]) != "cached", "new build discards the cache");
                finishLoad();
                var index = Path.Combine(cache, "index.txt");
                File.WriteAllLines(index, new[] { File.ReadLines(index).First(), "F\ta\tb\t1\tnope" });
                File.WriteAllText(copy, "<a>cached</a>");
                var stale = cache + ".old.1";
                Directory.CreateDirectory(stale);
                File.WriteAllText(Path.Combine(stale, "x"), "");
                PortCache.Start(root, cache, sa, "build2", warn);
                Check(LoadText(first[0]) != "cached" && warnings.Count == 0, "damaged index rebuilds the cache");
                finishLoad();
                Check(SpinWait.SpinUntil(() => !Directory.Exists(stale), 5000), "unfinished old caches are deleted");

                // Chart results, found or missing, stay known across boots until the signature changes.
                var chart = Path.Combine(music, "m1", "m1_00.ma2");
                var added = Path.Combine(music, "m1", "m1_01.ma2");
                File.WriteAllText(chart, "");
                Check(PortFs.ChartExists(chart) && !PortFs.ChartExists(added), "charts are checked on the card first");
                File.WriteAllText(added, "");
                PortCache.Start(root, cache, sa, "build2", warn);
                finishLoad();
                File.Delete(chart);
                PortCache.Start(root, cache, sa, "build2", warn);
                Check(PortFs.ChartExists(chart) && !PortFs.ChartExists(added), "known charts skip the card on later boots");
                finishLoad();
                PortCache.Start(root, cache, sa, "build3", warn);
                Check(!PortFs.ChartExists(chart) && PortFs.ChartExists(added) && warnings.Count == 0, "signature change forgets charts");
                finishLoad();

                // Unusable cache storage turns the cache off with one warning; loading continues from the card.
                File.WriteAllText(Path.Combine(root, "blocker"), "");
                PortCache.Start(root, Path.Combine(root, "blocker", "x"), sa, "build1", warn);
                Check(search().Length == 3 && LoadText(first[0]) != "cached" && warnings.Count == 1, "cache failure falls back to the card");
            }
            finally
            {
                PortCache.Finish();
                PortCache.CloseCharts();
                try { Directory.Delete(root, true); } catch (Exception) { } // the old cache may still be deleting
            }
        }

        private static string LoadText(string file)
        {
            var d = new System.Xml.XmlDocument();
            PortXml.Load(d, file);
            return d.DocumentElement.InnerText;
        }
        // ALL.Net PowerOn client in the AMDaemon fake: URL/serial forms, request encoding, reply parsing.
        private static void TestAllnetClient()
        {
            Check(AllnetClient.PowerOnUrl("192.168.1.90") == "http://192.168.1.90/sys/servlet/PowerOn", "bare host");
            Check(AllnetClient.PowerOnUrl("aquadx.example:8080/") == "http://aquadx.example:8080/sys/servlet/PowerOn", "host:port");
            Check(AllnetClient.PowerOnUrl("https://x.example") == "https://x.example/sys/servlet/PowerOn", "scheme kept");
            Check(AllnetClient.PowerOnUrl("http://x.example/custom/PowerOn") == "http://x.example/custom/PowerOn", "full URL kept");
            Check(AllnetClient.ShortSerial("A69E-01A88888888") == "A69E01A8888", "short serial");

            var kv = System.Text.Encoding.UTF8.GetString(AllnetClient.Unzlib(Convert.FromBase64String(AllnetClient.RequestBody("A69E01A8888", 7))));
            Check(kv.StartsWith("game_id=SDEZ&ver=1.65&serial=A69E01A8888&", StringComparison.Ordinal) && kv.EndsWith("&token=7", StringComparison.Ordinal), "request round-trips through zlib/base64");
            // Real AquaDX shape: deflate stream must have a valid zlib header (Java's Inflater checks it).
            var z = AllnetClient.Zlib(new byte[] { 1, 2, 3 });
            Check(z[0] == 0x78 && (z[0] * 256 + z[1]) % 31 == 0, "zlib header valid");

            var aqua = "stat=1&name=&place_id=123&region0=1&region_name0=W&region_name1=X&region_name2=Y&region_name3=Z&country=JPN&nickname=AquaDX&uri=http://192.168.1.90/g/SDEZ/1.65/&host=192.168.1.90&allnet_id=456&res_ver=3&token=1\n";
            var r = AllnetClient.ParseResponse(System.Text.Encoding.UTF8.GetBytes(aqua));
            Check(r != null && r.Uri == "http://192.168.1.90/g/SDEZ/1.65/" && r.Host == "192.168.1.90", "AquaDX reply: uri/host");
            Check(r.PlaceId == 0x123 && r.Region0 == 1 && r.RegionNames[0] == "W" && r.Nickname == "AquaDX" && r.Country == "JPN", "AquaDX reply: shop fields");
            var wrapped = System.Text.Encoding.ASCII.GetBytes(Convert.ToBase64String(AllnetClient.Zlib(System.Text.Encoding.UTF8.GetBytes("stat=1&uri=http://h:81/g/SDEZ/1.65/&name=A%20B"))));
            var w = AllnetClient.ParseResponse(wrapped);
            Check(w != null && w.Host == "h" && w.Name == "A B", "DFI-wrapped reply, host from uri, url-decoded name");
            Check(AllnetClient.ParseResponse(System.Text.Encoding.UTF8.GetBytes("stat=0&uri=http://h/")) == null, "stat!=1 refused");
            Check(AllnetClient.ParseResponse(System.Text.Encoding.UTF8.GetBytes("stat=1&uri=")) == null, "empty uri refused");
            Check(AllnetClient.ParseResponse(System.Text.Encoding.UTF8.GetBytes("<html>")) == null, "garbage refused");

            // AimeDB: access code BCD, lookup packet layout (AquaDX AimeDbClient.createReqLookupV2), AES round trip, reply.
            var bcd = AllnetClient.AccessCodeBytes("0123-4567-8901-2345-6789");
            Check(bcd != null && bcd[0] == 0x01 && bcd[1] == 0x23 && bcd[9] == 0x89, "access code -> BCD");
            Check(AllnetClient.AccessCodeBytes("123") == null && AllnetClient.AccessCodeBytes("0123456789012345678x") == null, "bad access codes rejected");
            var pkt = AllnetClient.AimePacket(0x0f, "A69E01A8888", 291, bcd);
            Check(pkt.Length == 48 && pkt[0] == 0x3e && pkt[1] == 0xa1 && pkt[4] == 0x0f && pkt[6] == 48, "lookup header");
            Check(System.Text.Encoding.ASCII.GetString(pkt, 0x0a, 4) == "SDEZ" && pkt[0x10] == 0x23 && pkt[0x11] == 0x01, "game id + store id LE");
            Check(System.Text.Encoding.ASCII.GetString(pkt, 0x14, 11) == "A69E01A8888" && pkt[0x20] == 0x01 && pkt[0x29] == 0x89, "keychip + access code");
            var enc = AllnetClient.Aes(pkt, true);
            Check(enc.Length == 48 && enc[0] != 0x3e && Convert.ToBase64String(AllnetClient.Aes(enc, false)) == Convert.ToBase64String(pkt), "AES-ECB round trip");
            var reply = new byte[0x130];
            reply[0] = 0x3e; reply[1] = 0xa1; reply[4] = 0x10; reply[8] = 1;
            BitConverter.GetBytes(743615757).CopyTo(reply, 0x20); // little-endian on every host this runs on
            Check(AllnetClient.AimeIdFromReply(reply) == 743615757, "lookup reply -> aime id");
            reply[0x20] = 0xff; reply[0x21] = 0xff; reply[0x22] = 0xff; reply[0x23] = 0xff;
            Check(AllnetClient.AimeIdFromReply(reply) == -1, "unregistered card (-1) -> none");

            var ini = Path.Combine(Path.GetTempPath(), "dxroid-net-" + Guid.NewGuid().ToString("N") + ".ini");
            try
            {
                File.WriteAllText(ini, "[allnet]\nServer = 192.168.1.90 ; local AquaDX\n# Keychip=ignored\nKeychip=A69E-01A12345678\nAccessCode=01234567890123456789\n");
                string server, keychip, code;
                AllnetClient.ReadConfig(ini, out server, out keychip, out code);
                Check(server == "192.168.1.90" && keychip == "A69E-01A12345678" && code == "01234567890123456789", "network.ini parsed");
                AllnetClient.ReadConfig(ini + ".missing", out server, out keychip);
                Check(server == null && keychip == null, "missing network.ini = offline");
            }
            finally { File.Delete(ini); }
        }
    }

#pragma warning disable 0649
    public class XmlRow { public int id; public string name; }
    public class Wrap { public int v; }
#pragma warning restore 0649
}
