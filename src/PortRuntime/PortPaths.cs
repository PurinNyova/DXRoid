// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using UnityEngine;

namespace PortRuntime
{
    /// <summary>
    /// Replaces UnityEngine.Application path getters after the DLLs are patched.
    /// On Android the game data is shipped outside the APK, so its streaming
    /// assets must be read from a real directory instead of the jar: URL.
    /// </summary>
    public static class PortPaths
    {
        // null on non-Android: fall back to the original Unity values.
        private static readonly string Root = ResolveRoot();

        // Mirror the PC layout (<root>/Sinmai_Data/StreamingAssets): the game builds paths like dataPath + "/../ScreenShot/".
        private static readonly string Data =
            Root == null ? Application.dataPath : Root + "/Sinmai_Data";

        private static readonly string StreamingAssets =
            Root == null ? Application.streamingAssetsPath : Data + "/StreamingAssets";

        public static string StreamingAssetsPath
        {
            get { return StreamingAssets; }
        }

        public static string DataPath
        {
            get { return Data; }
        }

        // The resolved game root (null on non-Android), for PortMods.
        internal static string GameRoot
        {
            get { return Root; }
        }

        // Patched into the start of MAI2System.Config.initialize: the game opens "mai2.ini" and other files
        // relative to the working directory, which is the Package folder on PC but "/" on Android.
        public static void Init()
        {
            if (Root == null)
                return;
            Directory.CreateDirectory(Root);
            Directory.SetCurrentDirectory(Root);
            PortConfig.ReloadFromCurrentDirectory();
            UnityEngine.Debug.Log("[PortRuntime] root=" + Root + " cwd=" + Directory.GetCurrentDirectory());
            if (!Root.Contains("/Android/data/" + Application.identifier + "/")) // data already in app storage
            {
                var apk = new FileInfo(Application.dataPath); // base.apk: a reinstall invalidates the cache
                PortCache.Start(Root, Application.temporaryCachePath + "/xml", StreamingAssetsPath,
                    apk.Length + ":" + apk.LastWriteTimeUtc.Ticks, UnityEngine.Debug.LogWarning);
            }
            // The game swallows ini read errors and falls back to cabinet defaults (Target=1), so surface them here.
            try { File.ReadAllText("mai2.ini"); }
            catch (Exception e) { UnityEngine.Debug.LogError("[PortRuntime] cannot read mai2.ini: " + e.GetType().Name + ": " + e.Message); }
        }

        // Patched in before every ret of MAI2System.Config.initialize (bring-up diagnostics).
        public static void AfterConfig(object config)
        {
            var p = config.GetType().GetProperty("IsTarget");
            UnityEngine.Debug.Log("[PortRuntime] Config.IsTarget=" + (p == null ? "?" : p.GetValue(config, null)));
        }

        private static string ResolveRoot()
        {
            if (Application.platform != RuntimePlatform.Android)
                return null;

            var env = Environment.GetEnvironmentVariable("MAIMAI_PORT_ROOT");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
                return env;

            // Folder picked on the launcher screen (dxroid.LauncherActivity writes it to the app's internal files dir).
            try
            {
                // Context.getFilesDir(); persistentDataPath points at external storage when WRITE_EXTERNAL_STORAGE is declared.
                var picked = File.ReadAllText("/data/data/" + Application.identifier + "/files/data_root.txt").Trim();
                if (Directory.Exists(picked))
                    return picked;
                UnityEngine.Debug.LogWarning("[PortRuntime] picked data folder not readable: " + picked);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[PortRuntime] cannot read data_root.txt: " + e.Message); }

            var sdcard = "/sdcard/Android/data/" + Application.identifier + "/files/game";
            if (Directory.Exists(sdcard))
                return sdcard;

            return Path.Combine(Application.persistentDataPath, "game");
        }
    }
}
