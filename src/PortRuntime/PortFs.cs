// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PortRuntime
{
    /// <summary>
    /// Windows paths are case-insensitive, Android's are not: the game asks for "partner.xml" and "Challenge/"
    /// where the data has "Partner.xml" and "challenge/". ILPatcher routes DataManager's directory calls here.
    /// </summary>
    public static class PortFs
    {
        public static bool DirectoryExists(string path)
        {
            return PortCache.DirectoryExists(path, () => ResolveDir(path) != null);
        }

        public static string[] GetFiles(string path, string pattern, SearchOption option)
        {
            return PortCache.GetFiles(path, pattern, option, () => Search(path, pattern, option));
        }

        /// <summary>The song list checks every chart file each time it is built (login and every music select).</summary>
        public static bool ChartExists(string path)
        {
            return PortCache.ChartExists(path);
        }

        private static string[] Search(string path, string pattern, SearchOption option)
        {
            var dir = ResolveDir(path);
            if (dir == null)
                return Directory.GetFiles(path, pattern, option); // throws the same exception the game expects
            var rx = Glob(pattern);
            // Unity stats every candidate, including directories. Skip extensionless entries before that cost.
            var filter = pattern.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "*.?*" : "*";
            return Directory.EnumerateFiles(dir, filter, option).Where(f => rx.IsMatch(Path.GetFileName(f))).ToArray();
        }

        internal static bool Matches(string name, string pattern)
        {
            return Glob(pattern).IsMatch(name);
        }

        private static Regex Glob(string pattern)
        {
            return new Regex("^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase);
        }

        internal static string ResolveDir(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            if (Directory.Exists(path))
                return path;
            var full = Path.GetFullPath(path).TrimEnd('/', '\\');
            var parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent) || parent == full)
                return null;
            parent = ResolveDir(parent);
            if (parent == null)
                return null;
            var name = Path.GetFileName(full);
            foreach (var d in Directory.GetDirectories(parent))
                if (string.Equals(Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase))
                    return d;
            return null;
        }
    }
}
