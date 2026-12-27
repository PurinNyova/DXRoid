// SPDX-License-Identifier: GPL-3.0-only
// Hand-written dummy Aime reader (types/members listed in overrides.txt). One reader that "reads" the fixed card
// AccessCode= from network.ini when the cabinet reader is tapped while the game is scanning; the card is
// resolved to an aime id at the ALL.Net host's AimeDB (registered on first use). No network.ini = no reader.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AMDaemonFake
{
    internal static class CardButton
    {
        [DllImport("dxroid")] private static extern int dxroid_take_card();
        private static bool _off;

        /// <summary>True once per reader tap. False off-device (no libdxroid).</summary>
        public static bool Take()
        {
            if (_off) return false;
            try { return dxroid_take_card() != 0; }
            catch (Exception) { _off = true; return false; } // DllNotFound / EntryPointNotFound
        }
    }
}

namespace AMDaemon
{
    public static partial class Aime
    {
        private static readonly AimeUnit Unit = new AimeUnit();

        // Only with a server: offline play keeps the old "guest play only" behaviour.
        public static global::System.Int32 UnitCount { get { return global::AMDaemon.Allnet.Auth.IsGood ? 1 : 0; } }
        public static global::AMDaemon.LazyCollection<global::AMDaemon.AimeUnit> Units
        {
            get { return new global::AMDaemon.LazyCollection<AimeUnit>(() => UnitCount, i => Unit); }
        }
        // shortcut: assumes AimeDB lives on the ALL.Net host (true for AquaDX); add an AimeDB= key if a server splits them.
        public static global::System.Boolean IsDBAlive { get { return global::AMDaemon.Allnet.Auth.IsGood; } }
        public static global::System.Boolean IsAvailable { get { return UnitCount > 0; } }
    }

    public sealed partial class AimeUnit
    {
        private readonly object _lock = new object();
        private bool _scanning, _lookingUp;
        private AimeResult _result = new AimeResult(AccessCode.Invalid, AimeId.Invalid);
        private AimeLedStatus _led;

        public global::AMDaemon.AimeCommand BusyCommand { get { return AimeCommand.Scan; } }
        public global::System.Boolean CanStart { get { lock (_lock) return !_scanning; } }
        public global::AMDaemon.AimeConfirm Confirm { get { return AimeConfirm.None; } }
        public global::AMDaemon.AimeErrorInfo ErrorInfo { get { return new AimeErrorInfo(); } }
        public global::System.Boolean HasConfirm { get { return false; } }
        public global::System.Boolean HasError { get { return false; } }
        public global::System.Boolean HasResult { get { lock (_lock) return !_scanning && _result.IsValid; } }
        public global::AMDaemon.AimeLedStatus LedStatus { get { return _led; } }
        public global::AMDaemon.AimeResult Result { get { lock (_lock) return _result; } }

        // The game polls this every frame while scanning; a Card tap starts the lookup, which ends the scan.
        public global::System.Boolean IsBusy
        {
            get
            {
                lock (_lock)
                {
                    if (_scanning && !_lookingUp && global::AMDaemonFake.CardButton.Take())
                    {
                        _lookingUp = true;
                        new Thread(Lookup) { IsBackground = true, Name = "AimeLookup" }.Start();
                    }
                    return _scanning;
                }
            }
        }

        private void Lookup()
        {
            string server, keychip, code;
            global::AMDaemonFake.AllnetClient.ReadConfig(
                global::System.IO.Path.Combine(global::System.IO.Directory.GetCurrentDirectory(), global::AMDaemonFake.Keychip.ConfigFile),
                out server, out keychip, out code);
            AimeResult r = null;
            try
            {
                if (global::AMDaemonFake.AllnetClient.AccessCodeBytes(code) == null)
                    global::AMDaemonFake.Trace.Log("Aime: set AccessCode=<20 digits> in network.ini to log in with the Card button");
                else
                {
                    var host = new Uri(global::AMDaemonFake.AllnetClient.PowerOnUrl(server)).Host;
                    long id = global::AMDaemonFake.AllnetClient.AimeLookup(host, global::AMDaemonFake.Keychip.Value,
                        global::AMDaemon.Allnet.Auth.LocationId, code, 5000);
                    global::AMDaemonFake.Trace.Log("Aime: card " + code.Substring(0, 4) + "... -> aime id " + id);
                    if (id > 0) r = new AimeResult(AccessCode.Make(code), new AimeId((uint)id));
                }
            }
            catch (Exception e)
            {
                global::AMDaemonFake.Trace.Log("Aime: lookup failed: " + e.GetType().Name + ": " + e.Message);
            }
            lock (_lock)
            {
                _lookingUp = false;
                if (r != null && _scanning) { _result = r; _scanning = false; } // else keep scanning; tap again
            }
        }

        public global::System.Boolean Start(global::AMDaemon.AimeCommand command)
        {
            global::AMDaemonFake.CardButton.Take(); // drop taps made while nobody was scanning
            lock (_lock)
            {
                _scanning = true;
                _result = new AimeResult(AccessCode.Invalid, AimeId.Invalid);
            }
            return true;
        }

        public global::System.Boolean Cancel() { lock (_lock) _scanning = false; return true; }
        public global::System.Boolean AcceptConfirm() { return true; }
        public global::System.Boolean SetLed(global::System.Boolean onR, global::System.Boolean onG, global::System.Boolean onB) { return true; }
        public global::System.Boolean SetLedStatus(global::AMDaemon.AimeLedStatus status) { _led = status; return true; }
    }

    public sealed partial class AimeResult
    {
        private readonly AccessCode _code;
        private readonly AimeId _id;

        internal AimeResult(AccessCode code, AimeId id) { _code = code; _id = id; }

        public global::AMDaemon.AccessCode AccessCode { get { return _code; } }
        public global::AMDaemon.AimeId AimeId { get { return _id; } }
        public global::System.String FirmVersion { get { return "DXRoid"; } }
        public global::System.String HardVersion { get { return "DXRoid"; } }
        public global::System.Boolean IsMobile { get { return false; } }
        public global::System.Boolean IsReaderDetected { get { return true; } }
        public global::System.Boolean IsSegaIdRegistered { get { return false; } }
        public global::System.Boolean IsValid { get { return _code.IsValid && _id.IsValid; } }
        public global::AMDaemon.AimeOfflineId OfflineId { get { return IsValid ? AimeOfflineId.Make(_code) : AimeOfflineId.Zero; } }
        public global::System.Int32 RelatedAimeIdCount { get { return 0; } }
        public global::AMDaemon.LazyCollection<global::AMDaemon.AimeId> RelatedAimeIds
        {
            get { return new global::AMDaemon.LazyCollection<AimeId>(() => 0, i => AimeId.Invalid); }
        }
        public global::System.String SegaIdAuthKey { get { return ""; } }
    }

    public partial struct AimeId : global::System.IComparable<global::AMDaemon.AimeId>, global::System.IEquatable<global::AMDaemon.AimeId>
    {
        public static readonly global::AMDaemon.AimeId Invalid = new AimeId(uint.MaxValue);
        public static readonly global::AMDaemon.AimeId Zero = new AimeId(0);
        private readonly uint _v;

        public AimeId(global::System.UInt32 value) { _v = value; }
        public global::System.Boolean IsValid { get { return _v != 0 && _v != uint.MaxValue; } }
        public global::System.UInt32 Value { get { return _v; } }
        public global::System.Int32 CompareTo(global::AMDaemon.AimeId other) { return _v.CompareTo(other._v); }
        public global::System.Boolean Equals(global::AMDaemon.AimeId other) { return _v == other._v; }
        public override global::System.Boolean Equals(global::System.Object obj) { return obj is AimeId && Equals((AimeId)obj); }
        public override global::System.Int32 GetHashCode() { return (int)_v; }
        public override global::System.String ToString() { return _v.ToString(); }
        public static global::System.Boolean operator ==(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v == r._v; }
        public static global::System.Boolean operator >(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v > r._v; }
        public static global::System.Boolean operator >=(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v >= r._v; }
        public static global::System.Boolean operator !=(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v != r._v; }
        public static global::System.Boolean operator <(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v < r._v; }
        public static global::System.Boolean operator <=(global::AMDaemon.AimeId l, global::AMDaemon.AimeId r) { return l._v <= r._v; }
    }

    /// <summary>20-digit card number as 10 BCD bytes.</summary>
    public partial struct AccessCode : global::System.IComparable<global::AMDaemon.AccessCode>, global::System.IEquatable<global::AMDaemon.AccessCode>
    {
        public static readonly global::System.Int32 DigitCount = 20;
        public static readonly global::System.Int32 Size = 10;
        public static readonly global::AMDaemon.AccessCode Zero = new AccessCode(new byte[10]);
        public static readonly global::AMDaemon.AccessCode Invalid = new AccessCode(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff });
        private readonly byte[] _b;

        public AccessCode(global::System.Byte[] values)
        {
            _b = new byte[10];
            if (values != null) Array.Copy(values, _b, Math.Min(values.Length, 10));
        }

        private byte[] B { get { return _b ?? new byte[10]; } }

        public global::System.Boolean IsValid
        {
            get
            {
                bool nonZero = false;
                foreach (var x in B) { if ((x >> 4) > 9 || (x & 15) > 9) return false; nonZero |= x != 0; }
                return nonZero;
            }
        }

        public static global::System.Boolean CanMake(global::System.String src) { return CanMake(src, null); }
        public static global::System.Boolean CanMake(global::System.String src, global::System.String separator)
        {
            return global::AMDaemonFake.AllnetClient.AccessCodeBytes(Strip(src, separator)) != null;
        }
        public static global::AMDaemon.AccessCode Make(global::System.String src) { return Make(src, null); }
        public static global::AMDaemon.AccessCode Make(global::System.String src, global::System.String separator)
        {
            var b = global::AMDaemonFake.AllnetClient.AccessCodeBytes(Strip(src, separator));
            return b == null ? Invalid : new AccessCode(b);
        }
        private static string Strip(string s, string sep) { return string.IsNullOrEmpty(sep) || s == null ? s : s.Replace(sep, ""); }

        public global::System.Int32 GetDigit(global::System.Int32 digitIndex) { var x = B[digitIndex / 2]; return digitIndex % 2 == 0 ? x >> 4 : x & 15; }
        public global::System.Byte[] GetValues() { return (byte[])B.Clone(); }
        public override global::System.String ToString() { return ToString(null); }
        public global::System.String ToString(global::System.String separator)
        {
            var sb = new global::System.Text.StringBuilder();
            for (int i = 0; i < 20; i++)
            {
                if (i > 0 && i % 4 == 0 && !string.IsNullOrEmpty(separator)) sb.Append(separator);
                sb.Append(GetDigit(i));
            }
            return sb.ToString();
        }

        public global::System.Int32 CompareTo(global::AMDaemon.AccessCode other)
        {
            var a = B; var b = other.B;
            for (int i = 0; i < 10; i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return 0;
        }
        public global::System.Boolean Equals(global::AMDaemon.AccessCode other) { return CompareTo(other) == 0; }
        public override global::System.Boolean Equals(global::System.Object obj) { return obj is AccessCode && Equals((AccessCode)obj); }
        public override global::System.Int32 GetHashCode() { int h = 17; foreach (var x in B) h = h * 31 + x; return h; }
        public static global::System.Boolean operator ==(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) == 0; }
        public static global::System.Boolean operator >(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) > 0; }
        public static global::System.Boolean operator >=(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) >= 0; }
        public static global::System.Boolean operator !=(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) != 0; }
        public static global::System.Boolean operator <(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) < 0; }
        public static global::System.Boolean operator <=(global::AMDaemon.AccessCode l, global::AMDaemon.AccessCode r) { return l.CompareTo(r) <= 0; }
    }

    /// <summary>Card id as the reader reports it: type byte + access code (FeliCa cards are never produced).</summary>
    public partial struct AimeOfflineId : global::System.IComparable<global::AMDaemon.AimeOfflineId>, global::System.IEquatable<global::AMDaemon.AimeOfflineId>
    {
        public static readonly global::System.Int32 Size = 11;
        public static readonly global::AMDaemon.AimeOfflineId Zero = new AimeOfflineId(new byte[11]);
        private readonly byte[] _b;

        public AimeOfflineId(global::System.Byte[] values)
        {
            _b = new byte[11];
            if (values != null) Array.Copy(values, _b, Math.Min(values.Length, 11));
        }

        private byte[] B { get { return _b ?? new byte[11]; } }
        private AccessCode Code { get { var c = new byte[10]; Array.Copy(B, 1, c, 0, 10); return new AccessCode(c); } }

        public global::System.Boolean IsValid { get { return Type == AimeOfflineIdType.AccessCode && Code.IsValid; } }
        public global::AMDaemon.AimeOfflineIdType Type { get { return (AimeOfflineIdType)B[0]; } }
        public global::AMDaemon.AccessCode GetAccessCodeData() { return Code; }
        public global::AMDaemon.FeliCaId GetFeliCaIdData() { return default(FeliCaId); }
        public global::System.Byte[] GetValues() { return (byte[])B.Clone(); }

        public static global::AMDaemon.AimeOfflineId Make(global::AMDaemon.AccessCode accessCode)
        {
            var b = new byte[11];
            b[0] = (byte)AimeOfflineIdType.AccessCode;
            Array.Copy(accessCode.GetValues(), 0, b, 1, 10);
            return new AimeOfflineId(b);
        }
        public static global::AMDaemon.AimeOfflineId Make(global::AMDaemon.FeliCaId feliCaId) { return Zero; }
        public override global::System.String ToString() { return Code.ToString(); }

        public global::System.Int32 CompareTo(global::AMDaemon.AimeOfflineId other)
        {
            var a = B; var b = other.B;
            for (int i = 0; i < 11; i++) if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            return 0;
        }
        public global::System.Boolean Equals(global::AMDaemon.AimeOfflineId other) { return CompareTo(other) == 0; }
        public override global::System.Boolean Equals(global::System.Object obj) { return obj is AimeOfflineId && Equals((AimeOfflineId)obj); }
        public override global::System.Int32 GetHashCode() { int h = 17; foreach (var x in B) h = h * 31 + x; return h; }
        public static global::System.Boolean operator ==(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) == 0; }
        public static global::System.Boolean operator >(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) > 0; }
        public static global::System.Boolean operator >=(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) >= 0; }
        public static global::System.Boolean operator !=(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) != 0; }
        public static global::System.Boolean operator <(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) < 0; }
        public static global::System.Boolean operator <=(global::AMDaemon.AimeOfflineId l, global::AMDaemon.AimeOfflineId r) { return l.CompareTo(r) <= 0; }
    }
}
