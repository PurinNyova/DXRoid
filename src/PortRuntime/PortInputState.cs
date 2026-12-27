// SPDX-License-Identifier: GPL-3.0-only
// PortInputState is a managed C# port of src/native/input_state.h (from kyarameru0/KanadeDX-Oniimai,
// GPL-3.0-only; see THIRD_PARTY_NOTICES.md). Kept independent of UnityEngine/Assembly-CSharp for host tests.
namespace PortRuntime
{
    // Shared by the camera, overlay and hit tests. Input pixels have their origin at bottom left.
    internal struct CabinetLayout
    {
        public readonly bool Wide;
        public readonly float Scale, Width, Height;
        private readonly float cx, cy;

        public CabinetLayout(int width, int height, bool framed)
        {
            Wide = framed && width > height;
            cx = width * .5f;
            cy = height * .5f;
            Scale = Wide ? System.Math.Min(width / 2560f, height / 1600f)
                         : System.Math.Min(width / 1440f, height / 2560f);
            Width = (Wide ? 1600 : 1440) * Scale / width;
            Height = (Wide ? 1600 : 2560) * Scale / height;
        }

        public bool Scanner(float x, float y)
        {
            float dx = (x - cx) / Scale, dy = (cy - y) / Scale;
            return Wide ? System.Math.Abs(dx + 1040) <= 220 && System.Math.Abs(dy) <= 210
                        : System.Math.Abs(dx) <= 176 && System.Math.Abs(dy + 416) <= 168;
        }

        public int Select(float x, float y, bool framed, float subY)
        {
            float dx = System.Math.Abs(x - cx) / Scale, dy = (cy - y) / Scale;
            if (framed && System.Math.Abs(dx - (Wide ? 1040 : 520)) <= 118 &&
                System.Math.Abs(dy - (Wide ? 596 : -416)) <= 100)
                return x < cx ? 1 : 2;
            return !Wide && dx <= 720 && dy >= -1280 && dy < (0.5f - subY) * 2560 ? 1 : 0;
        }
    }

    /// <summary>
    /// Sub-frame touch and button latch for asynchronous/external input sources (e.g. native touch or USB
    /// controller bridges). Caller serializes access.
    /// </summary>
    public sealed class PortInputState
    {
        // 34 touch sensors: A1 (bit 0) .. E8 (bit 33).
        public const ulong TouchMask = (1UL << 34) - 1;
        // 8 ring buttons (bits 0..7) + Select (bit 8); system keys are cabinet-wide.
        public const uint RingButtonMask = 0xFFu;
        public const uint SelectBit = 1u << 8;
        public const uint TestBit = 1u << 9;
        public const uint ServiceBit = 1u << 10;
        public const uint ButtonMask = 511u | TestBit | ServiceBit;
        public const ulong DefaultExpiryMs = 500UL;

        private ulong _touch;
        private ulong _pendingTouch;
        private ulong _updated;
        private uint _buttons;
        private uint _pendingButtons;
        private uint _frameButtons;
        private uint _previousButtons;
        private uint _rising;
        private int _player;
        private int _framePlayer;
        private readonly int[] _touchFlush = new int[2];
        private bool _active;

        public bool Active { get { return _active; } }
        public int Player { get { return _player; } }
        public int FramePlayer { get { return _framePlayer; } }
        public uint FrameButtons { get { return _frameButtons; } }
        public uint Rising { get { return _rising; } }

        public void Submit(ulong touch, uint buttons, int player, bool enabled, ulong nowMs)
        {
            if (!enabled || player != _player)
                Reset();
            _player = player;
            _active = enabled;
            _updated = nowMs;
            touch &= TouchMask;
            buttons &= ButtonMask;
            if (!_active)
            {
                touch = 0;
                buttons = 0;
            }
            _pendingTouch |= touch & ~_touch;
            _pendingButtons |= buttons & ~_buttons;
            _touch = touch;
            _buttons = buttons;
        }

        public void Reset()
        {
            _touch = 0;
            _pendingTouch = 0;
            _buttons = 0;
            _pendingButtons = 0;
            _frameButtons = 0;
            _previousButtons = 0;
            _rising = 0;
            _active = false;
        }

        public void Expire(ulong nowMs)
        {
            if (_active && (nowMs < _updated || nowMs - _updated > DefaultExpiryMs))
                Reset();
        }

        public void Frame(ulong nowMs)
        {
            Expire(nowMs);
            uint next = _active ? (_buttons | _pendingButtons) : 0u;
            _rising = next & ~_previousButtons;
            _previousButtons = next;
            _frameButtons = next;
            _framePlayer = _player;
            _pendingButtons = 0;
        }

        public ulong TakeTouch(int player, ulong nowMs)
        {
            Expire(nowMs);
            if (!_active || player != _player)
                return 0;
            ulong result = _touch | _pendingTouch;
            _pendingTouch = 0;
            return result;
        }

        public bool TouchUpdate(int player, bool realUpdate)
        {
            if (player < 0 || player > 1)
                return realUpdate;
            if (_active && player == _player)
            {
                _touchFlush[player] = 3;
                return true;
            }
            if (_touchFlush[player] > 0)
            {
                _touchFlush[player]--;
                return true;
            }
            return realUpdate;
        }

        public bool Button(int id, bool edge, ulong nowMs)
        {
            Expire(nowMs);
            uint value = edge ? _rising : _frameButtons;
            // JvsButtonID.Test=0 and Service=1 in verified game builds.
            if (id == 0) return _active && (value & TestBit) != 0;
            if (id == 1) return _active && (value & ServiceBit) != 0;
            int bit = id - (_framePlayer == 0 ? 2 : 11);
            return _active && bit >= 0 && bit < 9 && ((value >> bit) & 1u) != 0;
        }
    }

    public enum TouchSamplePhase
    {
        Active = 0,
        Ended = 1,
        Canceled = 2
    }

    /// <summary>
    /// Zero-allocation per-finger touch tracker for Unity's frame-polled Input.touches.
    /// Keeps sub-frame taps (Ended on a sensor not emitted on the prior frame) while releasing
    /// multi-frame holds immediately on their Ended frame so rapid taps do not merge into one hold.
    /// </summary>
    public sealed class TouchFrameTracker
    {
        public const int MaxFingers = 16;

        private readonly int[] _ids = new int[MaxFingers];
        private readonly ulong[] _lastTouch = new ulong[MaxFingers];
        private readonly bool[] _lastSelect = new bool[MaxFingers];
        private readonly ulong[] _curTouch = new ulong[MaxFingers];
        private readonly bool[] _curSelect = new bool[MaxFingers];
        private readonly bool[] _seen = new bool[MaxFingers];
        private int _count;
        private ulong _frameTouch;
        private bool _frameSelect;

        public int TrackedCount { get { return _count; } }

        public void Reset()
        {
            _count = 0;
            _frameTouch = 0;
            _frameSelect = false;
        }

        public void BeginFrame()
        {
            _frameTouch = 0;
            _frameSelect = false;
            for (int i = 0; i < _count; i++)
            {
                _curTouch[i] = 0;
                _curSelect[i] = false;
                _seen[i] = false;
            }
        }

        public void Feed(int fingerId, TouchSamplePhase phase, ulong hitTouch, bool hitSelect)
        {
            hitTouch &= PortInputState.TouchMask;
            int idx = Find(fingerId);

            if (phase == TouchSamplePhase.Canceled)
            {
                if (idx >= 0) RemoveAt(idx);
                return;
            }

            if (phase == TouchSamplePhase.Ended)
            {
                ulong priorTouch = idx >= 0 ? _lastTouch[idx] : 0UL;
                bool priorSelect = idx >= 0 && _lastSelect[idx];
                // Emit only hits not already reported for this finger on the immediately preceding frame.
                _frameTouch |= hitTouch & ~priorTouch;
                if (hitSelect && !priorSelect)
                    _frameSelect = true;
                if (idx >= 0) RemoveAt(idx);
                return;
            }

            _frameTouch |= hitTouch;
            if (hitSelect)
                _frameSelect = true;

            if (idx < 0)
            {
                if (_count < MaxFingers)
                {
                    idx = _count++;
                    _ids[idx] = fingerId;
                    _lastTouch[idx] = 0;
                    _lastSelect[idx] = false;
                    _curTouch[idx] = hitTouch;
                    _curSelect[idx] = hitSelect;
                    _seen[idx] = true;
                }
            }
            else
            {
                _curTouch[idx] |= hitTouch;
                _curSelect[idx] |= hitSelect;
                _seen[idx] = true;
            }
        }

        public void EndFrame(out ulong touchMask, out bool selectPressed)
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                if (!_seen[i])
                {
                    RemoveAt(i);
                }
                else
                {
                    _lastTouch[i] = _curTouch[i];
                    _lastSelect[i] = _curSelect[i];
                }
            }
            touchMask = _frameTouch;
            selectPressed = _frameSelect;
        }

        private int Find(int fingerId)
        {
            for (int i = 0; i < _count; i++)
                if (_ids[i] == fingerId)
                    return i;
            return -1;
        }

        private void RemoveAt(int idx)
        {
            int last = --_count;
            if (idx != last)
            {
                _ids[idx] = _ids[last];
                _lastTouch[idx] = _lastTouch[last];
                _lastSelect[idx] = _lastSelect[last];
                _curTouch[idx] = _curTouch[last];
                _curSelect[idx] = _curSelect[last];
                _seen[idx] = _seen[last];
            }
        }
    }

    /// <summary>
    /// Guarantees a minimum frame duration for quick Select taps so single-frame rising edges are
    /// not dropped during state transitions, without adding release lag to longer physical holds.
    /// </summary>
    public sealed class SelectPulse
    {
        private int _remaining;
        private bool _wasRaw;

        public void Reset()
        {
            _remaining = 0;
            _wasRaw = false;
        }

        public bool Step(bool rawSelect, int minHoldFrames)
        {
            if (minHoldFrames <= 0)
            {
                _remaining = 0;
                _wasRaw = false;
                return false;
            }
            if (minHoldFrames == 1)
            {
                _remaining = 0;
                _wasRaw = rawSelect;
                return rawSelect;
            }
            if (rawSelect && !_wasRaw)
                _remaining = minHoldFrames;
            _wasRaw = rawSelect;
            bool active = rawSelect || _remaining > 0;
            if (_remaining > 0)
                _remaining--;
            return active;
        }
    }
}
