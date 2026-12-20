// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Runtime.InteropServices;

namespace PortRuntime
{
    /// <summary>
    /// Link to the Java overlay menu through libdxroid.so: menu button presses in (PortInputState bits),
    /// frame times and the live sensor mask out. Without the library (desktop, host tests) it is a no-op.
    /// </summary>
    public static class PortOverlay
    {
        [DllImport("dxroid")] private static extern uint dxroid_buttons();
        [DllImport("dxroid")] private static extern void dxroid_frame(float ms);
        [DllImport("dxroid")] private static extern void dxroid_touch(ulong mask);
        [DllImport("dxroid")] private static extern int dxroid_set_sensors(float[] xy, int[] counts, int[] bits, int n, float radius, float w, float h);
        [DllImport("dxroid")] private static extern ulong dxroid_take_touch();
        [DllImport("dxroid")] private static extern int dxroid_touch_mode(int ini);
        [DllImport("dxroid")] private static extern int dxroid_touch_radius(int iniMilli);

        /// <summary>Finger radius (fraction of the panel width). Starts from port.ini; the menu slider changes it live.</summary>
        public static float TouchRadius(float ini)
        {
            if (_off) return ini;
            try { return dxroid_touch_radius((int)Math.Round(ini * 1000f)) / 1000f; }
            catch (Exception) { _off = true; TouchReady = false; return ini; }
        }

        /// <summary>Event touch on? Starts from port.ini's TouchEvents; the overlay menu can flip it live.</summary>
        public static bool TouchEvents(bool ini)
        {
            if (_off) return ini;
            try { return dxroid_touch_mode(ini ? 1 : 0) != 0; }
            catch (Exception) { _off = true; TouchReady = false; return ini; }
        }

        private static bool _off;

        /// <summary>True once sensor polygons are in libdxroid, so TakeTouch has event-driven data.</summary>
        public static bool TouchReady { get; private set; }

        /// <summary>Hands the sensor polygons (Unity screen pixels) to the native hit test; n = 0 turns it off.</summary>
        public static void SetSensors(float[] xy, int[] counts, int[] bits, int n, float radius, float w, float h)
        {
            if (_off) return;
            try { TouchReady = dxroid_set_sensors(xy, counts, bits, n, radius, w, h) != 0 && n > 0; }
            catch (Exception) { _off = true; TouchReady = false; }
        }

        /// <summary>Sensors under a finger now, plus every sensor any touch sample crossed since the last call.</summary>
        public static ulong TakeTouch()
        {
            if (_off) return 0;
            try { return dxroid_take_touch(); }
            catch (Exception) { _off = true; TouchReady = false; return 0; }
        }

        [DllImport("dxroid")] private static extern int dxroid_gfx();

        private static int _gfx;

        /// <summary>Applies the menu's graphics settings (fps cap, MSAA, resolution) when they change. Game thread.</summary>
        public static void ApplyGraphics()
        {
            if (_off) return;
            int g;
            try { g = dxroid_gfx(); }
            catch (Exception) { _off = true; return; }
            if (g == 0) return; // menu hasn't reported yet; keep the game's own settings
            // Override only the effective cap, so the latest menu choice returns when loading ends.
            if (PortLoad.IsLoading && ((g & 0xff) == 0 || (g & 0xff) > 30))
                g = (g & ~0xff) | 30;
            if (g == _gfx) return;
            _gfx = g;
            int fps = g & 0xff, msaa = (g >> 8) & 0xff, pct = (g >> 16) & 0xff;
            // The game's only quality level waits for vsync, which ignores targetFrameRate: drop vsync to cap.
            UnityEngine.QualitySettings.vSyncCount = fps > 0 ? 0 : 1;
            UnityEngine.Application.targetFrameRate = fps > 0 ? fps : -1;
            UnityEngine.QualitySettings.antiAliasing = msaa;
            var d = UnityEngine.Display.main;
            int w = d != null ? d.systemWidth * pct / 100 : 0, h = d != null ? d.systemHeight * pct / 100 : 0;
            if (pct >= 25 && pct <= 100 && w > 0 && (w != UnityEngine.Screen.width || h != UnityEngine.Screen.height))
                UnityEngine.Screen.SetResolution(w, h, true); // touch sensors and the 1P layout re-bake on the size change
            UnityEngine.Debug.Log("[PortOverlay] graphics: fps cap " + (fps > 0 ? fps.ToString() : "vsync") + ", MSAA " + msaa + "x, resolution " + pct + "%");
        }

        public static uint Buttons()
        {
            if (_off) return 0;
            try { return dxroid_buttons(); }
            catch (Exception) { _off = true; return 0; } // DllNotFound / EntryPointNotFound: no menu in this build
        }

        public static void Frame(float ms, ulong touch)
        {
            if (_off) return;
            try { dxroid_frame(ms); dxroid_touch(touch); }
            catch (Exception) { _off = true; }
        }
    }
}
