using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// PURITY and Sunset retain spawned projectiles in instance lists after Unity has destroyed
    /// or recycled them. Run before their default-order FixedUpdate methods and remove only fake-null
    /// Unity objects; live objects and non-Unity list values are untouched.
    /// </summary>
    [DefaultExecutionOrder(-32000)]
    internal sealed class RotaelisAttackListGuard : MonoBehaviour
    {
        private readonly Dictionary<Type, FieldInfo[]> _fieldCache =
            new Dictionary<Type, FieldInfo[]>();
        private readonly HashSet<string> _reportedFields =
            new HashSet<string>(StringComparer.Ordinal);
        private Assembly _moduleAssembly;
        private ModuleLog _log;

        public void Configure(Assembly moduleAssembly, ModuleLog log)
        {
            _moduleAssembly = moduleAssembly;
            _log = log;
            enabled = moduleAssembly != null;
        }

        private void FixedUpdate()
        {
            if (_moduleAssembly == null) return;
            foreach (MonoBehaviour behaviour in GetComponents<MonoBehaviour>())
            {
                if (behaviour == null || ReferenceEquals(behaviour, this) ||
                    behaviour.GetType().Assembly != _moduleAssembly) continue;
                Sanitize(behaviour);
            }
        }

        private void Sanitize(MonoBehaviour behaviour)
        {
            Type type = behaviour.GetType();
            if (!_fieldCache.TryGetValue(type, out FieldInfo[] fields))
            {
                fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                        BindingFlags.NonPublic)
                    .Where(field => typeof(IList).IsAssignableFrom(field.FieldType) &&
                                    !field.FieldType.IsArray)
                    .ToArray();
                _fieldCache[type] = fields;
            }

            foreach (FieldInfo field in fields)
            {
                IList list;
                try { list = field.GetValue(behaviour) as IList; }
                catch (Exception) { continue; }
                if (list == null || list.IsFixedSize || list.IsReadOnly) continue;

                int removed = RemoveDestroyedUnityObjects(list);
                if (removed <= 0) continue;
                string key = type.FullName + "::" + field.Name;
                if (_reportedFields.Add(key))
                    _log?.Warn($"Removed {removed} stale projectile reference(s) from {key}");
            }
        }

        private static int RemoveDestroyedUnityObjects(IList list)
        {
            int removed = 0;
            for (int index = list.Count - 1; index >= 0; index--)
            {
                object item;
                try { item = list[index]; }
                catch (Exception) { continue; }
                if (!(item is UnityEngine.Object unityObject) || unityObject != null) continue;
                try
                {
                    list.RemoveAt(index);
                    removed++;
                }
                catch (Exception) { }
            }
            return removed;
        }
    }
}
