// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MAI2.Util;
using Manager;
using UnityEngine;

namespace PortRuntime
{
    public static class PortBoot
    {
        private const int BundleSlots = 16;
        private const float WarningSeconds = 1f;
        private static BundleLoader<AssetBundle, AssetBundleCreateRequest> _loader;
        private static ThreadPriority? _previousPriority;
        private static float? _warningStarted;

        /// <summary>Loads the ~13,000 image bundles while startup continues instead of before it.</summary>
        public static void LoadBundles(AssetBundleManager bundles)
        {
            const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Instance;
            var manifest = (AssetBundleManifest)typeof(AssetBundleManager).GetField("manifest", any).GetValue(bundles);
            if (manifest == null)
            {
                bundles.LoadAllAssetBundle(); // throws the game's own error
                return;
            }
            var loaded = (Dictionary<string, AssetBundle>)typeof(AssetBundleManager).GetField("cacheAssetBundleDic", any).GetValue(bundles);
            // The attract screen needs nearly every map image as soon as it opens.
            var names = manifest.GetAllAssetBundles().OrderBy(n => n.StartsWith("map/") ? 0 : 1);
            _loader = new BundleLoader<AssetBundle, AssetBundleCreateRequest>(names, loaded,
                name => { var path = BundlePath(name); return path == null ? null : AssetBundle.LoadFromFileAsync(path); },
                request => request.isDone,
                request => request.assetBundle,
                name => { var path = BundlePath(name); return path == null ? null : AssetBundle.LoadFromFile(path); },
                manifest.GetAllDependencies);
            _previousPriority = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.High;
            bundles.isDone = true; // PowerOnProcess waits for this
        }

        /// <summary>AssetBundleManager.LoadAsset's table lookup. Loads the bundle now if the background has not reached it.</summary>
        public static bool HasBundle(Dictionary<string, AssetBundle> loaded, string key)
        {
            if (_loader != null)
                _loader.Require(key);
            return loaded.ContainsKey(key);
        }

        public static bool WarningDone(Monitor.WarningMonitor warning)
        {
            if (_warningStarted == null)
            {
                _warningStarted = Time.realtimeSinceStartup;
                RestorePriority(); // smooth frames matter from here on
            }
            return Time.realtimeSinceStartup - _warningStarted >= WarningSeconds;
        }

        internal static void Update()
        {
            if (_loader == null || _loader.Update(BundleSlots))
                return;
            _loader = null;
            RestorePriority();
        }

        private static string BundlePath(string name)
        {
            return Singleton<OptionDataManager>.Instance.GetAssetBundlePath(name);
        }

        private static void RestorePriority()
        {
            if (_previousPriority != null)
                Application.backgroundLoadingPriority = _previousPriority.Value;
            _previousPriority = null;
        }
    }
}