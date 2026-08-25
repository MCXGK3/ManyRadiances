using Modding;
using Modding.Delegates;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Exact-binary adapter for Rotaelis' PURITY 0.0.3.0 and Sunset 0.0.1.0.
    /// Their original statue, language and save-load hooks are intentionally not installed;
    /// ManyRadiances owns selection while this adapter installs only battle behaviour.
    /// </summary>
    public sealed class RotaelisRadianceAdapter : ExternalAdapterBase
    {
        private const string PurityHash =
            "d6bf6dfd0af1b648542363b5d05be9cfccb1abab65d0dcfd4e1e4f71e8149dc7";
        private const string SunsetHash =
            "e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9";

        private static readonly Dictionary<string, Binding> Bindings =
            new Dictionary<string, Binding>(StringComparer.OrdinalIgnoreCase)
            {
                ["purity-radiance"] = new Binding(
                    PurityHash, "PURITY.PURITY", "PURITY.PURITY", true,
                    new[]
                    {
                        "BEAM", "DREAMPT", "HALO_prefab", "ANOTHERHALO_prefab", "GATE_Prefab",
                        "GLOW_Prefab", "WAVE_Prefab", "BLACKKNIGHT_Prefab", "PLAT_Prefab",
                        "BLASTPT", "DREAMPTCHARG", "DREAMPTBLOCK", "NAILSHOT", "NAILCHARGE",
                        "BeamCannon", "BeamCannon_H", "Tik", "Metal", "Metal2", "ShieldBreak",
                        "BGM1", "BGM2"
                    }),
                ["sunset-radiance"] = new Binding(
                    SunsetHash, "SETTINGSUN_RADIANCE.SUNSET_RADIANCE",
                    "SETTINGSUN_RADIANCE.SUNSET_RADIANCE+SUNSET", false,
                    new[]
                    {
                        "BEAM", "ORBBLASTPT", "DREAMPTCHARG", "DREAMPTBLOCK",
                        "NAILSHOT", "NAILCHARGE"
                    })
            };

        private readonly RadianceMaterialSnapshot _materials = new RadianceMaterialSnapshot();
        private readonly RotaelisFsmSafety _fsmSafety = new RotaelisFsmSafety();
        private RotaelisBattleSession _battleSession;
        private Action _heroUpdate;
        private LanguageGetProxy _language;
        private On.PlayMakerFSM.hook_Start _moduleFsmStart;
        private On.PlayMakerFSM.hook_Start _fsmStart;
        private On.HealthManager.hook_TakeDamage _moduleTakeDamage;
        private On.HealthManager.hook_TakeDamage _takeDamage;
        private On.BossStatueDreamToggle.hook_OnTriggerEnter2D _statueToggle;
        private On.GameManager.hook_LoadGame _loadGame;
        private readonly List<ValueSnapshot> _valueSnapshots = new List<ValueSnapshot>();
        private readonly List<RotaelisAttackListGuard> _attackListGuards =
            new List<RotaelisAttackListGuard>();

        public RotaelisRadianceAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "rotaelisRadiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!Bindings.TryGetValue(context.Descriptor.Id, out Binding binding))
            {
                result.AddError("adapter.module", "rotaelisRadiance is not bound to this module id");
                return result;
            }
            if (!string.Equals(context.Descriptor.SourceSha256, binding.Hash, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", "This adapter only supports the exact locally decompiled DLL version");
            if (!string.Equals(context.Manifest.EntryType, binding.EntryType, StringComparison.Ordinal))
                result.AddError("adapter.entry", $"Expected Entry type {binding.EntryType}");
            if (!HasModes(context.Manifest))
                result.AddError("adapter.modes", "PURITY/Sunset require ordered normal and hard modes");
            foreach (string method in new[] { "ModHooks_HeroUpdateHook", "PlayMakerFSM_Start" })
                if (FindMethod(context.Assembly.GetType(binding.EntryType, false), method) == null)
                    result.AddError("adapter.method", $"Required exact-binary method is missing: {method}");
            if (binding.HasDamageHook && FindMethod(context.Entry.GetType(), "HealthManager_TakeDamage") == null)
                result.AddError("adapter.method", "Required PURITY HealthManager_TakeDamage method is missing");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            Binding binding = Bindings[context.Descriptor.Id];
            CaptureConfiguredState(context);
            CaptureStaticValues(context.Assembly);
            context.Lifetime.BeginActivationSnapshot();
            _materials.Install(context.Log);

            SetModuleEnabled(context, binding, true);
            SetMode(context, binding);
            CreateKnownDelegates(context, binding);
            if (!context.HasInitialized)
            {
                context.Log.Info("Initializing exact PURITY/Sunset Entry once with private preload clones");
                context.Entry.Initialize(context.Preloads);
                context.HasInitialized = true;
                DetachKnownHooks();
                int removed = Auditor.RemoveExternalCallbacks(context);
                context.Log.Info($"Suppressed {removed} original callback(s); host owns statue, language and lifecycle");
            }

            RestorePreparedReferences(context, binding);
            _fsmSafety.BeginActivation(context);
            DetachKnownHooks();
            InstallBattleHooks();
            SetModeSentinel(context, binding);
            SetMode(context, binding);
            context.IsCallbacksBlocked = false;
            _battleSession = new RotaelisBattleSession(context);
            _battleSession.Start();
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            context.Log.Info($"Activated {context.Descriptor.Id} in {context.CurrentLoadout.GetMode(context.Descriptor.Id)} mode");
            yield break;
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            Binding binding = Bindings[context.Descriptor.Id];
            SetModuleEnabled(context, binding, false);
            _battleSession?.Dispose();
            _battleSession = null;
            DetachKnownHooks();
            RemoveAttackListGuards(context.Log);
            _materials.Uninstall();
            _materials.Restore();
            TrackKnownOwnedObjects(context, binding);

            IEnumerator cleanup = Cleanup(context, null);
            while (cleanup.MoveNext()) yield return cleanup.Current;

            ClearStaticCollections(context.Assembly, context.Log);
            ClearTransientUnityFields(context, binding);
            RestoreStaticValues(context.Log);
            SetStatic(context.Assembly.GetType(binding.EntryType, false), "DREAMSWITCH", false);
            SetStatic(context.Assembly.GetType(binding.EntryType, false), "DREAMcheck", false);
            SetStatic(context.Assembly.GetType(binding.EntryType, false), "HardMode", 0);
            ClearKnownDelegates();
            context.Log.Info("PURITY/Sunset battle hooks, module Behaviours, pools and transient static references were cleared");
        }

        private void CreateKnownDelegates(ModuleContext context, Binding binding)
        {
            Type entryType = context.Assembly.GetType(binding.EntryType, true, false);
            _heroUpdate = (Action)Delegate.CreateDelegate(typeof(Action),
                FindMethod(entryType, "ModHooks_HeroUpdateHook"), true);
            _moduleFsmStart = (On.PlayMakerFSM.hook_Start)Delegate.CreateDelegate(
                typeof(On.PlayMakerFSM.hook_Start), context.Entry,
                FindMethod(entryType, "PlayMakerFSM_Start"), true);
            _fsmStart = (orig, self) =>
            {
                bool originalStarted = false;
                try
                {
                    On.PlayMakerFSM.orig_Start isolatedOrig = target =>
                    {
                        originalStarted = true;
                        orig(target);
                        _battleSession?.PrepareBeforeModulePatch(target);
                    };
                    _moduleFsmStart(isolatedOrig, self);
                }
                catch (Exception exception)
                {
                    if (!originalStarted)
                    {
                        try { orig(self); }
                        catch (Exception originalException)
                        {
                            _fsmSafety.ReportHookFailure(context,
                                $"Start original FSM {self?.gameObject?.name}/{self?.FsmName}", originalException);
                        }
                    }
                    _fsmSafety.ReportHookFailure(context,
                        $"Patch FSM {self?.gameObject?.name}/{self?.FsmName}", exception);
                }
                finally
                {
                    try
                    {
                        _fsmSafety.AfterModulePatched(context, self);
                        AttachAttackListGuard(context, self);
                        _battleSession?.AfterModulePatched(self);
                    }
                    catch (Exception exception)
                    {
                        _fsmSafety.ReportHookFailure(context,
                            $"Install FSM safety {self?.gameObject?.name}/{self?.FsmName}", exception);
                    }
                }
            };
            _language = (LanguageGetProxy)Delegate.CreateDelegate(
                typeof(LanguageGetProxy), context.Entry,
                FindMethod(entryType, "ModHooks_LanguageGetHook"), true);
            _statueToggle = (On.BossStatueDreamToggle.hook_OnTriggerEnter2D)Delegate.CreateDelegate(
                typeof(On.BossStatueDreamToggle.hook_OnTriggerEnter2D), context.Entry,
                FindMethod(entryType, "BossStatueDreamToggle_OnTriggerEnter2D"), true);
            if (binding.HasDamageHook)
            {
                _moduleTakeDamage = (On.HealthManager.hook_TakeDamage)Delegate.CreateDelegate(
                    typeof(On.HealthManager.hook_TakeDamage), context.Entry,
                    FindMethod(entryType, "HealthManager_TakeDamage"), true);
                _takeDamage = (orig, self, hit) =>
                {
                    try { _moduleTakeDamage(orig, self, hit); }
                    catch (Exception exception)
                    {
                        // The exact supported PURITY binary invokes orig before its supplemental shield work.
                        // Never invoke orig again here or the Knight's hit would be applied twice.
                        _fsmSafety.ReportHookFailure(context, "PURITY supplemental shield damage handling", exception);
                    }
                };
                MethodInfo load = FindMethod(entryType, "GameManager_LoadGame");
                if (load != null)
                    _loadGame = (On.GameManager.hook_LoadGame)Delegate.CreateDelegate(
                        typeof(On.GameManager.hook_LoadGame), context.Entry, load, true);
            }
        }

        private void InstallBattleHooks()
        {
            On.PlayMakerFSM.Start += _fsmStart;
            if (_takeDamage != null) On.HealthManager.TakeDamage += _takeDamage;
        }

        private void DetachKnownHooks()
        {
            if (_heroUpdate != null) ModHooks.HeroUpdateHook -= _heroUpdate;
            if (_language != null) ModHooks.LanguageGetHook -= _language;
            if (_moduleFsmStart != null) On.PlayMakerFSM.Start -= _moduleFsmStart;
            if (_fsmStart != null) On.PlayMakerFSM.Start -= _fsmStart;
            if (_moduleTakeDamage != null) On.HealthManager.TakeDamage -= _moduleTakeDamage;
            if (_takeDamage != null) On.HealthManager.TakeDamage -= _takeDamage;
            if (_statueToggle != null) On.BossStatueDreamToggle.OnTriggerEnter2D -= _statueToggle;
            if (_loadGame != null) On.GameManager.LoadGame -= _loadGame;
        }

        private void ClearKnownDelegates()
        {
            _heroUpdate = null;
            _language = null;
            _moduleFsmStart = null;
            _fsmStart = null;
            _moduleTakeDamage = null;
            _takeDamage = null;
            _statueToggle = null;
            _loadGame = null;
        }

        private void AttachAttackListGuard(ModuleContext context, PlayMakerFSM self)
        {
            if (self == null || self.gameObject == null ||
                !string.Equals(self.gameObject.name, "Absolute Radiance", StringComparison.Ordinal)) return;

            RotaelisAttackListGuard guard = self.gameObject.GetComponent<RotaelisAttackListGuard>() ??
                                             self.gameObject.AddComponent<RotaelisAttackListGuard>();
            guard.Configure(context.Assembly, context.Log);
            if (!_attackListGuards.Contains(guard))
            {
                _attackListGuards.Add(guard);
                context.Log.Info("Installed stale-projectile list guard on Absolute Radiance");
            }
        }

        private void RemoveAttackListGuards(ModuleLog log)
        {
            int removed = 0;
            foreach (RotaelisAttackListGuard guard in _attackListGuards)
            {
                if (guard == null) continue;
                guard.enabled = false;
                UnityEngine.Object.Destroy(guard);
                removed++;
            }
            _attackListGuards.Clear();
            if (removed > 0) log.Info($"Removed {removed} stale-projectile list guard(s)");
        }

        private static void RemoveHostOwnedDreamWatcher(ModuleContext context, Binding binding)
        {
            Type entryType = context.Assembly.GetType(binding.EntryType, false);
            Type watcherType = entryType?.GetNestedType("Dreamcheck2",
                BindingFlags.Public | BindingFlags.NonPublic);
            GameObject camera = entryType?.GetField("Camera",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as GameObject;
            Component watcher = watcherType == null || camera == null ? null : camera.GetComponent(watcherType);
            if (watcher == null) return;
            if (watcher is Behaviour behaviour) behaviour.enabled = false;
            UnityEngine.Object.Destroy(watcher);
            context.Log.Info("Removed module Dreamcheck2; ManyRadiances owns statue mode selection");
        }

        private static void CaptureConfiguredState(ModuleContext context)
        {
            context.Lifetime.CaptureConfiguredStaticFields(
                context.Assembly, context.Manifest.Cleanup?.ResetStaticFields);
            bool fsm = context.Lifetime.CaptureConfiguredFsmSnapshots(
                context.Manifest.Cleanup?.RestoreFsmSnapshots);
            bool fields = context.Lifetime.CaptureConfiguredInstanceFields(
                context.Manifest.Cleanup?.RestoreInstanceFields);
            if (!fsm || !fields)
                throw new InvalidOperationException("A required PURITY/Sunset global-state snapshot could not be captured");
        }

        private static void SetMode(ModuleContext context, Binding binding)
        {
            string mode = context.CurrentLoadout?.GetMode(context.Descriptor.Id);
            SetStatic(context.Assembly.GetType(binding.EntryType, true, false), "HardMode",
                string.Equals(mode, "hard", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        }

        private static void SetModeSentinel(ModuleContext context, Binding binding)
        {
            Type entryType = context.Assembly.GetType(binding.EntryType, true, false);
            GameObject root = new GameObject("ManyRadiances.ModeSentinel." + context.Descriptor.Id);
            GameObject value = new GameObject("value");
            value.transform.SetParent(root.transform, false);
            value.SetActive(string.Equals(context.CurrentLoadout?.GetMode(context.Descriptor.Id),
                "hard", StringComparison.OrdinalIgnoreCase));
            UnityEngine.Object.DontDestroyOnLoad(root);
            context.Lifetime.TrackOwnedObject(root);
            SetStatic(entryType, "DREAMVER", value);
            SetStatic(entryType, "DREAMSWITCH", false);
        }

        private static void SetModuleEnabled(ModuleContext context, Binding binding, bool enabled)
        {
            Type settingsOwner = context.Assembly.GetType(binding.SettingsOwnerType, true, false);
            object settings = settingsOwner.GetField("settings_",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            FieldInfo field = settings?.GetType().GetField("on",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) throw new MissingFieldException(binding.SettingsOwnerType, "settings_.on");
            field.SetValue(settings, enabled);
        }

        private static void ClearTransientUnityFields(ModuleContext context, Binding binding)
        {
            HashSet<string> preserved = new HashSet<string>(binding.PersistentFields, StringComparer.Ordinal);
            foreach (Type type in GetTypes(context.Assembly))
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType) || field.IsInitOnly) continue;
                string qualified = type.FullName + "::" + field.Name;
                bool keep = type.FullName == binding.EntryType && preserved.Contains(field.Name) ||
                            preserved.Contains(qualified);
                if (!keep)
                {
                    try { field.SetValue(null, null); }
                    catch (Exception exception) { context.Log.Error(exception, $"Clear static Unity field {qualified}"); }
                }
            }
        }

        private static void TrackKnownOwnedObjects(ModuleContext context, Binding binding)
        {
            if (!string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase)) return;
            Type entryType = context.Assembly.GetType(binding.EntryType, false);
            foreach (string name in new[]
                     {
                         "HALO_WORKSHOP", "HALO_WORKSHOP0", "HALO", "HALO1", "HALO2", "HALO3",
                         "GLOW", "WAVE", "WAVE1", "ChargePt", "DREAMPTCHARG2"
                     })
                if (entryType?.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                        ?.GetValue(null) is GameObject gameObject && gameObject != null)
                    context.Lifetime.TrackOwnedObject(gameObject);
        }

        private static void ClearStaticCollections(Assembly assembly, ModuleLog log)
        {
            int cleared = 0;
            int preserved = 0;
            foreach (Type type in GetTypes(assembly))
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                try
                {
                    object value = field.GetValue(null);
                    if (TryClearDynamicCollection(value)) cleared++;
                    else if (value is IDictionary || value is IList) preserved++;
                }
                catch (Exception exception)
                {
                    log.Error(exception, $"Clear static collection {type.FullName}::{field.Name}");
                }
            }
            log.Info($"Cleared {cleared} dynamic static collection(s); preserved {preserved} fixed collection(s)");
        }

        private static bool TryClearDynamicCollection(object value)
        {
            if (value is IDictionary dictionary)
            {
                if (dictionary.IsFixedSize || dictionary.IsReadOnly) return false;
                dictionary.Clear();
                return true;
            }
            if (!(value is IList list) || value is Array || list.IsFixedSize || list.IsReadOnly) return false;
            list.Clear();
            return true;
        }

        private void CaptureStaticValues(Assembly assembly)
        {
            _valueSnapshots.Clear();
            foreach (Type type in GetTypes(assembly))
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.IsInitOnly || field.IsLiteral || !field.FieldType.IsValueType) continue;
                try { _valueSnapshots.Add(new ValueSnapshot(field, field.GetValue(null))); }
                catch (Exception) { }
            }
        }

        private void RestoreStaticValues(ModuleLog log)
        {
            int restored = 0;
            foreach (ValueSnapshot snapshot in _valueSnapshots)
            {
                try { snapshot.Field.SetValue(null, snapshot.Value); restored++; }
                catch (Exception exception) { log.Error(exception, $"Restore static value {snapshot.Field.DeclaringType?.FullName}::{snapshot.Field.Name}"); }
            }
            _valueSnapshots.Clear();
            log.Info($"Restored {restored} mutable static value field(s)");
        }

        private static void RestorePreparedReferences(ModuleContext context, Binding binding)
        {
            if (!string.Equals(context.Descriptor.Id, "sunset-radiance", StringComparison.OrdinalIgnoreCase)) return;
            if (!context.Preloads.TryGetValue("GG_Radiance", out Dictionary<string, GameObject> scene) ||
                !scene.TryGetValue("Boss Control", out GameObject control) || control == null) return;
            GameObject dreamPoint = control.transform.Find("Absolute Radiance/Eye Final Pt")?.gameObject;
            Type bossBehaviour = context.Assembly.GetType(
                "SETTINGSUN_RADIANCE.SUNSET_RADIANCE+BossBehavior", false);
            SetStatic(bossBehaviour, "DREAMPT", dreamPoint);
        }

        private static bool HasModes(ModuleManifest manifest) =>
            manifest.Modes?.Count == 2 &&
            string.Equals(manifest.Modes[0].Id, "normal", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(manifest.Modes[1].Id, "hard", StringComparison.OrdinalIgnoreCase);

        private static MethodInfo FindMethod(Type type, string name) => type?.GetMethod(name,
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static void SetStatic(Type type, string name, object value) =>
            type?.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, value);

        private static IEnumerable<Type> GetTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return exception.Types.Where(type => type != null); }
        }

        private sealed class Binding
        {
            public Binding(string hash, string entryType, string settingsOwnerType, bool hasDamageHook,
                IEnumerable<string> persistentFields)
            {
                Hash = hash;
                EntryType = entryType;
                SettingsOwnerType = settingsOwnerType;
                HasDamageHook = hasDamageHook;
                PersistentFields = new HashSet<string>(persistentFields, StringComparer.Ordinal);
            }
            public string Hash { get; }
            public string EntryType { get; }
            public string SettingsOwnerType { get; }
            public bool HasDamageHook { get; }
            public HashSet<string> PersistentFields { get; }
        }

        private sealed class ValueSnapshot
        {
            public ValueSnapshot(FieldInfo field, object value) { Field = field; Value = value; }
            public FieldInfo Field { get; }
            public object Value { get; }
        }
    }
}
