using System;
using System.Collections.Generic;
using System.Reflection;

namespace Japensou.NuclearOption.Type12Retro
{
    // Optional integrations may be absent. Cache misses without Harmony's
    // full-type scan/warning, but retry after a late assembly is loaded.
    internal sealed class OptionalTypeCache : IDisposable
    {
        private readonly Dictionary<string, Type> cache = new Dictionary<string, Type>();
        private readonly Func<string, Type> resolve;
        private readonly Func<int> revision;
        private int assemblyRevision;
        private int cachedRevision = -1;
        private readonly bool observesAssemblies;

        internal OptionalTypeCache()
        {
            resolve = FindLoadedType;
            revision = () => System.Threading.Volatile.Read(ref assemblyRevision);
            observesAssemblies = true;
            AppDomain.CurrentDomain.AssemblyLoad += AssemblyLoaded;
        }

        internal OptionalTypeCache(Func<string, Type> resolve, Func<int> revision)
        {
            this.resolve = resolve;
            this.revision = revision;
        }

        internal Type Find(string fullName)
        {
            int current = revision();
            if (cachedRevision != current)
            {
                cache.Clear();
                cachedRevision = current;
            }
            Type type;
            if (!cache.TryGetValue(fullName, out type))
            {
                type = resolve(fullName);
                cache.Add(fullName, type);
            }
            return type;
        }

        private void AssemblyLoaded(object sender, AssemblyLoadEventArgs args)
            => System.Threading.Interlocked.Increment(ref assemblyRevision);

        private static Type FindLoadedType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
        }

        public void Dispose()
        {
            if (observesAssemblies)
                AppDomain.CurrentDomain.AssemblyLoad -= AssemblyLoaded;
            cache.Clear();
        }
    }
}
