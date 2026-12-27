// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using DB;
using Manager;
using UnityEngine;

namespace PortRuntime
{
    /// <summary>
    /// Android touch -> the game's own dummy touch panel (MouseTouchPanel sensor polygons, mai2.ini DummyTouchPanel=1)
    /// and the 8 ring buttons, plus a thread-safe sub-frame latch for external input sources.
    /// Also optionally applies the stopgap 1P monitor camera layout until AquaMai handles monitor layout.
    /// </summary>
    public static class PortInput
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        private static readonly long StartTicks = Stopwatch.GetTimestamp();
        private static readonly object ExternalLock = new object();
        private static readonly PortInputState External = new PortInputState();
        private static readonly TouchFrameTracker TouchTracker = new TouchFrameTracker();
        private static readonly TouchFrameTracker SecondSelect = new TouchFrameTracker();
        private static readonly SelectPulse SelectHold = new SelectPulse();
        private static readonly SelectPulse SelectHold2 = new SelectPulse();
        private static CabinetLayout _layout;
        private static bool _framed, _select2, _eventTouch;
        private static KeyCode _selectKey2;

        private static int _frame = -1;
        private static ulong _touch;
        private static uint _buttons;
        private static bool _select;
        private static uint _system; // PortInputState.TestBit | ServiceBit, from the overlay menu
        private static KeyCode[] _buttonKeys;
        private static KeyCode _selectKey;
        private static KeyCode _testKey;
        private static KeyCode _serviceKey;
        private static Camera _layoutCam;
        private static int _layoutWidth;
        private static int _layoutHeight;
        private static FieldInfo _buttonListField;
        private static MethodInfo _meshAwakeMethod;
        private static ulong _lastTouch;
        private static bool _lastSelect;
        private static int _traced;

        /// <summary>
        /// Thread-safe sub-frame input submission (e.g. from native Android MotionEvent or USB controller bridges).
        /// Latches rising touch/button pulses so inputs shorter than a Unity frame are not dropped.
        /// </summary>
        public static void SubmitExternal(ulong touch, uint buttons, int player, bool active)
        {
            ulong nowMs = NowMs();
            lock (ExternalLock)
                External.Submit(touch, buttons, player, active, nowMs);
        }

        public static void ResetExternal()
        {
            lock (ExternalLock)
                External.Reset();
        }

        // Patched in before InputManager.UpdateTouchPanel() in GameMain.Update; dummy-panel mode logs TpNow and clears it.
        public static void Update()
        {
            PortBoot.Update();
            Sample();
            if (PortConfig.Current.StopgapLayout) Cabinet.Frame();
            PortOverlay.Frame(Time.unscaledDeltaTime * 1000f, _touch);
            PortOverlay.ApplyGraphics();
            PortMods.Init(); // one-shot: boots the MelonLoader mod stack (AquaMai) if deployed
            var tp = InputManager.TpNow;
            if (tp != null && tp.Length > 0)
                tp[0] |= _touch;

            if (_select && PortConfig.Current.InputTrace && _traced < 40)
            {
                _traced++;
                var op = MAI2.Util.Singleton<OperationManager>.Instance;
                if (op != null)
                {
                    UnityEngine.Debug.Log("[PortInput] gate selDown=" + InputManager.GetButtonDown(0, InputManager.ButtonSetting.Select)
                        + " anyDown=" + InputManager.IsButtonDown() + " coinOk=" + op.IsCoinAcceptable() + " loginOff=" + op.IsLoginDisable()
                        + " closed=" + op.IsClosed() + " reboot=" + op.IsRebootNeeded());
                }
            }
        }

        // Replaces the body of DebugInput.GetKey (a release stub returning false); JvsSwitch.Execute polls each
        // button's substitute key there. A1..A8 double as buttons 1..8 when MirrorRingButtons=1 (default).
        public static bool GetKey(KeyCode key)
        {
            Sample();
            if (_buttonKeys == null) return false;
            if (key == _selectKey) return _select;
            if (key == _selectKey2) return _select2;
            if (key == _testKey) return (_system & PortInputState.TestBit) != 0;
            if (key == _serviceKey) return (_system & PortInputState.ServiceBit) != 0;
            for (int i = 0; i < 8; i++)
                if (_buttonKeys[i] == key) return ((_buttons >> i) & 1u) != 0;
            return false;
        }

        // Patched onto the "two frames ago" reads in the game's on/off/on chatter filters (GameInputLog, JvsSwitch), which
        // would eat fast re-taps. libdxroid already filters event touch and knows real new contacts from noise.
        public static bool Chatter(bool old)
        {
            return old && !_eventTouch;
        }

        private static void Sample()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            _eventTouch = false;

            var cfg = PortConfig.Current;

            ulong extTouch;
            uint extButtons;
            ulong nowMs = NowMs();
            lock (ExternalLock)
            {
                External.Frame(nowMs);
                extTouch = External.TakeTouch(0, nowMs);
                extButtons = External.Active && External.FramePlayer == 0 ? External.FrameButtons : 0u;
            }
            extButtons |= PortOverlay.Buttons();
            _system = extButtons & (PortInputState.TestBit | PortInputState.ServiceBit);
            EnsureKeyMap(); // before the panel check: Test/Service must work on screens without a touch panel

            var panels = InputManager.MouseTouchPanel;
            var panel = panels != null && panels.Length > 0 ? panels[0] : null;
            if (panel == null)
            {
                // MouseTouchPanel.Start has not registered yet (or scene is unloading).
                if (PortOverlay.TouchReady) PortOverlay.TakeTouch(); // drop touches made with no panel on screen
                TouchTracker.Reset();
                SecondSelect.Reset();
                SelectHold.Reset();
                SelectHold2.Reset();
                _select2 = false;
                _touch = extTouch & PortInputState.TouchMask;
                _buttons = extButtons & PortInputState.RingButtonMask;
                _select = (extButtons & PortInputState.SelectBit) != 0;
                return;
            }

            if (cfg.StopgapLayout)
                EnsureLayout();
            bool touchEvents = PortOverlay.TouchEvents(cfg.TouchEvents);
            EnsureSensors(panel, PortOverlay.TouchRadius(cfg.TouchRadius)); // always, so the menu can switch event touch on live

            var cam = Camera.main;
            bool allowSelectZone = cfg.SelectHoldFrames > 0 && cam != null;

            TouchTracker.BeginFrame();
            SecondSelect.BeginFrame();
            int touchCount = Input.touchCount;
            for (int i = 0; i < touchCount; i++)
            {
                var t = Input.GetTouch(i);
                var phase = ToSamplePhase(t.phase);
                ulong hitTouch = 0;
                int select = 0;

                if (phase != TouchSamplePhase.Canceled)
                {
                    InputManager.TouchPanelArea area;
                    if (cfg.StopgapLayout && _framed && Cabinet.ScannerVisible && _layout.Scanner(t.position.x, t.position.y))
                    {
                        if (t.phase == TouchPhase.Began) PortOverlay.TapCard();
                    }
                    else if (panel.IsInside(t.position, out area) && area < InputManager.TouchPanelArea.Blank)
                    {
                        int bit = (int)area;
                        if (bit >= 0 && bit < 34)
                            hitTouch = 1UL << bit;
                    }
                    // The original upper-screen shortcut remains available in portrait.
                    else if (allowSelectZone)
                    {
                        select = cfg.StopgapLayout ? _layout.Select(t.position.x, t.position.y, _framed, cfg.SelectViewportY)
                            : cam.ScreenToViewportPoint(t.position).y > cfg.SelectViewportY ? 1 : 0;
                    }
                }

                TouchTracker.Feed(t.fingerId, phase, hitTouch, select == 1);
                if (select == 2) SecondSelect.Feed(t.fingerId, phase, 0, true);
            }

            ulong touchMask;
            bool rawSelect;
            TouchTracker.EndFrame(out touchMask, out rawSelect);
            SecondSelect.EndFrame(out _, out bool raw2);
            // Event-driven sensors: every Android sample between frames, with a finger radius (libdxroid).
            // Unity's per-frame points above still drive the Select zone.
            if (PortOverlay.TouchReady)
            {
                ulong ev = PortOverlay.TakeTouch(); // drained even when off, so switching on starts clean
                if (touchEvents)
                {
                    touchMask = ev & PortInputState.TouchMask;
                    _eventTouch = PortOverlay.TouchReady;
                }
            }

            bool pulsedSelect = SelectHold.Step(rawSelect, cfg.SelectHoldFrames);
            _select2 = SelectHold2.Step(raw2, cfg.SelectHoldFrames);

            _touch = (touchMask | extTouch) & PortInputState.TouchMask;
            _buttons = (cfg.MirrorRingButtons ? (uint)(touchMask & PortInputState.RingButtonMask) : 0u)
                | (extButtons & PortInputState.RingButtonMask);
            _select = pulsedSelect || ((extButtons & PortInputState.SelectBit) != 0);

            if (cfg.InputTrace && (_touch != _lastTouch || _select != _lastSelect) && _traced++ < 40)
            {
                UnityEngine.Debug.Log("[PortInput] touch=0x" + _touch.ToString("x9") + " buttons=0x" + _buttons.ToString("x2")
                    + " select=" + _select
                    + " mecha=" + IO.MechaManager.IsInitialized
                    + " jvsSelect=" + (IO.MechaManager.IsInitialized && IO.MechaManager.Jvs.GetRawState(JvsButtonID.Select_1P)));
            }
            _lastTouch = _touch;
            _lastSelect = _select;

            // What the game actually sees per ring button (JvsSwitch state), independent of our key feed.
            if (cfg.InputTrace && IO.MechaManager.IsInitialized)
            {
                uint raw = 0;
                for (int i = 0; i < 8; i++)
                    if (IO.MechaManager.Jvs.GetRawState(JvsButtonID.Button1_1P + i)) raw |= 1u << i;
                if (raw != _lastRaw)
                    UnityEngine.Debug.Log("[PortInput] jvsRaw=0x" + raw.ToString("x2") + " fed=0x" + _buttons.ToString("x2"));
                _lastRaw = raw;
            }
        }

        private static uint _lastRaw;
        private static MouseTouchPanel _sensorPanel;
        private static int _sensorWidth, _sensorHeight, _sensorBake = -1;
        private static float _sensorRadius = -1;
        private static int _layoutBake; // bumped whenever EnsureLayout re-bakes the polygons

        // Sends the panel's sensor polygons (already baked to screen pixels by MeshButton.Awake) to libdxroid
        // when the panel, the screen size or the bake changes.
        private static void EnsureSensors(MouseTouchPanel panel, float radiusFrac)
        {
            int w = Screen.width, h = Screen.height;
            if (ReferenceEquals(panel, _sensorPanel) && w == _sensorWidth && h == _sensorHeight && _layoutBake == _sensorBake
                && radiusFrac == _sensorRadius)
                return;
            if (_buttonListField == null)
                _buttonListField = typeof(MouseTouchPanel).GetField("buttonList", Any);
            if (_vertexField == null)
                _vertexField = typeof(MeshButton).GetField("vertexArray", Any);
            var buttons = _buttonListField != null ? _buttonListField.GetValue(panel) as List<MeshButton> : null;
            if (buttons == null || _vertexField == null)
                return;

            var xy = new List<float>();
            var counts = new List<int>();
            var bits = new List<int>();
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (var b in buttons)
            {
                if (b == null) continue;
                var area = b.GetTouchPanelArea;
                var verts = _vertexField.GetValue(b) as Vector2[];
                if (area >= InputManager.TouchPanelArea.Blank || verts == null || verts.Length < 3) continue;
                foreach (var v in verts)
                {
                    xy.Add(v.x); xy.Add(v.y);
                    if (v.x < minX) minX = v.x;
                    if (v.x > maxX) maxX = v.x;
                }
                counts.Add(verts.Length);
                bits.Add((int)area);
            }
            if (counts.Count == 0)
                return; // not baked yet; try again next frame

            // Radius is a fraction of the panel's width so it follows the letterbox and resolution.
            float radius = radiusFrac * (maxX - minX);
            PortOverlay.SetSensors(xy.ToArray(), counts.ToArray(), bits.ToArray(), counts.Count, radius, w, h);
            _sensorPanel = panel;
            _sensorWidth = w;
            _sensorHeight = h;
            _sensorBake = _layoutBake;
            _sensorRadius = radiusFrac;
            if (PortConfig.Current.InputTrace)
                UnityEngine.Debug.Log("[PortInput] event touch: " + counts.Count + " sensors, radius " + radius.ToString("0.0")
                    + "px, screen " + w + "x" + h + ", ready=" + PortOverlay.TouchReady);
        }

        private static FieldInfo _vertexField;

        private static void EnsureKeyMap()
        {
            if (_buttonKeys != null) return;
            _buttonKeys = new KeyCode[8];
            for (int i = 0; i < 8; i++)
                _buttonKeys[i] = (KeyCode)KeyCodeIDEnum.GetValue(JvsButtonIDEnum.GetSubstituteKey(JvsButtonID.Button1_1P + i));
            _selectKey = (KeyCode)KeyCodeIDEnum.GetValue(JvsButtonIDEnum.GetSubstituteKey(JvsButtonID.Select_1P));
            _selectKey2 = (KeyCode)KeyCodeIDEnum.GetValue(JvsButtonIDEnum.GetSubstituteKey(JvsButtonID.Select_2P));
            _testKey = (KeyCode)KeyCodeIDEnum.GetValue(JvsButtonIDEnum.GetSubstituteKey(JvsButtonID.Test));
            _serviceKey = (KeyCode)KeyCodeIDEnum.GetValue(JvsButtonIDEnum.GetSubstituteKey(JvsButtonID.Service));
        }

        private static void EnsureLayout()
        {
            var cam = Camera.main;
            int w = Screen.width;
            int h = Screen.height;
            if (cam == null || w <= 0 || h <= 0)
                return;
            bool framed = Cabinet.Visible;
            if (ReferenceEquals(cam, _layoutCam) && w == _layoutWidth && h == _layoutHeight && framed == _framed)
                return;

            _layoutCam = cam;
            _layoutWidth = w;
            _layoutHeight = h;
            _framed = framed;
            _layout = new CabinetLayout(w, h, framed);
            TouchTracker.Reset();
            SecondSelect.Reset();
            SelectHold.Reset();
            SelectHold2.Reset();

            // The scene centres the camera between both 1080x1920 monitors; show only 1P (x=-540), letterboxed.
            // Stopgap until AquaMai (or its port) handles monitor layout; disable via StopgapLayout=0 in port.ini.
            var p = cam.transform.position;
            p.x = -540f;
            p.y = _layout.Wide ? -420f : 0f;
            cam.orthographicSize = _layout.Wide ? 540f : 960f;
            cam.transform.position = p;
            // The 2P mask extends 160 units past its left edge, and transitions reach even farther.
            var right = GameObject.Find("/RightMonitor");
            if (right != null)
            {
                var pos = right.transform.position;
                pos.x = 2700f;
                right.transform.position = pos;
            }
            cam.rect = new Rect((1f - _layout.Width) / 2f, (1f - _layout.Height) / 2f, _layout.Width, _layout.Height);
            cam.aspect = _layout.Wide ? 1f : 1080f / 1920f;

            // MeshButton.Awake baked the sensor polygons to screen space with the old camera; bake them again.
            if (_buttonListField == null)
                _buttonListField = typeof(MouseTouchPanel).GetField("buttonList", Any);
            if (_meshAwakeMethod == null)
                _meshAwakeMethod = typeof(MeshButton).GetMethod("Awake", Any);

            if (_buttonListField != null && _meshAwakeMethod != null && InputManager.MouseTouchPanel != null)
            {
                foreach (var mp in InputManager.MouseTouchPanel)
                {
                    if (mp == null) continue;
                    var buttons = _buttonListField.GetValue(mp) as List<MeshButton>;
                    if (buttons == null) continue;
                    foreach (var b in buttons)
                        if (b != null) _meshAwakeMethod.Invoke(b, null);
                }
                _layoutBake++;
            }

            if (PortConfig.Current.InputTrace)
                UnityEngine.Debug.Log("[PortInput] 1P layout " + w + "x" + h + " rect=" + cam.rect + " keys=" + string.Join(",", _buttonKeys));
        }

        private static TouchSamplePhase ToSamplePhase(TouchPhase phase)
        {
            if (phase == TouchPhase.Canceled) return TouchSamplePhase.Canceled;
            if (phase == TouchPhase.Ended) return TouchSamplePhase.Ended;
            return TouchSamplePhase.Active;
        }

        private static ulong NowMs()
        {
            long dt = Stopwatch.GetTimestamp() - StartTicks;
            if (dt <= 0) return 0;
            long freq = Stopwatch.Frequency;
            if (freq <= 0) return 0;
            return (ulong)(dt / freq) * 1000UL + (ulong)((dt % freq) * 1000L / freq);
        }

        internal static void ResetStateForTesting()
        {
            lock (ExternalLock)
                External.Reset();
            TouchTracker.Reset();
            SelectHold.Reset();
            _frame = -1;
            _touch = 0;
            _buttons = 0;
            _select = false;
            _system = 0;
            _buttonKeys = null;
            _selectKey = default(KeyCode);
            _testKey = default(KeyCode);
            _serviceKey = default(KeyCode);
            _layoutCam = null;
            _layoutWidth = 0;
            _layoutHeight = 0;
            _lastTouch = 0;
            _lastSelect = false;
            _traced = 0;
            _sensorPanel = null;
            _sensorBake = -1;
            _sensorRadius = -1;
        }
    }
}
