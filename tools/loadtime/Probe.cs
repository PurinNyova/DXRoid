// SPDX-License-Identifier: GPL-3.0-only
// Timing markers for load-time work. Only tools/loadtime/build.ps1 compiles and hooks this; normal builds never contain it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace PortRuntime
{
    public static class Probe
    {
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double Now() { return Clock.Elapsed.TotalMilliseconds; }
        private static void Log(string line) { UnityEngine.Debug.Log(line + " t=" + Time.realtimeSinceStartup.ToString("F2")); }

        // Boot states and screens
        public static void PowerOn(int state) { Log("DXSTATE PowerOn=" + state); }
        public static void Startup(int state) { Log("DXSTATE Startup=" + state); }
        public static void Added(object process) { Log("DXPROC add " + process.GetType().Name); }
        public static void Released(object process) { Log("DXPROC release " + process.GetType().Name); }

        public static void OnStart(Process.ProcessBase p)
        {
            Step("start", p, p.OnStart, 0);
            if (p is Process.AdvertiseProcess) _attract = true;
        }
        public static void OnRelease(Process.ProcessBase p) { Step("release", p, p.OnRelease, 5); }
        public static void OnUpdate(Process.ProcessBase p) { Step("update", p, p.OnUpdate, 30); }
        public static void OnLateUpdate(Process.ProcessBase p) { Step("late", p, p.OnLateUpdate, 30); }

        private static void Step(string what, Process.ProcessBase p, Action run, double minMs)
        {
            var start = Now();
            var before = _costs;
            try { run(); }
            finally
            {
                var ms = Now() - start;
                if (ms >= minMs) Log($"DXSTEP {what} {p.GetType().Name} ms={ms:F0} {_costs.Since(before)}");
            }
        }

        // Synchronous loads and forced garbage collections
        private struct Costs
        {
            public double AssetMs, ResMs, GcMs;
            public int Assets, Ress;
            public string Since(Costs o)
            {
                return $"asset={AssetMs - o.AssetMs:F0}/{Assets - o.Assets} res={ResMs - o.ResMs:F0}/{Ress - o.Ress} forcedgc={GcMs - o.GcMs:F0}";
            }
        }
        private static Costs _costs;
        private static double _assetStart;
        private static int _assetDepth;

        public static void AssetIn() { if (_assetDepth++ == 0) _assetStart = Now(); }
        public static void AssetOut()
        {
            if (--_assetDepth > 0) return;
            _costs.AssetMs += Now() - _assetStart;
            _costs.Assets++;
        }
        public static T Res<T>(string path) where T : UnityEngine.Object
        {
            var start = Now();
            var asset = Resources.Load<T>(path);
            var ms = Now() - start;
            _costs.ResMs += ms;
            _costs.Ress++;
            if (ms >= 20) Log($"DXRES ms={ms:F0} {path}");
            return asset;
        }
        public static void Collect() { var start = Now(); GC.Collect(); _costs.GcMs += Now() - start; }

        // Data loading
        private static readonly List<float> DataFrames = new List<float>(24000);
        private static double _dataStart;
        private static int _dataGcs;
        private static bool _dataLoading;

        public static void DataBegin()
        {
            _dataLoading = true;
            _dataStart = Now();
            _dataGcs = GC.CollectionCount(0);
            Log("DXBEGIN");
        }

        // Every frame
        private static readonly FieldInfo Loader = typeof(PortBoot).GetField("_loader", BindingFlags.NonPublic | BindingFlags.Static);
        private static bool _bundlesLoading, _bundlesDone, _attract, _ready;
        private static double _lastFrame;
        private static int _lastGcs;
        private static Costs _lastCosts;

        public static void Frame()
        {
            var now = Now();
            var gcs = GC.CollectionCount(0);
            if (_lastFrame > 0 && now - _lastFrame >= 100)
                Log($"DXHITCH ms={now - _lastFrame:F0} {_costs.Since(_lastCosts)} gcs={gcs - _lastGcs} heapMiB={GC.GetTotalMemory(false) >> 20}");
            _lastFrame = now;
            _lastGcs = gcs;
            _lastCosts = _costs;

            if (!_bundlesDone)
            {
                var loading = Loader.GetValue(null) != null;
                if (loading != _bundlesLoading) Log(loading ? "DXASSET start" : "DXASSET done");
                _bundlesDone = _bundlesLoading && !loading;
                _bundlesLoading = loading;
            }
            if (_attract && _bundlesDone && !_ready)
            {
                _ready = true;
                Log("DXREADY");
            }
            if (_dataLoading) DataFrame();
        }

        private static void DataFrame()
        {
            DataFrames.Add(Time.unscaledDeltaTime * 1000f);
            var data = MAI2.Util.Singleton<Manager.DataManager>.Instance;
            if (!data.IsLoaded()) return;
            _dataLoading = false;
            DataFrames.Sort();
            var peak = File.ReadLines("/proc/self/status").FirstOrDefault(l => l.StartsWith("VmHWM:"));
            Log($"DXDONE ms={Now() - _dataStart:F0} error={data.IsError()} frames={DataFrames.Count} median={DataFrames[DataFrames.Count / 2]:F2}"
                + $" p95={DataFrames[DataFrames.Count * 95 / 100]:F2} {peak} gc={GC.CollectionCount(0) - _dataGcs} heapMiB={GC.GetTotalMemory(false) >> 20}");
        }
    }
}
