// SPDX-License-Identifier: GPL-3.0-only
using UnityEngine;

namespace PortRuntime
{
    public static class PortBoot
    {
        private static AssetBundleManager _bundles;
        private static ThreadPriority _previousPriority;
        private static float _started;

        public static void LoadBundles(AssetBundleManager bundles)
        {
            if (_bundles == null) _previousPriority = Application.backgroundLoadingPriority;
            _bundles = bundles;
            _started = Time.realtimeSinceStartup;
            Application.backgroundLoadingPriority = ThreadPriority.High;
            try { bundles.LoadAllAssetBundle(); }
            catch { RestorePriority(); throw; }
        }

        internal static void Update()
        {
            // Also restore the frame budget if a failed bundle never signals completion.
            if (_bundles != null && (_bundles.isDone || Time.realtimeSinceStartup - _started > 120f))
                RestorePriority();
        }

        private static void RestorePriority()
        {
            Application.backgroundLoadingPriority = _previousPriority;
            _bundles = null;
        }
    }
}
