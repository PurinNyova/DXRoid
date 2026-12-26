// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PortRuntime
{
    /// <summary>
    /// Loads every asset bundle in the background, and at once any bundle the game asks for before its turn.
    /// Unity refuses to load a bundle twice, so each one is waiting, loading or done. Main thread only.
    /// </summary>
    internal sealed class BundleLoader<TBundle, TRequest> where TBundle : class where TRequest : class
    {
        private readonly IDictionary<string, TBundle> _loaded;
        private readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        private readonly Queue<string> _waiting;
        private readonly Dictionary<string, TRequest> _loading = new Dictionary<string, TRequest>();
        private readonly HashSet<string> _started = new HashSet<string>();
        private readonly Func<string, TRequest> _begin;
        private readonly Func<TRequest, bool> _isDone;
        private readonly Func<TRequest, TBundle> _finish;
        private readonly Func<string, TBundle> _load;
        private readonly Func<string, string[]> _dependencies;

        /// <param name="finish">Returns the bundle, blocking if the request is still running.</param>
        /// <param name="dependencies">All direct and indirect dependencies of a bundle name.</param>
        public BundleLoader(IEnumerable<string> names, IDictionary<string, TBundle> loaded, Func<string, TRequest> begin,
            Func<TRequest, bool> isDone, Func<TRequest, TBundle> finish, Func<string, TBundle> load, Func<string, string[]> dependencies)
        {
            _loaded = loaded;
            _begin = begin;
            _isDone = isDone;
            _finish = finish;
            _load = load;
            _dependencies = dependencies;
            foreach (var name in names)
                _names[Key(name)] = name;
            _waiting = new Queue<string>(_names.Keys);
        }

        /// <summary>Call once per frame. Returns false when every bundle is loaded.</summary>
        public bool Update(int slots)
        {
            foreach (var key in _loading.Where(p => _isDone(p.Value)).Select(p => p.Key).ToList())
                Finish(key);
            while (_loading.Count < slots && _waiting.Count > 0)
            {
                var key = _waiting.Dequeue();
                if (!_started.Add(key))
                    continue;
                var request = _begin(_names[key]);
                if (request != null)
                    _loading[key] = request;
            }
            return _loading.Count > 0 || _waiting.Count > 0;
        }

        /// <summary>An asset with a dependency that is not loaded yet would stay broken, so those load too.</summary>
        public void Require(string key)
        {
            string name;
            if (!_names.TryGetValue(key, out name))
                return;
            foreach (var dependency in _dependencies(name))
                LoadNow(Key(dependency));
            LoadNow(key);
        }

        private void LoadNow(string key)
        {
            string name;
            if (_loading.ContainsKey(key))
                Finish(key);
            else if (_names.TryGetValue(key, out name) && _started.Add(key))
                Store(key, _load(name));
        }

        private void Finish(string key)
        {
            var request = _loading[key];
            _loading.Remove(key);
            Store(key, _finish(request));
        }

        // An unreadable bundle stays out of the table, so the game shows its placeholder image.
        private void Store(string key, TBundle bundle)
        {
            if (bundle != null)
                _loaded[key] = bundle;
        }

        // Same key as AssetBundleManager.OnSucess.
        private static string Key(string name)
        {
            name = name.ToLower();
            var extension = Path.GetExtension(name);
            return extension.Length == 0 ? name : name.Replace(extension, "");
        }
    }
}