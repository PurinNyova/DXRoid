// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PortRuntime
{
    /// <summary>
    /// Each file system call an app makes on an SD card costs milliseconds in Android's FUSE daemon, and DataManager
    /// makes ~100k of them. The first data load of a process records its directory search results and copies its XML
    /// files into app storage; later boots replay them without touching the card. The cache is rebuilt when the
    /// build, data root or the top two levels of StreamingAssets change. Edits deeper down need a cleared app cache.
    /// </summary>
    public static class PortCache
    {
        private const string IndexName = "index.txt", ChartsName = "charts.txt";
        private static string _root, _dir, _signature;
        private static ConcurrentDictionary<string, string[]> _files;
        private static ConcurrentDictionary<string, bool> _dirs;
        private static Action<string> _warn;
        private static readonly Dictionary<string, bool> Charts = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static StreamWriter _chartLog;

        internal static void Start(string root, string dir, string streamingAssets, string build, Action<string> warn)
        {
            _warn = warn;
            CloseCharts();
            var files = new ConcurrentDictionary<string, string[]>();
            var dirs = new ConcurrentDictionary<string, bool>();
            try
            {
                var signature = Signature(root, streamingAssets, build);
                var index = Path.Combine(dir, IndexName);
                bool valid;
                using (var r = File.Exists(index) ? new StreamReader(index, Encoding.UTF8) : null)
                    valid = r != null && r.ReadLine() == signature && Read(r, files, dirs);
                if (!valid && Directory.Exists(dir))
                {
                    files.Clear();
                    dirs.Clear();
                    Directory.Move(dir, dir + ".old." + DateTime.UtcNow.Ticks);
                }
                Directory.CreateDirectory(dir);
                // Also retries old caches whose deletion an earlier launch did not finish.
                var stale = Directory.GetDirectories(Path.GetDirectoryName(dir), Path.GetFileName(dir) + ".old.*");
                if (stale.Length > 0)
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        foreach (var old in stale)
                            try { Directory.Delete(old, true); } catch (Exception) { }
                    });
                OpenCharts(Path.Combine(dir, ChartsName));
                _root = root.TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
                _dir = dir;
                _signature = signature;
                _dirs = dirs;
                _files = files;
            }
            catch (Exception e)
            {
                _files = null;
                _dirs = null;
                Warn(e);
            }
        }

        internal static bool DirectoryExists(string path, Func<bool> resolve)
        {
            var dirs = _dirs;
            return dirs == null ? resolve() : dirs.GetOrAdd(path, _ => resolve());
        }

        internal static string[] GetFiles(string path, string pattern, SearchOption option, Func<string[]> search)
        {
            var files = _files;
            if (files == null)
                return search();
            return (string[])files.GetOrAdd(path + "\n" + pattern + "\n" + (int)option, _ => search()).Clone();
        }

        // Remembers missing charts too: the game also asks for every difficulty a song does not have (~3,300).
        internal static bool ChartExists(string path)
        {
            lock (Charts)
            {
                bool exists;
                if (Charts.TryGetValue(path, out exists))
                    return exists;
                Charts[path] = exists = File.Exists(path);
                if (_chartLog != null)
                    try { _chartLog.WriteLine((exists ? "+" : "-") + path); }
                    catch (Exception e) { _chartLog = null; Warn(e); }
                return exists;
            }
        }

        private static void OpenCharts(string file)
        {
            lock (Charts)
            {
                if (File.Exists(file))
                    foreach (var line in File.ReadAllLines(file).Where(l => l.Length > 1))
                        Charts[line.Substring(1)] = line[0] == '+';
                _chartLog = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true };
            }
        }

        internal static void CloseCharts()
        {
            lock (Charts)
            {
                Charts.Clear();
                if (_chartLog != null)
                    _chartLog.Dispose();
                _chartLog = null;
            }
        }

        // The app-storage copy of an XML file under the data root, or null to read the original.
        internal static string Copy(string path)
        {
            var dir = _dir;
            if (_files == null || path == null || !path.StartsWith(_root, StringComparison.Ordinal))
                return null;
            try
            {
                var copy = Path.Combine(dir, "files", path.Substring(_root.Length));
                if (File.Exists(copy))
                    return copy;
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                var tmp = copy + "." + Thread.CurrentThread.ManagedThreadId + ".tmp";
                File.Copy(path, tmp, true);
                try { File.Move(tmp, copy); }
                catch (IOException) when (File.Exists(copy)) { File.Delete(tmp); } // another worker copied it first
                return copy;
            }
            catch (FileNotFoundException) { return null; } // the original read reports it
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception e) { Disable(e); return null; }
        }

        // Called when the first data load's workers have all exited. Later reloads read the card as before.
        internal static void Finish()
        {
            var files = _files;
            var dirs = _dirs;
            if (files == null || dirs == null)
                return;
            _files = null;
            _dirs = null;
            try
            {
                var index = Path.Combine(_dir, IndexName);
                var tmp = index + ".tmp";
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    w.WriteLine(_signature);
                    foreach (var d in dirs)
                        w.WriteLine("D\t" + d.Key + "\t" + (d.Value ? 1 : 0));
                    foreach (var f in files)
                    {
                        w.WriteLine("F\t" + f.Key.Replace('\n', '\t') + "\t" + f.Value.Length);
                        foreach (var p in f.Value)
                            w.WriteLine(p);
                    }
                }
                if (File.Exists(index))
                    File.Delete(index);
                File.Move(tmp, index);
            }
            catch (Exception e) { Warn(e); }
        }

        private static bool Read(StreamReader r, ConcurrentDictionary<string, string[]> files, ConcurrentDictionary<string, bool> dirs)
        {
            try { return ReadEntries(r, files, dirs); }
            catch (Exception) { return false; } // a damaged index is rebuilt
        }

        private static bool ReadEntries(StreamReader r, ConcurrentDictionary<string, string[]> files, ConcurrentDictionary<string, bool> dirs)
        {
            string line;
            while ((line = r.ReadLine()) != null)
            {
                var f = line.Split('\t');
                if (f[0] == "D" && f.Length == 3)
                    dirs[f[1]] = f[2] == "1";
                else if (f[0] == "F" && f.Length == 5)
                {
                    var paths = new string[int.Parse(f[4])];
                    for (int i = 0; i < paths.Length; i++)
                        if ((paths[i] = r.ReadLine()) == null)
                            return false;
                    files[f[1] + "\n" + f[2] + "\n" + f[3]] = paths;
                }
                else
                    return false;
            }
            return true;
        }

        private static string Signature(string root, string streamingAssets, string build)
        {
            var sb = new StringBuilder("1|" + build + "|" + root);
            foreach (var e in Entries(new DirectoryInfo(streamingAssets)))
            {
                Append(sb, e);
                var d = e as DirectoryInfo;
                if (d != null)
                    foreach (var child in Entries(d))
                        Append(sb, child);
            }
            return sb.ToString();
        }

        private static FileSystemInfo[] Entries(DirectoryInfo dir)
        {
            return dir.GetFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
        }

        private static void Append(StringBuilder sb, FileSystemInfo e)
        {
            var f = e as FileInfo;
            sb.Append('|').Append(e.FullName).Append(':').Append(e.LastWriteTimeUtc.Ticks).Append(':').Append(f == null ? -1 : f.Length);
        }

        private static void Disable(Exception e)
        {
            _dirs = null;
            if (Interlocked.Exchange(ref _files, null) != null)
                Warn(e);
        }

        private static void Warn(Exception e)
        {
            var warn = _warn;
            if (warn != null)
                warn("[PortCache] SD card data cache off: " + e.GetType().Name + ": " + e.Message);
        }
    }
}
