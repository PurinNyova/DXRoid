// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Xml;
using System.Xml.Serialization;

namespace PortRuntime
{
    /// <summary>
    /// DataManager.Deserialize builds a new XmlSerializer for each of ~17k data files. The game's Mono System.Xml caches
    /// the type mapping; the IL2CPP (unityaot) one rebuilds it by reflection every time. ILPatcher routes that one
    /// constructor call here, and its XmlDocument.Load call to <see cref="Load"/>.
    /// </summary>
    public static class PortXml
    {
        // DataManager deserializes tables concurrently, so keep each worker's serializers private.
        [ThreadStatic] private static Dictionary<Type, XmlSerializer> _cache;

        public static XmlSerializer Serializer(Type type)
        {
            var cache = _cache ?? (_cache = new Dictionary<Type, XmlSerializer>());
            XmlSerializer s;
            if (!cache.TryGetValue(type, out s))
                cache[type] = s = new XmlSerializer(type);
            return s;
        }

        public static void Load(XmlDocument doc, string path)
        {
            var copy = PortCache.Copy(path);
            if (copy != null)
                try { doc.Load(copy); return; }
                catch (Exception) { } // an unreadable copy falls back to the original, which throws its own error
            doc.Load(path);
        }
    }
}
