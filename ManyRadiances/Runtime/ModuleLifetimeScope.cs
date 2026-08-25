using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public enum DdolOwnership
    {
        Owned,
        SharedPreload,
        External,
        Unknown
    }

    public sealed class ModuleLifetimeScope
    {
        private readonly string _moduleId;
        private readonly ModuleLog _log;
        private readonly List<Action> _cleanupActions = new List<Action>();
        private readonly List<MonoBehaviour> _behaviours = new List<MonoBehaviour>();
        private readonly List<GameObject> _ownedObjects = new List<GameObject>();
        private readonly List<TrackedCoroutine> _coroutines = new List<TrackedCoroutine>();
        private readonly List<AssetBundle> _assetBundles = new List<AssetBundle>();
        private readonly List<StaticFieldSnapshot> _staticSnapshots = new List<StaticFieldSnapshot>();
        private readonly FsmSnapshotStore _fsmSnapshots;
        private readonly InstanceFieldSnapshotStore _instanceSnapshots;
        private readonly PlayerDataMutationTracker _playerDataMutations;
        private readonly ExternalMutationGuard _externalMutationGuard;
        private readonly RigidbodyMutationTracker _rigidbodyMutations;
        private readonly Dictionary<int, DdolRecord> _ddolObjects = new Dictionary<int, DdolRecord>();
        private readonly List<string> _cleanupFailures = new List<string>();
        private HashSet<int> _ddolBaseline = new HashSet<int>();

        internal ModuleLifetimeScope(string moduleId, ModuleLog log)
        {
            _moduleId = moduleId;
            _log = log;
            _fsmSnapshots = new FsmSnapshotStore(log);
            _instanceSnapshots = new InstanceFieldSnapshotStore(log);
            _playerDataMutations = new PlayerDataMutationTracker(log);
            _externalMutationGuard = new ExternalMutationGuard(log);
            _rigidbodyMutations = new RigidbodyMutationTracker(log);
        }

        public bool IsBlocked { get; private set; }
        public IReadOnlyCollection<DdolRecord> DdolObjects => _ddolObjects.Values;
        public IReadOnlyList<GameObject> OwnedObjects => _ownedObjects;
        public IReadOnlyList<MonoBehaviour> Behaviours => _behaviours;
        public IReadOnlyList<string> CleanupFailures => _cleanupFailures;
        internal ModuleLog Log => _log;

        public void BeginActivationSnapshot()
        {
            IsBlocked = false;
            _cleanupFailures.Clear();
            _behaviours.RemoveAll(value => value == null);
            foreach (int key in _ddolObjects.Where(pair => pair.Value.GameObject == null)
                         .Select(pair => pair.Key).ToArray())
                _ddolObjects.Remove(key);
            _externalMutationGuard.BeginActivation();
            _ddolBaseline = new HashSet<int>(FindDdolRoots().Select(root => root.GetInstanceID()));
            _log.Info($"Captured DDOL baseline with {_ddolBaseline.Count} root object(s)");
        }

        public void CompleteActivationSnapshot(IEnumerable<Assembly> moduleAssemblies, bool scanDdol = true)
        {
            HashSet<Assembly> ownedAssemblies = new HashSet<Assembly>(moduleAssemblies ?? Enumerable.Empty<Assembly>());
            if (scanDdol)
            {
                foreach (GameObject root in FindDdolRoots())
                {
                    int id = root.GetInstanceID();
                    if (_ddolBaseline.Contains(id) || _ddolObjects.ContainsKey(id)) continue;
                    bool hasModuleBehaviour = root.GetComponentsInChildren<MonoBehaviour>(true)
                        .Any(component => component != null && ownedAssemblies.Contains(component.GetType().Assembly));
                    TrackDdol(root, hasModuleBehaviour ? DdolOwnership.Owned : DdolOwnership.Unknown, "activation snapshot");
                }
            }

            foreach (MonoBehaviour behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
                if (behaviour != null && ownedAssemblies.Contains(behaviour.GetType().Assembly) && !_behaviours.Contains(behaviour))
                    _behaviours.Add(behaviour);
            _log.Info($"Activation ownership: {_behaviours.Count} behaviour(s), {_ddolObjects.Count} DDOL object(s), " +
                      $"ddolScan={scanDdol}");
        }

        public void BlockCallbacks()
        {
            IsBlocked = true;
            _log.Info("Blocked new module callbacks");
        }

        public void TrackCleanup(Action cleanup)
        {
            if (cleanup != null) _cleanupActions.Add(cleanup);
        }

        public T TrackBehaviour<T>(T behaviour) where T : MonoBehaviour
        {
            if (behaviour != null && !_behaviours.Contains(behaviour)) _behaviours.Add(behaviour);
            return behaviour;
        }

        public GameObject TrackOwnedObject(GameObject gameObject)
        {
            if (gameObject != null && !_ownedObjects.Contains(gameObject)) _ownedObjects.Add(gameObject);
            return gameObject;
        }

        public Coroutine TrackCoroutine(MonoBehaviour owner, Coroutine coroutine)
        {
            if (owner != null && coroutine != null) _coroutines.Add(new TrackedCoroutine(owner, coroutine));
            return coroutine;
        }

        public AssetBundle TrackAssetBundle(AssetBundle assetBundle)
        {
            if (assetBundle != null && !_assetBundles.Contains(assetBundle)) _assetBundles.Add(assetBundle);
            return assetBundle;
        }

        public void TrackDdol(GameObject gameObject, DdolOwnership ownership, string source)
        {
            if (gameObject == null) return;
            GameObject root = gameObject.transform.root.gameObject;
            int id = root.GetInstanceID();
            if (_ddolObjects.TryGetValue(id, out DdolRecord existing))
            {
                if (existing.Ownership != DdolOwnership.SharedPreload && ownership == DdolOwnership.Owned)
                    existing.Ownership = DdolOwnership.Owned;
                return;
            }
            _ddolObjects[id] = new DdolRecord(root, ownership, source);
            _log.Info($"Tracked DDOL '{root.name}' as {ownership} ({source})");
        }

        public void CaptureConfiguredStaticFields(Assembly assembly, IEnumerable<string> selectors)
        {
            foreach (string selector in selectors ?? Enumerable.Empty<string>())
            {
                if (!TryResolveStaticField(assembly, selector, out FieldInfo field, out string error))
                {
                    _log.Warn(error);
                    continue;
                }

                try
                {
                    _staticSnapshots.Add(new StaticFieldSnapshot(field, field.GetValue(null)));
                }
                catch (Exception exception)
                {
                    _log.Error(exception, $"Snapshot static field {selector}");
                }
            }
        }

        public bool CaptureConfiguredFsmSnapshots(IEnumerable<string> selectors) =>
            _fsmSnapshots.Capture(selectors);

        public bool CaptureConfiguredInstanceFields(IEnumerable<string> selectors) =>
            _instanceSnapshots.Capture(selectors);

        internal void SetTrackedPlayerInvincibility(PlayerData target, bool value) =>
            _playerDataMutations.SetInvincibility(target, value);

        internal void SetTrackedHazardRespawn(PlayerData target, Vector3 position, bool facingRight) =>
            _playerDataMutations.SetHazardRespawn(target, position, facingRight);

        internal void SetTrackedHazardRespawn(PlayerData target, HazardRespawnMarker marker) =>
            _playerDataMutations.SetHazardRespawn(target, marker);

        public bool RestoreTrackedPlayerDataMutations()
        {
            bool restored = _playerDataMutations.Restore();
            if (!restored && !_cleanupFailures.Contains("One or more tracked PlayerData mutations failed to restore"))
                _cleanupFailures.Add("One or more tracked PlayerData mutations failed to restore");
            return restored;
        }

        internal void DestroyFromModule(
            Assembly caller, UObject target, float delay, bool immediate, bool allowDestroyingAssets) =>
            _externalMutationGuard.Destroy(caller, target, delay, immediate, allowDestroyingAssets);

        internal void SendFsmEventFromModule(PlayMakerFSM fsm, string eventName) =>
            _externalMutationGuard.SendFsmEvent(fsm, eventName);

        internal void SetTrackedRigidbodyGravity(Rigidbody2D body, float value) =>
            _rigidbodyMutations.SetGravityScale(body, value);

        internal void SetTrackedRigidbodyVelocity(Rigidbody2D body, Vector2 value) =>
            _rigidbodyMutations.SetVelocity(body, value);

        public bool RestoreTrackedRigidbodyMutations()
        {
            bool restored = _rigidbodyMutations.Restore();
            if (!restored && !_cleanupFailures.Contains("One or more tracked Rigidbody2D mutations failed to restore"))
                _cleanupFailures.Add("One or more tracked Rigidbody2D mutations failed to restore");
            return restored;
        }

        public void DisableBehavioursAndStopCoroutines()
        {
            foreach (TrackedCoroutine tracked in _coroutines)
                if (tracked.Owner != null)
                    tracked.Owner.StopCoroutine(tracked.Coroutine);
            _coroutines.Clear();

            foreach (MonoBehaviour behaviour in _behaviours)
                if (behaviour != null)
                    behaviour.enabled = false;
            _log.Info("Stopped tracked coroutines and disabled module behaviours");
        }

        public void RunSupplementalCleanup(ModuleContext context)
        {
            foreach (Action cleanup in Enumerable.Reverse(_cleanupActions).ToArray())
            {
                try { cleanup(); }
                catch (Exception exception)
                {
                    _cleanupFailures.Add("Supplemental cleanup action failed: " + exception.Message);
                    _log.Error(exception, "Supplemental cleanup action");
                }
            }
            _cleanupActions.Clear();

            RemoveModuleObjectPools(context);
            RemoveAllModuleBehaviours(context);
            RemoveConfiguredComponents(context);
            DestroyConfiguredDdol(context.Manifest.Cleanup?.DestroyDdolSelectors);
            DestroyOwnedObjects();
            if (!_fsmSnapshots.Restore()) _cleanupFailures.Add("One or more FSM snapshots failed to restore");
            if (!_instanceSnapshots.Restore()) _cleanupFailures.Add("One or more instance fields failed to restore");
            RestoreTrackedPlayerDataMutations();
            RestoreTrackedRigidbodyMutations();
            if (!RestoreStaticFields()) _cleanupFailures.Add("One or more static fields failed to restore");
            ReleaseAssetBundles();
        }

        internal int FinalizeDeferredDestruction(ModuleContext context)
        {
            int destroyed = 0;
            foreach (DdolRecord record in _ddolObjects.Values.ToArray())
                if (record.Ownership == DdolOwnership.Owned && record.GameObject != null)
                    destroyed += DestroyImmediate(record.GameObject, "owned DDOL root");
            foreach (GameObject gameObject in _ownedObjects.ToArray())
                if (gameObject != null)
                    destroyed += DestroyImmediate(gameObject, "tracked owned object");
            _ownedObjects.Clear();

            if (context != null)
            {
                MonoBehaviour[] behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                    .Where(value => value != null && context.OwnsAssembly(value.GetType().Assembly))
                    .ToArray();
                foreach (MonoBehaviour behaviour in behaviours)
                    destroyed += DestroyImmediate(behaviour, "module Behaviour " + behaviour.GetType().FullName);
            }
            if (destroyed > 0)
                _log.Info($"Finalized {destroyed} deferred module destruction(s) before synchronous audit");
            return destroyed;
        }

        private int DestroyImmediate(UObject target, string description)
        {
            try
            {
                UObject.DestroyImmediate(target);
                return 1;
            }
            catch (Exception exception)
            {
                string failure = $"Could not immediately destroy {description}: {exception.Message}";
                _cleanupFailures.Add(failure);
                _log.Error(exception, failure);
                return 0;
            }
        }

        private void RemoveModuleObjectPools(ModuleContext context)
        {
            if (context?.Assembly == null) return;
            try
            {
                IDictionary pooled = GetObjectPoolDictionary("pooledObjects");
                IDictionary spawned = GetObjectPoolDictionary("spawnedObjects");
                List<GameObject> prefabs = new List<GameObject>();

                foreach (DictionaryEntry entry in SnapshotEntries(spawned))
                {
                    GameObject instance = entry.Key as GameObject;
                    GameObject prefab = entry.Value as GameObject;
                    if (!HasModuleBehaviour(instance, context) && !HasModuleBehaviour(prefab, context)) continue;
                    AddReference(prefabs, prefab);
                    if (instance != null) UObject.Destroy(instance);
                    spawned.Remove(entry.Key);
                }

                foreach (DictionaryEntry entry in SnapshotEntries(pooled))
                {
                    GameObject prefab = entry.Key as GameObject;
                    bool owned = HasModuleBehaviour(prefab, context);
                    if (!owned && entry.Value is IEnumerable instances)
                        owned = instances.Cast<object>().Any(value =>
                            value is GameObject gameObject && HasModuleBehaviour(gameObject, context));
                    if (owned) AddReference(prefabs, prefab);
                }

                int pooledDestroyed = 0;
                int spawnedDestroyed = 0;
                foreach (GameObject prefab in prefabs)
                {
                    foreach (DictionaryEntry entry in SnapshotEntries(spawned))
                        if (ReferenceEquals(entry.Value, prefab))
                        {
                            if (entry.Key is GameObject instance && instance != null)
                            {
                                UObject.Destroy(instance);
                                spawnedDestroyed++;
                            }
                            spawned.Remove(entry.Key);
                        }

                    foreach (DictionaryEntry entry in SnapshotEntries(pooled))
                    {
                        if (!ReferenceEquals(entry.Key, prefab)) continue;
                        if (entry.Value is IEnumerable instances)
                            foreach (object value in instances.Cast<object>().ToArray())
                                if (value is GameObject gameObject && gameObject != null)
                                {
                                    UObject.Destroy(gameObject);
                                    pooledDestroyed++;
                                }
                        pooled.Remove(entry.Key);
                        break;
                    }
                }
                if (prefabs.Count > 0)
                    _log.Info($"Removed module-owned ObjectPool entries: prefabs={prefabs.Count}, " +
                              $"pooled={pooledDestroyed}, spawned={spawnedDestroyed}");
            }
            catch (Exception exception)
            {
                string failure = "Module ObjectPool cleanup failed: " + exception.Message;
                _cleanupFailures.Add(failure);
                _log.Error(exception, "Remove module-owned ObjectPool entries");
            }
        }

        private void RemoveAllModuleBehaviours(ModuleContext context)
        {
            MonoBehaviour[] behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                .Where(value => value != null && context.OwnsAssembly(value.GetType().Assembly))
                .ToArray();
            foreach (MonoBehaviour behaviour in behaviours)
            {
                try
                {
                    behaviour.enabled = false;
                    UObject.Destroy(behaviour);
                }
                catch (Exception exception)
                {
                    _cleanupFailures.Add($"Could not remove {behaviour.GetType().FullName}: {exception.Message}");
                    _log.Error(exception, $"Remove module Behaviour {behaviour.GetType().FullName}");
                }
            }
            if (behaviours.Length > 0)
                _log.Info($"Removed {behaviours.Length} Behaviour component(s) owned by the module assembly");
        }

        private static IDictionary GetObjectPoolDictionary(string fieldName)
        {
            ObjectPool pool = typeof(ObjectPool).GetField("_instance",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as ObjectPool;
            return pool?.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(pool) as IDictionary;
        }

        private static DictionaryEntry[] SnapshotEntries(IDictionary dictionary)
        {
            if (dictionary == null) return Array.Empty<DictionaryEntry>();
            List<DictionaryEntry> result = new List<DictionaryEntry>(dictionary.Count);
            IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
            while (enumerator.MoveNext()) result.Add(enumerator.Entry);
            return result.ToArray();
        }

        private static bool HasModuleBehaviour(GameObject gameObject, ModuleContext context) =>
            gameObject != null && gameObject.GetComponentsInChildren<MonoBehaviour>(true)
                .Any(value => value != null && context.OwnsAssembly(value.GetType().Assembly));

        private static void AddReference(List<GameObject> values, GameObject value)
        {
            if (value != null && !values.Any(item => ReferenceEquals(item, value))) values.Add(value);
        }

        private void RemoveConfiguredComponents(ModuleContext context)
        {
            HashSet<string> names = new HashSet<string>(
                context.Manifest.Cleanup?.RemoveComponentTypes ?? new List<string>(),
                StringComparer.Ordinal);
            if (context.Assembly == null || names.Count == 0) return;

            foreach (Component component in Resources.FindObjectsOfTypeAll<Component>())
                if (component != null && context.OwnsAssembly(component.GetType().Assembly) && names.Contains(component.GetType().FullName))
                    UObject.Destroy(component);
        }

        private void DestroyConfiguredDdol(IEnumerable<string> selectors)
        {
            HashSet<string> names = new HashSet<string>(selectors ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (GameObject root in FindDdolRoots())
                if (names.Contains(root.name))
                    TrackDdol(root, DdolOwnership.Owned, "manifest selector");
        }

        private void DestroyOwnedObjects()
        {
            foreach (DdolRecord record in _ddolObjects.Values)
                if (record.Ownership == DdolOwnership.Owned && record.GameObject != null)
                    UObject.Destroy(record.GameObject);
            foreach (GameObject gameObject in _ownedObjects)
                if (gameObject != null)
                    UObject.Destroy(gameObject);
        }

        private bool RestoreStaticFields()
        {
            bool complete = true;
            foreach (StaticFieldSnapshot snapshot in Enumerable.Reverse(_staticSnapshots))
            {
                try
                {
                    object current = snapshot.Field.GetValue(null);
                    if (current is AssetBundle assetBundle && !ReferenceEquals(current, snapshot.Value))
                    {
                        assetBundle.Unload(true);
                        _assetBundles.Remove(assetBundle);
                    }
                    else if (current is UObject unityObject && unityObject != null && !ReferenceEquals(current, snapshot.Value))
                        UObject.Destroy(unityObject);
                    snapshot.Field.SetValue(null, snapshot.Value);
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, $"Restore {snapshot.Field.DeclaringType?.FullName}::{snapshot.Field.Name}");
                }
            }
            _staticSnapshots.Clear();
            return complete;
        }

        private void ReleaseAssetBundles()
        {
            foreach (AssetBundle assetBundle in _assetBundles)
                if (assetBundle != null)
                    assetBundle.Unload(true);
            _assetBundles.Clear();
        }

        private static bool TryResolveStaticField(Assembly assembly, string selector, out FieldInfo field, out string error)
        {
            field = null;
            error = null;
            string[] parts = (selector ?? string.Empty).Split(new[] { "::" }, StringSplitOptions.None);
            if (parts.Length != 2)
            {
                error = $"Invalid static field selector '{selector}', expected Type::Field";
                return false;
            }
            Type type = assembly.GetType(parts[0], false);
            field = type?.GetField(parts[1], BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null)
            {
                error = $"Static field not found: {selector}";
                return false;
            }
            return true;
        }

        internal static IEnumerable<GameObject> FindDdolRoots()
        {
            return Resources.FindObjectsOfTypeAll<GameObject>().Where(gameObject =>
                gameObject != null && gameObject.transform.parent == null && gameObject.scene.IsValid() &&
                string.Equals(gameObject.scene.name, "DontDestroyOnLoad", StringComparison.Ordinal));
        }

        private sealed class TrackedCoroutine
        {
            public TrackedCoroutine(MonoBehaviour owner, Coroutine coroutine) { Owner = owner; Coroutine = coroutine; }
            public MonoBehaviour Owner { get; }
            public Coroutine Coroutine { get; }
        }

        private sealed class StaticFieldSnapshot
        {
            public StaticFieldSnapshot(FieldInfo field, object value) { Field = field; Value = value; }
            public FieldInfo Field { get; }
            public object Value { get; }
        }
    }

    public sealed class DdolRecord
    {
        internal DdolRecord(GameObject gameObject, DdolOwnership ownership, string source)
        {
            GameObject = gameObject;
            Ownership = ownership;
            Source = source;
        }
        public GameObject GameObject { get; }
        public DdolOwnership Ownership { get; internal set; }
        public string Source { get; }
    }

    public static class DdolTrackerProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DontDestroyOnLoad(UObject target)
        {
            UObject.DontDestroyOnLoad(target);
            Assembly caller = Assembly.GetCallingAssembly();
            if (target is GameObject gameObject)
                ModuleLifetimeRegistry.RecordDdol(caller, gameObject);
            else if (target is Component component)
                ModuleLifetimeRegistry.RecordDdol(caller, component.gameObject);
        }
    }

    public static class CoroutineTrackerProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Coroutine StartCoroutine(MonoBehaviour owner, IEnumerator routine)
        {
            Coroutine coroutine = owner.StartCoroutine(routine);
            ModuleLifetimeRegistry.RecordCoroutine(Assembly.GetCallingAssembly(), owner, coroutine);
            return coroutine;
        }
    }

    public static class AssetBundleTrackerProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromMemory(byte[] binary) => Track(AssetBundle.LoadFromMemory(binary), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromMemory(byte[] binary, uint crc) => Track(AssetBundle.LoadFromMemory(binary, crc), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromFile(string path) => Track(AssetBundle.LoadFromFile(path), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromFile(string path, uint crc) => Track(AssetBundle.LoadFromFile(path, crc), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromFile(string path, uint crc, ulong offset) => Track(AssetBundle.LoadFromFile(path, crc, offset), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromStream(Stream stream) => Track(AssetBundle.LoadFromStream(stream), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromStream(Stream stream, uint crc) => Track(AssetBundle.LoadFromStream(stream, crc), Assembly.GetCallingAssembly());
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static AssetBundle LoadFromStream(Stream stream, uint crc, uint bufferSize) =>
            Track(AssetBundle.LoadFromStream(stream, crc, bufferSize), Assembly.GetCallingAssembly());

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static AssetBundle Track(AssetBundle assetBundle, Assembly caller)
        {
            ModuleLifetimeRegistry.RecordAssetBundle(caller, assetBundle);
            return assetBundle;
        }
    }

    internal static class ModuleLifetimeRegistry
    {
        private static readonly Dictionary<Assembly, ModuleLifetimeScope> Scopes =
            new Dictionary<Assembly, ModuleLifetimeScope>();

        public static void Register(Assembly assembly, ModuleLifetimeScope scope)
        {
            if (assembly != null && scope != null) Scopes[assembly] = scope;
        }

        public static void Unregister(Assembly assembly)
        {
            if (assembly != null) Scopes.Remove(assembly);
        }

        internal static bool TryGetScope(Assembly assembly, out ModuleLifetimeScope scope)
        {
            scope = null;
            return assembly != null && Scopes.TryGetValue(assembly, out scope);
        }

        public static void RecordDdol(Assembly assembly, GameObject gameObject)
        {
            if (assembly != null && Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope))
                scope.TrackDdol(gameObject, DdolOwnership.Owned, "instrumented call");
        }

        public static void RecordCoroutine(Assembly assembly, MonoBehaviour owner, Coroutine coroutine)
        {
            if (assembly != null && Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope))
                scope.TrackCoroutine(owner, coroutine);
        }

        public static void RecordAssetBundle(Assembly assembly, AssetBundle assetBundle)
        {
            if (assembly != null && Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope))
                scope.TrackAssetBundle(assetBundle);
        }

        public static bool TrySetPlayerInvincibility(Assembly assembly, PlayerData target, bool value)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SetTrackedPlayerInvincibility(target, value);
            return true;
        }

        public static bool TrySetHazardRespawn(
            Assembly assembly, PlayerData target, Vector3 position, bool facingRight)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SetTrackedHazardRespawn(target, position, facingRight);
            return true;
        }

        public static bool TrySetHazardRespawn(Assembly assembly, PlayerData target, HazardRespawnMarker marker)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SetTrackedHazardRespawn(target, marker);
            return true;
        }

        public static bool TryDestroy(
            Assembly assembly, UObject target, float delay, bool immediate, bool allowDestroyingAssets)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.DestroyFromModule(assembly, target, delay, immediate, allowDestroyingAssets);
            return true;
        }

        public static bool TrySendFsmEvent(Assembly assembly, PlayMakerFSM fsm, string eventName)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SendFsmEventFromModule(fsm, eventName);
            return true;
        }

        public static bool TrySetRigidbodyGravity(Assembly assembly, Rigidbody2D body, float value)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SetTrackedRigidbodyGravity(body, value);
            return true;
        }

        public static bool TrySetRigidbodyVelocity(Assembly assembly, Rigidbody2D body, Vector2 value)
        {
            if (assembly == null || !Scopes.TryGetValue(assembly, out ModuleLifetimeScope scope)) return false;
            scope.SetTrackedRigidbodyVelocity(body, value);
            return true;
        }
    }
}
