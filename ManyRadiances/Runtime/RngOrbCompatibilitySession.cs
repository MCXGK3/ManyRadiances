using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    internal sealed class RngOrbCompatibilitySession
    {
        private const BindingFlags AllInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly ModuleContext _context;
        private readonly Dictionary<int, MonoBehaviour> _installedOwners =
            new Dictionary<int, MonoBehaviour>();
        private readonly Dictionary<int, GameObject> _touchedOrbs =
            new Dictionary<int, GameObject>();
        private readonly Dictionary<int, OrbPatchState> _patchedOrbs =
            new Dictionary<int, OrbPatchState>();
        private readonly List<GameObject> _pendingDestruction = new List<GameObject>();
        private string _failure;
        private int _configuredCount;
        private int _destroyRequestCount;

        internal RngOrbCompatibilitySession(ModuleContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        internal void BeginActivation()
        {
            Cleanup("reactivation preflight");
            _installedOwners.Clear();
            _patchedOrbs.Clear();
            _touchedOrbs.Clear();
            _pendingDestruction.RemoveAll(value => value == null);
            _failure = null;
            _configuredCount = 0;
            _destroyRequestCount = 0;
        }

        internal void Install(MonoBehaviour owner)
        {
            if (owner == null || !string.Equals(owner.GetType().FullName, "any1", StringComparison.Ordinal))
                throw new InvalidOperationException("RNG orb proxy received an unexpected owner type");
            int id = owner.GetInstanceID();
            if (_installedOwners.TryGetValue(id, out MonoBehaviour existing) && ReferenceEquals(existing, owner)) return;

            PlayMakerFSM attack = owner.gameObject.LocateMyFSM("Attack Commands");
            if (attack == null || !HasState(attack, "Spawn Fireball") || !HasState(attack, "FinalOrb Pause"))
                throw new InvalidOperationException("Absolute Radiance orb FSM states were not found");

            RngOrbController controller = new RngOrbController(this, owner, attack);
            int afterPoolSpawn = ActionIndex(attack, "Spawn Fireball", typeof(SpawnObjectFromGlobalPool)) + 1;
            if (afterPoolSpawn < 1)
                throw new InvalidOperationException("Spawn Fireball had no SpawnObjectFromGlobalPool action");
            attack.InsertCustomAction("Spawn Fireball", controller.ApplySpawnedOrb, afterPoolSpawn);
            attack.InsertCustomAction("FinalOrb Pause", controller.PrepareFinalOrb, 1);
            _installedOwners[id] = owner;
            _context.Log.InfoOnce($"rng.orb.install.{id}",
                $"Installed host-managed RNG orb controller on {owner.name}; size is applied immediately and each touched orb is excluded from the global pool");
        }

        internal void TrackAndPatch(GameObject orb, PlayMakerFSM orbControl, PlayMakerFSM finalControl, bool finalPhase)
        {
            if (orb == null || orbControl == null) throw new InvalidOperationException("Spawned Radiant Orb was incomplete");
            int id = orb.GetInstanceID();
            _touchedOrbs[id] = orb;
            if (!_patchedOrbs.TryGetValue(id, out OrbPatchState patch) || !ReferenceEquals(patch.Orb, orb))
            {
                patch = new OrbPatchState(orb);
                _patchedOrbs[id] = patch;
            }

            if (!patch.RecyclePatched)
            {
                orbControl.InsertCustomAction("Recycle", () => DestroyTouched(orb, "Orb Control/Recycle"), 0);
                patch.RecyclePatched = true;
            }
            if (finalPhase && !patch.DissipatePatched)
            {
                orbControl.InsertCustomAction("Dissipate", () => DestroyTouched(orb, "Orb Control/Dissipate"), 1);
                patch.DissipatePatched = true;
            }
            if (finalPhase && finalControl != null && !patch.FinalRecyclePatched)
            {
                finalControl.InsertCustomAction("Recycle", () => DestroyTouched(orb, "Final Control/Recycle"), 0);
                patch.FinalRecyclePatched = true;
            }
            _configuredCount++;
        }

        internal void LogConfigured(float size, float speed, int damage)
        {
            _context.Log.InfoOnce("rng.orb.first-configured",
                $"First RNG orb synchronized immediately: size={size:F3}, speedMax={speed:F3}, damage={damage}");
        }

        internal bool TryDestroyTouched(
            GameObject gameObject, UObject target, float delay, bool immediate,
            bool allowDestroyingAssets, string reason)
        {
            if (!IsTouched(gameObject)) return false;
            RemovePoolReferences(gameObject, out _, out _);
            if (!_pendingDestruction.Any(value => ReferenceEquals(value, gameObject)))
                _pendingDestruction.Add(gameObject);
            _destroyRequestCount++;
            if (target == null) return true;
            if (immediate) UObject.DestroyImmediate(target, allowDestroyingAssets);
            else if (delay > 0f) UObject.Destroy(target, delay);
            else UObject.Destroy(target);
            return true;
        }

        internal void Cleanup(string reason)
        {
            GameObject[] candidates = _touchedOrbs.Values
                .Concat(_pendingDestruction)
                .Where(value => !ReferenceEquals(value, null))
                .Distinct(ReferenceComparer<GameObject>.Instance)
                .ToArray();
            int spawnedRemoved = 0;
            int pooledRemoved = 0;
            int scheduled = 0;
            foreach (GameObject orb in candidates)
            {
                RemovePoolReferences(orb, out int spawned, out int pooled);
                spawnedRemoved += spawned;
                pooledRemoved += pooled;
                if (orb != null)
                {
                    UObject.Destroy(orb);
                    scheduled++;
                }
                if (!_pendingDestruction.Any(value => ReferenceEquals(value, orb)))
                    _pendingDestruction.Add(orb);
            }
            if (candidates.Length > 0 || _configuredCount > 0)
                _context.Log.Info(
                    $"RNG orb cleanup ({reason}): configured={_configuredCount}, touched={candidates.Length}, " +
                    $"spawnedPoolRefs={spawnedRemoved}, pooledRefs={pooledRemoved}, destroyScheduled={scheduled}, " +
                    $"runtimeDestroyRequests={_destroyRequestCount}");
        }

        internal void AppendAudit(ModuleAuditResult result)
        {
            if (result == null) return;
            _pendingDestruction.RemoveAll(value => value == null);
            int poolReferences = _pendingDestruction.Sum(CountPoolReferences);
            if (!string.IsNullOrEmpty(_failure)) result.Add("RNG orb compatibility failure: " + _failure);
            if (poolReferences > 0)
                result.Add($"Global ObjectPool still references {poolReferences} RNG-touched Radiant Orb instance(s)");
            if (_pendingDestruction.Count > 0)
                result.Add($"{_pendingDestruction.Count} RNG-touched Radiant Orb instance(s) remained alive after cleanup");
        }

        internal void RecordFailure(string operation, Exception exception)
        {
            string detail = operation + ": " + (exception?.Message ?? "unknown error");
            if (string.IsNullOrEmpty(_failure)) _failure = detail;
            _context.Log.ErrorLimited("rng.orb.compatibility", exception ?? new InvalidOperationException(detail), operation);
        }

        private void DestroyTouched(GameObject orb, string reason)
        {
            TryDestroyTouched(orb, orb, 0f, false, false, reason);
        }

        private bool IsTouched(GameObject gameObject)
        {
            if (gameObject == null) return false;
            return _touchedOrbs.TryGetValue(gameObject.GetInstanceID(), out GameObject tracked) &&
                   ReferenceEquals(tracked, gameObject);
        }

        private static bool HasState(PlayMakerFSM fsm, string stateName) =>
            fsm?.FsmStates?.Any(state => string.Equals(state.Name, stateName, StringComparison.Ordinal)) == true;

        private static int ActionIndex(PlayMakerFSM fsm, string stateName, Type actionType)
        {
            FsmState state = fsm?.FsmStates?.FirstOrDefault(value =>
                string.Equals(value.Name, stateName, StringComparison.Ordinal));
            if (state?.Actions == null) return -1;
            for (int index = 0; index < state.Actions.Length; index++)
                if (state.Actions[index] != null && actionType.IsInstanceOfType(state.Actions[index])) return index;
            return -1;
        }

        private static ObjectPool CurrentPool => typeof(ObjectPool).GetField("_instance",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as ObjectPool;

        private static IDictionary PoolDictionary(string name) => CurrentPool?.GetType().GetField(
            name, AllInstance)?.GetValue(CurrentPool) as IDictionary;

        private static void RemovePoolReferences(GameObject instance, out int spawnedRemoved, out int pooledRemoved)
        {
            spawnedRemoved = 0;
            pooledRemoved = 0;
            if (ReferenceEquals(instance, null)) return;
            IDictionary spawned = PoolDictionary("spawnedObjects");
            foreach (DictionaryEntry entry in Snapshot(spawned))
            {
                if (!ReferenceEquals(entry.Key, instance)) continue;
                spawned.Remove(entry.Key);
                spawnedRemoved++;
            }
            IDictionary pooled = PoolDictionary("pooledObjects");
            foreach (DictionaryEntry entry in Snapshot(pooled))
            {
                if (!(entry.Value is IList list)) continue;
                for (int index = list.Count - 1; index >= 0; index--)
                    if (ReferenceEquals(list[index], instance))
                    {
                        list.RemoveAt(index);
                        pooledRemoved++;
                    }
            }
        }

        private static int CountPoolReferences(GameObject instance)
        {
            if (ReferenceEquals(instance, null)) return 0;
            int count = Snapshot(PoolDictionary("spawnedObjects")).Count(entry => ReferenceEquals(entry.Key, instance));
            foreach (DictionaryEntry entry in Snapshot(PoolDictionary("pooledObjects")))
                if (entry.Value is IList list)
                    for (int index = 0; index < list.Count; index++)
                        if (ReferenceEquals(list[index], instance)) count++;
            return count;
        }

        private static DictionaryEntry[] Snapshot(IDictionary dictionary)
        {
            if (dictionary == null) return Array.Empty<DictionaryEntry>();
            List<DictionaryEntry> entries = new List<DictionaryEntry>(dictionary.Count);
            IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
            while (enumerator.MoveNext()) entries.Add(enumerator.Entry);
            return entries.ToArray();
        }

        private sealed class OrbPatchState
        {
            internal OrbPatchState(GameObject orb) { Orb = orb; }
            internal GameObject Orb { get; }
            internal bool RecyclePatched { get; set; }
            internal bool DissipatePatched { get; set; }
            internal bool FinalRecyclePatched { get; set; }
        }

        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            internal static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
            public bool Equals(T left, T right) => ReferenceEquals(left, right);
            public int GetHashCode(T value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        }
    }
}
