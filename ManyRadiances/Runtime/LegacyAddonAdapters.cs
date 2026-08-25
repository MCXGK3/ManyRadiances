using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Modding;
using Satchel;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public abstract class ExactSceneAddonAdapter : ExternalAdapterBase
    {
        private readonly string _id;
        private readonly string _hash;
        private readonly string _entryType;

        protected ExactSceneAddonAdapter(
            LeakAuditor auditor,
            PreloadBroker preloads,
            string id,
            string hash,
            string entryType) : base(auditor, preloads)
        {
            _id = id;
            _hash = hash;
            _entryType = entryType;
        }

        public override string Id => _id;

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!string.Equals(context.Descriptor.Id, _id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(context.Descriptor.SourceSha256, _hash, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", $"{_id} adapter is bound to exact SHA-256 {_hash}");
            if (!string.Equals(context.Manifest.EntryType, _entryType, StringComparison.Ordinal))
                result.AddError("adapter.entry", $"{_id} adapter expects Entry {_entryType}");
            if (context.Manifest.Capabilities?.NeedsCachedPreloadsOnReactivate != true)
                result.AddError("adapter.preloadReuse", $"{_id} requires cached private preloads on every activation");
            ValidateExact(context, result);
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;
            AfterActivate(context);
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            IEnumerator cleanup = Cleanup(context, null);
            while (cleanup.MoveNext()) yield return cleanup.Current;
            AfterCleanup(context);
        }

        protected virtual void ValidateExact(ModuleContext context, ModuleValidationResult result) { }
        protected virtual void AfterActivate(ModuleContext context) { }
        protected virtual void AfterCleanup(ModuleContext context) { }

        protected static bool HasPreload(ModuleContext context, string scene, string objectName) =>
            context.Manifest.Preloads.Any(value => value.Scene == scene && value.ObjectName == objectName);

        protected static FieldInfo Field(Type type, string name) => type?.GetField(name,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        protected static bool DetachEvent(
            Type owner,
            string eventName,
            object target,
            string callbackName,
            ModuleLog log)
        {
            try
            {
                const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance |
                                           BindingFlags.Public | BindingFlags.NonPublic;
                EventInfo eventInfo = owner.GetEvent(eventName, flags);
                MethodInfo callback = target?.GetType().GetMethod(callbackName, flags);
                if (eventInfo?.EventHandlerType == null || callback == null) return false;
                Delegate handler = Delegate.CreateDelegate(eventInfo.EventHandlerType, target, callback, false);
                if (handler == null) return false;
                eventInfo.RemoveEventHandler(null, handler);
                return true;
            }
            catch (Exception exception)
            {
                log.Warn($"Could not explicitly detach {owner.FullName}.{eventName} -> {callbackName}: " +
                         exception.Message);
                return false;
            }
        }
    }

    public sealed class AbskothAdapter : ExactSceneAddonAdapter
    {
        private const string Hash = "aaa9fa5a573ff3fcdd7cadabb34cf47f152bbbd5399f0ebfca2c151f040be59a";

        public AbskothAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(
            auditor, preloads, "abskoth", Hash, "Abskoth.Abskoth") { }

        protected override void ValidateExact(ModuleContext context, ModuleValidationResult result)
        {
            if (!HasPreload(context, "Deepnest_East_16", "Warrior/Ghost Warrior Markoth"))
                result.AddError("adapter.preload", "Abskoth requires its Markoth preload");
            if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains("Abskoth.AbskothBehaviour"))
                result.AddError("adapter.cleanup", "AbskothBehaviour cleanup is required");
        }

        protected override void AfterCleanup(ModuleContext context)
        {
            Type entry = context.Entry.GetType();
            Field(entry, "inAbskothFight")?.SetValue(context.Entry, false);
            Field(entry, "AbskothPhase")?.SetValue(context.Entry, 0);
            Field(entry, "markothPrefab")?.SetValue(context.Entry, null);
            Field(entry, "Instance")?.SetValue(null, null);
            context.Log.Info("Reset Abskoth fight phase, delayed spawn state and private preload reference");
        }
    }

    public sealed class MarmaladeAdapter : ExactSceneAddonAdapter
    {
        private const string Hash = "ae10f2d2b73083b333e038f837a30860b7137dd35f33ec31aa16e644991acae9";
        private readonly Dictionary<int, FireballPatch> _patches = new Dictionary<int, FireballPatch>();
        private On.PlayMakerFSM.hook_OnEnable _managedFsmHook;
        private Func<string, string> _beforeSceneLoad;
        private ModuleContext _activeContext;

        public MarmaladeAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(
            auditor, preloads, "marmalade", Hash, "Marmalade.Marmalade") { }

        protected override void ValidateExact(ModuleContext context, ModuleValidationResult result)
        {
            if (!HasPreload(context, "Fungus3_40_boss", "Warrior/Ghost Warrior Marmu"))
                result.AddError("adapter.preload", "Marmalade requires its Marmu preload");
            if (!context.Manifest.Cleanup.ResetStaticFields.Contains("Marmalade.Marmalade::marmuPrefab"))
                result.AddError("adapter.cleanup", "Marmalade marmuPrefab restoration is required");
        }

        protected override void AfterActivate(ModuleContext context)
        {
            bool detached = DetachEvent(
                typeof(On.PlayMakerFSM), "OnEnable", context.Entry, "editFSM", context.Log);
            if (!detached)
                throw new InvalidOperationException(
                    "Marmalade editFSM was registered but could not be detached; refusing an unsafe activation");
            InstallManagedLifecycle(context);
            context.Log.Info($"Marmalade upstream editFSM detached={detached}; " +
                             "MR now owns exact Spawn Fireball action restoration");
            context.Log.Warn(
                "Crash risk active: Marmalade creates one complete Marmu boss for every replaced fireball spawn " +
                "and the upstream module has no count cap; high-rate combinations such as Any Radiance 2 may stall or crash.");
        }

        protected override void AfterCleanup(ModuleContext context) =>
            context.Log.Info("Removed MR-owned Marmalade FSM hook, restored injected fireball actions, " +
                             "and restored the static Marmu preload reference");

        private void InstallManagedLifecycle(ModuleContext context)
        {
            UninstallManagedHooks();
            _activeContext = context;
            _managedFsmHook = OnFsmEnable;
            _beforeSceneLoad = BeforeSceneLoad;
            On.PlayMakerFSM.OnEnable += _managedFsmHook;
            ModHooks.BeforeSceneLoadHook += _beforeSceneLoad;
            context.Lifetime.TrackCleanup(() => CleanupManagedLifecycle(context, "module cleanup"));
        }

        private void UninstallManagedHooks()
        {
            if (_managedFsmHook != null)
            {
                On.PlayMakerFSM.OnEnable -= _managedFsmHook;
                _managedFsmHook = null;
            }
            if (_beforeSceneLoad != null)
            {
                ModHooks.BeforeSceneLoadHook -= _beforeSceneLoad;
                _beforeSceneLoad = null;
            }
            _activeContext = null;
        }

        private string BeforeSceneLoad(string targetScene)
        {
            if (string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                    SwitchCoordinator.RadianceScene,
                    StringComparison.Ordinal))
                RestorePatches(_activeContext, $"BeforeSceneLoad -> {targetScene}");
            return targetScene;
        }

        private void OnFsmEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            orig(self);
            ModuleContext context = _activeContext;
            if (context == null || context.IsCallbacksBlocked || self == null || self.gameObject == null ||
                !string.Equals(self.gameObject.scene.name, SwitchCoordinator.RadianceScene,
                    StringComparison.Ordinal) ||
                !string.Equals(self.gameObject.name, "Absolute Radiance", StringComparison.Ordinal) ||
                !string.Equals(self.FsmName, "Attack Commands", StringComparison.Ordinal)) return;
            try { PatchFireball(context, self); }
            catch (Exception exception) { context.Log.Error(exception, "Patch Marmalade Spawn Fireball action"); }
        }

        private void PatchFireball(ModuleContext context, PlayMakerFSM fsm)
        {
            int id = fsm.GetInstanceID();
            if (_patches.ContainsKey(id)) return;
            FsmState state = fsm.FsmStates?.FirstOrDefault(value => value.Name == "Spawn Fireball");
            if (state?.Actions == null || state.Actions.Length <= 1)
                throw new InvalidOperationException("Absolute Radiance/Attack Commands/Spawn Fireball action 1 is missing");

            FsmStateAction original = state.Actions[1];
            Type actionType = context.Assembly.GetType("Marmalade.spawnMarmuOrb", true, false);
            FsmStateAction replacement = Activator.CreateInstance(
                actionType, new object[] { fsm }) as FsmStateAction;
            if (replacement == null)
                throw new InvalidOperationException("Could not create Marmalade.spawnMarmuOrb");
            state.RemoveAction(1);
            state.InsertAction(replacement, 1);
            _patches[id] = new FireballPatch(fsm, state, original, replacement);
            context.Log.Info($"Patched Marmalade fireball action for sceneHandle={fsm.gameObject.scene.handle}; " +
                             $"fsm={id}; original={original?.GetType().FullName ?? "null"}; " +
                             $"replacement={replacement.GetType().FullName}");
        }

        private void CleanupManagedLifecycle(ModuleContext context, string reason)
        {
            RestorePatches(context, reason);
            UninstallManagedHooks();
        }

        private void RestorePatches(ModuleContext context, string reason)
        {
            int restored = 0;
            int removedOnly = 0;
            foreach (FireballPatch patch in _patches.Values.ToArray())
            {
                FsmStateAction[] actions = patch.State?.Actions;
                int index = actions == null ? -1 : Array.IndexOf(actions, patch.Replacement);
                if (index < 0) continue;
                patch.State.RemoveAction(index);
                if (patch.Original != null)
                {
                    patch.State.InsertAction(patch.Original, index);
                    restored++;
                }
                else removedOnly++;
            }
            context?.Log.Info($"Marmalade action cleanup ({reason}): tracked={_patches.Count}; " +
                              $"restored={restored}; removedOnly={removedOnly}");
            _patches.Clear();
        }

        private sealed class FireballPatch
        {
            internal FireballPatch(
                PlayMakerFSM fsm,
                FsmState state,
                FsmStateAction original,
                FsmStateAction replacement)
            {
                Fsm = fsm;
                State = state;
                Original = original;
                Replacement = replacement;
            }

            internal PlayMakerFSM Fsm { get; }
            internal FsmState State { get; }
            internal FsmStateAction Original { get; }
            internal FsmStateAction Replacement { get; }
        }
    }

    public sealed class RadianceExtrasAdapter : ExactSceneAddonAdapter
    {
        private const string Hash = "bc4fafb1af8f932c553cf5b76ffd9afdf4926ab4327f32f172abdbfae54c167f";
        private const string MarkothScene = "Deepnest_East_16";
        private const string MarkothObject = "Warrior/Ghost Warrior Markoth";
        private const string LegacyShieldScene = "sharedassets314";
        private const string LegacyShieldObject = "Markoth Shield";

        public RadianceExtrasAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(
            auditor, preloads, "radiance-extras", Hash, "Mod1.RadianceExtras") { }

        protected override void ValidateExact(ModuleContext context, ModuleValidationResult result)
        {
            if (context.Manifest.Preloads.Count != 7)
                result.AddError("adapter.preloads", "Radiance Extras requires its seven exact private preloads");
            if (!HasPreload(context, MarkothScene, MarkothObject))
                result.AddError("adapter.preload", "Radiance Extras requires the Markoth boss preload used to derive its shield");
            if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains("Mod1.DummyComponent"))
                result.AddError("adapter.cleanup", "Radiance Extras DummyComponent cleanup is required");
        }

        public override IEnumerator Prepare(ModuleContext context)
        {
            IEnumerator preparation = base.Prepare(context);
            while (preparation.MoveNext()) yield return preparation.Current;
            EnsureShieldPreload(context);
        }

        protected override void AfterActivate(ModuleContext context)
        {
            NormalizeCounts(context.Entry);
            context.Log.Info("Applied trusted Radiance Extras amount settings to Swordindex and Watcherindex");
        }

        protected override void AfterCleanup(ModuleContext context)
        {
            int detached = DetachKnownCallbacks(context);
            Type type = context.Entry.GetType();
            if (Field(type, "_swords")?.GetValue(context.Entry) is Array swords)
                Array.Clear(swords, 0, swords.Length);
            foreach (string name in new[] { "watchers", "shields", "hunter" })
                Field(type, name)?.SetValue(context.Entry, null);
            context.Log.Info($"Cleared Radiance Extras private preload references and generated attack state; " +
                             $"explicitCallbacksDetached={detached}");
        }

        private static void EnsureShieldPreload(ModuleContext context)
        {
            if (context.Preloads.TryGetValue(LegacyShieldScene,
                    out Dictionary<string, GameObject> existingScene) &&
                existingScene.TryGetValue(LegacyShieldObject, out GameObject existing) && existing != null)
                return;
            if (!context.Preloads.TryGetValue(MarkothScene, out Dictionary<string, GameObject> markothScene) ||
                !markothScene.TryGetValue(MarkothObject, out GameObject markoth) || markoth == null)
                throw new InvalidOperationException("Private Markoth preload was not supplied; cannot derive Markoth Shield");

            GameObject source = FindShieldPrefab(markoth);
            if (source == null)
                throw new InvalidOperationException(
                    "Could not locate the Markoth Shield CreateObject reference in the private Markoth preload");
            GameObject clone = UObject.Instantiate(source);
            clone.name = LegacyShieldObject;
            UObject.DontDestroyOnLoad(clone);
            clone.SetActive(false);
            if (!context.Preloads.TryGetValue(LegacyShieldScene, out Dictionary<string, GameObject> legacyScene))
            {
                legacyScene = new Dictionary<string, GameObject>(StringComparer.Ordinal);
                context.Preloads[LegacyShieldScene] = legacyScene;
            }
            legacyScene[LegacyShieldObject] = clone;
            context.Lifetime.TrackDdol(clone, DdolOwnership.SharedPreload,
                "Radiance Extras derived Markoth Shield private preload");
            context.Log.Info($"Derived legacy preload alias {LegacyShieldScene}/{LegacyShieldObject} " +
                             $"from {MarkothScene}/{MarkothObject}; source={source.name}; clone={clone.GetInstanceID()}");
        }

        private static GameObject FindShieldPrefab(GameObject markoth)
        {
            foreach (PlayMakerFSM fsm in markoth.GetComponentsInChildren<PlayMakerFSM>(true))
            foreach (FsmState state in fsm.FsmStates ?? Array.Empty<FsmState>())
            {
                if (!string.Equals(state.Name, "Init", StringComparison.Ordinal)) continue;
                foreach (FsmStateAction action in state.Actions ?? Array.Empty<FsmStateAction>())
                {
                    if (!string.Equals(action?.GetType().FullName,
                            "HutongGames.PlayMaker.Actions.CreateObject", StringComparison.Ordinal)) continue;
                    object fsmGameObject = Field(action.GetType(), "gameObject")?.GetValue(action);
                    GameObject prefab = fsmGameObject?.GetType().GetProperty("Value",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(fsmGameObject) as GameObject;
                    if (prefab != null &&
                        (string.Equals(prefab.name, LegacyShieldObject, StringComparison.Ordinal) ||
                         (fsm.FsmName ?? string.Empty).IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0))
                        return prefab;
                }
            }
            return null;
        }

        private static int DetachKnownCallbacks(ModuleContext context)
        {
            int detached = 0;
            if (DetachEvent(typeof(On.PlayMakerFSM), "OnEnable", context.Entry, "PlayMakerFSM_OnEnable", context.Log))
                detached++;
            if (DetachEvent(typeof(ModHooks), "LanguageGetHook", context.Entry, "ModHooks_LanguageGetHook", context.Log))
                detached++;
            return detached;
        }

        internal static void NormalizeCounts(object entry)
        {
            if (entry == null) return;
            Type type = entry.GetType();
            int swords = Convert.ToInt32(Field(type, "swordamount")?.GetValue(entry) ?? 0);
            int watchers = Convert.ToInt32(Field(type, "miniamount")?.GetValue(entry) ?? 0);
            Field(type, "Swordindex")?.SetValue(entry, (swords + 1) * 2);
            Field(type, "Watcherindex")?.SetValue(entry, (watchers + 1) * 2);
        }
    }
}
