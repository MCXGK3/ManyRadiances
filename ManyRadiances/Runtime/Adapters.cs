using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    public sealed class AdapterRegistry
    {
        private static readonly HashSet<string> KnownIds = new HashSet<string>(
            new[] { "nativeToggle", "reflectiveUnload", "sceneScoped", "legacyShim", "restartRequired", "builtInLegacy", "doubleRadiance", "deferredFinder", "omegaRadiance", "uradiance", "auraRadiance", "immortalLight", "rngRadiance", "any3Restricted", "rotaelisRadiance", "abskoth", "marmalade", "radianceExtras", "biblicalLasers" },
            StringComparer.OrdinalIgnoreCase);

        private readonly LeakAuditor _auditor;
        private readonly PreloadBroker _preloads;

        public AdapterRegistry(LeakAuditor auditor, PreloadBroker preloads)
        {
            _auditor = auditor ?? throw new ArgumentNullException(nameof(auditor));
            _preloads = preloads ?? throw new ArgumentNullException(nameof(preloads));
        }

        public static bool IsKnownId(string id) => !string.IsNullOrWhiteSpace(id) && KnownIds.Contains(id);

        public IRadianceModuleAdapter Create(string id)
        {
            switch ((id ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "nativetoggle": return new NativeToggleAdapter(_auditor, _preloads);
                case "reflectiveunload": return new ReflectiveUnloadAdapter(_auditor, _preloads);
                case "scenescoped": return new SceneScopedAdapter(_auditor, _preloads);
                case "legacyshim": return new LegacyShimAdapter(_auditor, _preloads);
                case "restartrequired": return new RestartRequiredAdapter(_auditor, _preloads);
                case "builtinlegacy": return new BuiltInLegacyAdapter(_auditor);
                case "doubleradiance": return new DoubleRadianceAdapter(_auditor, _preloads);
                case "deferredfinder": return new DeferredFinderAdapter(_auditor, _preloads);
                case "omegaradiance": return new OmegaRadianceAdapter(_auditor, _preloads);
                case "uradiance": return new UradianceAdapter(_auditor, _preloads);
                case "auraradiance": return new AuraRadianceAdapter(_auditor, _preloads);
                case "immortallight": return new ImmortalLightAdapter(_auditor, _preloads);
                case "rngradiance": return new RngRadianceAdapter(_auditor, _preloads);
                case "any3restricted": return new AnyRadiance3Adapter(_auditor, _preloads);
                case "rotaelisradiance": return new RotaelisRadianceAdapter(_auditor, _preloads);
                case "abskoth": return new AbskothAdapter(_auditor, _preloads);
                case "marmalade": return new MarmaladeAdapter(_auditor, _preloads);
                case "radianceextras": return new RadianceExtrasAdapter(_auditor, _preloads);
                case "biblicallasers": return new BiblicalLasersAdapter(_auditor, _preloads);
                default: throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown trusted adapter id");
            }
        }
    }

    public abstract class ExternalAdapterBase : IRadianceModuleAdapter
    {
        protected readonly LeakAuditor Auditor;
        protected readonly PreloadBroker Preloads;

        protected ExternalAdapterBase(LeakAuditor auditor, PreloadBroker preloads)
        {
            Auditor = auditor;
            Preloads = preloads;
        }

        public abstract string Id { get; }

        public virtual ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = new ModuleValidationResult();
            if (context.Entry == null)
                result.AddError("entry.missing", "Adapter requires a Mod entry instance");
            if (context.Manifest.SupportLevel == ModuleSupportLevel.StableHotSwitch &&
                context.Manifest.Capabilities?.MutatesHeroFsm == true &&
                (context.Manifest.Cleanup?.RestoreFsmSnapshots?.Count ?? 0) == 0)
                result.AddError("cleanup.heroFsm", "StableHotSwitch Hero FSM mutation requires restoreFsmSnapshots");
            if (context.Manifest.SupportLevel == ModuleSupportLevel.StableHotSwitch &&
                context.Manifest.Capabilities?.UsesDdol == true &&
                context.Descriptor.Metadata?.IsStrongNamed == true)
                result.AddError("cleanup.ddol", "Strong-named DDOL modules cannot use stable hot switching in schema v1");
            return result;
        }

        public virtual IEnumerator Prepare(ModuleContext context)
        {
            context.Log.Info($"Prepared with adapter {Id}");
            yield break;
        }

        public virtual IEnumerator Activate(ModuleContext context)
        {
            if (context.Assembly != null)
                context.Lifetime.CaptureConfiguredStaticFields(
                    context.Assembly,
                    context.Manifest.Cleanup?.ResetStaticFields);
            bool fsmCaptured = context.Lifetime.CaptureConfiguredFsmSnapshots(
                context.Manifest.Cleanup?.RestoreFsmSnapshots);
            bool fieldsCaptured = context.Lifetime.CaptureConfiguredInstanceFields(
                context.Manifest.Cleanup?.RestoreInstanceFields);
            if (!fsmCaptured || !fieldsCaptured)
                throw new InvalidOperationException("A required global-state snapshot could not be captured");
            context.Lifetime.BeginActivationSnapshot();
            Dictionary<string, Dictionary<string, UnityEngine.GameObject>> payload = !context.HasInitialized ||
                context.Manifest.Capabilities.NeedsCachedPreloadsOnReactivate
                ? context.Preloads
                : null;
            context.Log.Info(context.HasInitialized ? "Reinitializing Entry" : "Initializing Entry for the first time");
            context.Entry.Initialize(payload);
            context.HasInitialized = true;
            context.IsCallbacksBlocked = false;
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            yield break;
        }

        public abstract IEnumerator Deactivate(ModuleContext context);

        public virtual ModuleAuditResult Audit(ModuleContext context) => Auditor.Audit(context);

        protected IEnumerator Cleanup(ModuleContext context, Action unload)
        {
            context.Log.Info($"Cleanup begin: trackedBehaviours={context.Lifetime.Behaviours.Count}, " +
                             $"trackedOwnedObjects={context.Lifetime.OwnedObjects.Count}, " +
                             $"trackedDdol={context.Lifetime.DdolObjects.Count}");
            context.IsCallbacksBlocked = true;
            context.Lifetime.BlockCallbacks();
            context.Lifetime.DisableBehavioursAndStopCoroutines();
            if (unload != null)
            {
                context.Log.Info("Calling module Unload");
                unload();
            }
            int removedCallbacks = Auditor.RemoveExternalCallbacks(context);
            if (removedCallbacks > 0)
                context.Log.Warn($"Supplemental cleanup removed {removedCallbacks} callback(s) missed by module Unload");
            context.Lifetime.RunSupplementalCleanup(context);
            Preloads.Quiesce(context);
            yield return null;
            context.Log.Info($"Cleanup frame completed: liveTrackedBehaviours=" +
                             $"{context.Lifetime.Behaviours.Count(value => value != null)}, liveTrackedDdol=" +
                             $"{context.Lifetime.DdolObjects.Count(value => value.GameObject != null)}");
        }
    }

    public class NativeToggleAdapter : ExternalAdapterBase
    {
        public NativeToggleAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "nativeToggle";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!(context.Entry is ITogglableMod))
                result.AddError("adapter.interface", "Entry does not implement Modding.ITogglableMod");
            if (context.Manifest.Capabilities?.NativeUnload != true)
                result.AddError("adapter.capability", "nativeToggle requires capabilities.nativeUnload=true");
            return result;
        }

        public override IEnumerator Deactivate(ModuleContext context) =>
            Cleanup(context, () => ((ITogglableMod)context.Entry).Unload());
    }

    public sealed class ReflectiveUnloadAdapter : ExternalAdapterBase
    {
        public ReflectiveUnloadAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "reflectiveUnload";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (FindUnload(context.Entry) == null)
                result.AddError("adapter.unload", "Entry does not expose a parameterless instance Unload method");
            return result;
        }

        public override IEnumerator Deactivate(ModuleContext context) => Cleanup(context, () =>
        {
            MethodInfo unload = FindUnload(context.Entry) ?? throw new MissingMethodException("Unload");
            unload.Invoke(context.Entry, null);
        });

        internal static MethodInfo FindUnload(Mod entry) => entry?.GetType().GetMethod(
            "Unload",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null);
    }

    public sealed class SceneScopedAdapter : ExternalAdapterBase
    {
        public SceneScopedAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "sceneScoped";
        public override IEnumerator Deactivate(ModuleContext context) => Cleanup(context, null);
    }

    public sealed class LegacyShimAdapter : ExternalAdapterBase
    {
        public LegacyShimAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "legacyShim";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            bool hasSupplementalRules = (context.Manifest.Cleanup?.DestroyDdolSelectors?.Count ?? 0) > 0 ||
                                        (context.Manifest.Cleanup?.RemoveComponentTypes?.Count ?? 0) > 0 ||
                                        (context.Manifest.Cleanup?.ResetStaticFields?.Count ?? 0) > 0;
            if (!(context.Entry is ITogglableMod) && ReflectiveUnloadAdapter.FindUnload(context.Entry) == null &&
                !hasSupplementalRules)
                result.AddError("adapter.legacyRules", "legacyShim needs Unload or explicit supplemental cleanup rules");
            return result;
        }

        public override IEnumerator Deactivate(ModuleContext context) => Cleanup(context, () =>
        {
            if (context.Entry is ITogglableMod togglable) togglable.Unload();
            else ReflectiveUnloadAdapter.FindUnload(context.Entry)?.Invoke(context.Entry, null);
        });
    }

    public sealed class RestartRequiredAdapter : ExternalAdapterBase
    {
        public RestartRequiredAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "restartRequired";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (context.Manifest.SupportLevel != ModuleSupportLevel.RestartRequired)
                result.AddError("adapter.support", "restartRequired adapter requires RestartRequired supportLevel");
            return result;
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            context.Descriptor.State = ModuleRuntimeState.RestartRequired;
            context.Log.Warn("This module cannot be deactivated in-process; restart the game to change loadout");
            yield break;
        }
    }

    public sealed class DoubleRadianceAdapter : NativeToggleAdapter
    {
        public DoubleRadianceAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "doubleRadiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (FindAddFinder(context.Entry) == null)
                result.AddError("adapter.addFinder", "Known DoubleRadiance Entry method AddFinder() was not found");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;
            FindAddFinder(context.Entry).Invoke(context.Entry, null);
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            context.Log.Info("Invoked DoubleRadiance.AddFinder for the current save session");
        }

        private static MethodInfo FindAddFinder(Mod entry) => entry?.GetType().GetMethod(
            "AddFinder",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null);
    }

    public sealed class OmegaRadianceAdapter : NativeToggleAdapter
    {
        public OmegaRadianceAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "omegaRadiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (context.Manifest.EntryType != "AnyRadiance.AnyRadiance")
                result.AddError("adapter.entry", "omegaRadiance adapter is bound to AnyRadiance.AnyRadiance");
            if (FindAddComponent(context.Assembly) == null)
                result.AddError("adapter.addComponent", "Known Omega Radiance static AddComponent() method was not found");
            if (context.Assembly?.GetType("AnyRadiance.AbsFinder", false) == null)
                result.AddError("adapter.absFinder", "Known Omega Radiance AbsFinder type was not found");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            MethodInfo addComponent = FindAddComponent(context.Assembly) ??
                                      throw new MissingMethodException("AnyRadiance.AnyRadiance.AddComponent");
            addComponent.Invoke(null, null);
            Type finderType = context.Assembly.GetType("AnyRadiance.AbsFinder", true, false);
            int finderCount = GameManager.instance?.gameObject?.GetComponents(finderType).Length ?? 0;
            if (finderCount < 1)
                throw new InvalidOperationException("Omega Radiance AddComponent() returned without attaching AbsFinder to GameManager");
            if (finderCount > 1)
                context.Log.Warn($"Omega Radiance attached {finderCount} AbsFinder components; expected exactly one");
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            context.Log.Info($"Invoked deferred Omega Radiance AddComponent(); GameManager AbsFinder count={finderCount}");
        }

        private static MethodInfo FindAddComponent(Assembly assembly) => assembly?
            .GetType("AnyRadiance.AnyRadiance", false)?
            .GetMethod("AddComponent", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
    }

    public sealed class DeferredFinderAdapter : NativeToggleAdapter
    {
        private static readonly Dictionary<string, FinderBinding> Bindings =
            new Dictionary<string, FinderBinding>(StringComparer.OrdinalIgnoreCase)
            {
                ["any-radiance-1"] = new FinderBinding(
                    "UltimatumRadiance.UltimatumRadiance", "UltimatumRadiance.AbsFinder", true),
                ["any-radiance-2"] = new FinderBinding(
                    "AnyRadiance.AnyRadiance", "AnyRadiance.RadianceFinder", true, true),
                ["any-radiance-prime"] = new FinderBinding(
                    "AnyRadiancePrime", "AbsFinder", true),
                ["atomic-radiance"] = new FinderBinding(
                    "UltimatumRadiance.AtomicRadiance", "UltimatumRadiance.AbsFinder", false),
                ["supernova-radiance"] = new FinderBinding(
                    "SupernovaRadiance.SupernovaRadiance", "SupernovaRadiance.RadianceFinder", true, true)
            };

        private readonly RadianceMaterialSnapshot _materials = new RadianceMaterialSnapshot();

        public DeferredFinderAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "deferredFinder";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!Bindings.TryGetValue(context.Descriptor.Id, out FinderBinding binding))
            {
                result.AddError("adapter.module", "deferredFinder is not bound to this module id");
                return result;
            }
            if (!string.Equals(context.Manifest.EntryType, binding.EntryType, StringComparison.Ordinal))
                result.AddError("adapter.entry", $"deferredFinder expects Entry type {binding.EntryType}");
            if (context.Assembly?.GetType(binding.FinderType, false) == null)
                result.AddError("adapter.finder", $"Known Finder type {binding.FinderType} was not found");
            if (binding.InvokeStaticAdd && FindAddComponent(context.Assembly, binding.EntryType) == null)
                result.AddError("adapter.addComponent", $"Known {binding.EntryType}.AddComponent() was not found");
            if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains(binding.FinderType))
                result.AddError("adapter.cleanup", $"cleanup.removeComponentTypes must include {binding.FinderType}");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            _materials.Install(context.Log);
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            FinderBinding binding = Bindings[context.Descriptor.Id];
            Type finderType = context.Assembly.GetType(binding.FinderType, true, false);
            GameObject manager = GameManager.instance?.gameObject ??
                                 throw new InvalidOperationException("GameManager is unavailable during deferred Finder activation");
            int before = manager.GetComponents(finderType).Length;
            if (before == 0)
            {
                if (binding.InvokeStaticAdd)
                    FindAddComponent(context.Assembly, binding.EntryType).Invoke(null, null);
                else
                    manager.AddComponent(finderType);
            }

            int after = manager.GetComponents(finderType).Length;
            if (after != 1)
                throw new InvalidOperationException(
                    $"Deferred Finder activation expected exactly one {binding.FinderType}, found {after}");
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            context.Log.Info($"Attached deferred {binding.FinderType}; before={before}, after={after}");
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            _materials.Uninstall();
            _materials.Restore();
            IEnumerator cleanup = base.Deactivate(context);
            while (cleanup.MoveNext()) yield return cleanup.Current;

            FinderBinding binding = Bindings[context.Descriptor.Id];
            if (binding.ClearSpriteCache)
            {
                ClearList(context, binding.EntryType, "Sprites", true);
                ClearList(context, binding.EntryType, "SpriteBytes", false);
            }
        }

        private static MethodInfo FindAddComponent(Assembly assembly, string entryType) => assembly?
            .GetType(entryType, false)?
            .GetMethod("AddComponent", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);

        private static void ClearList(ModuleContext context, string typeName, string fieldName, bool destroyUnityObjects)
        {
            FieldInfo field = context.Assembly.GetType(typeName, false)?
                .GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (!(field?.GetValue(null) is IList values)) return;
            int cleared = values.Count;
            int destroyed = 0;
            if (destroyUnityObjects)
                foreach (object value in values.Cast<object>().ToArray())
                {
                    if (value is UnityEngine.Sprite sprite && sprite != null && sprite.texture != null)
                        UnityEngine.Object.Destroy(sprite.texture);
                    if (value is UnityEngine.Object unityObject && unityObject != null)
                    {
                        UnityEngine.Object.Destroy(unityObject);
                        destroyed++;
                    }
                }
            values.Clear();
            context.Log.Info($"Cleared {cleared} cached item(s) and destroyed {destroyed} Unity object(s) " +
                             $"from {field.DeclaringType?.FullName}.{field.Name}");
        }

        private sealed class FinderBinding
        {
            public FinderBinding(string entryType, string finderType, bool invokeStaticAdd, bool clearSpriteCache = false)
            {
                EntryType = entryType;
                FinderType = finderType;
                InvokeStaticAdd = invokeStaticAdd;
                ClearSpriteCache = clearSpriteCache;
            }
            public string EntryType { get; }
            public string FinderType { get; }
            public bool InvokeStaticAdd { get; }
            public bool ClearSpriteCache { get; }
        }
    }

    public sealed class UradianceAdapter : NativeToggleAdapter
    {
        public UradianceAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "uradiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            bool preloadDeclared = context.Manifest.Preloads.Any(preload =>
                preload.Scene == "GG_Hollow_Knight" && preload.ObjectName == "Battle Scene/HK Prime/Slashes");
            bool staticDeclared = context.Manifest.Cleanup.ResetStaticFields.Contains("Uradiance.Uradiance::slash_go");
            if (context.Manifest.EntryType != "Uradiance.MainUradiance")
                result.AddError("adapter.entry", "uradiance adapter is bound to Uradiance.MainUradiance");
            if (!preloadDeclared || context.Manifest.Capabilities.NeedsCachedPreloadsOnReactivate != true)
                result.AddError("adapter.preload", "uradiance requires its slash preload on every activation");
            if (context.Manifest.Capabilities.UsesDdol != true || !staticDeclared)
                result.AddError("adapter.ddol", "uradiance requires DDOL tracking and slash_go static restoration");
            return result;
        }
    }

    public sealed class AuraRadianceAdapter : NativeToggleAdapter
    {
        private readonly RadianceMaterialSnapshot _materials = new RadianceMaterialSnapshot();

        public AuraRadianceAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "auraRadiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (context.Manifest.EntryType != "AuraRadiance")
                result.AddError("adapter.entry", "auraRadiance adapter is bound to the global AuraRadiance Entry type");
            if (!context.Manifest.Cleanup.DestroyDdolSelectors.Contains("AuraSceneController"))
                result.AddError("adapter.ddol", "AuraSceneController must be declared for owned DDOL destruction");
            if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains("AuraInfiniteDash"))
                result.AddError("adapter.hero", "AuraInfiniteDash must be declared for Hero hook cleanup");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            _materials.Install(context.Log);
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            context.Log.Info("Aura-specific deactivation started");
            _materials.Uninstall();
            _materials.Restore();
            IEnumerator cleanup = base.Deactivate(context);
            while (cleanup.MoveNext()) yield return cleanup.Current;
            Type entryType = context.Assembly.GetType("AuraRadiance", false);
            FieldInfo spritesField = entryType?.GetField("Sprites", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (spritesField?.GetValue(null) is IList sprites)
            {
                foreach (object value in sprites.Cast<object>().ToArray())
                {
                    if (value is UnityEngine.Sprite sprite && sprite != null && sprite.texture != null)
                        UnityEngine.Object.Destroy(sprite.texture);
                    if (value is UnityEngine.Object unityObject && unityObject != null)
                        UnityEngine.Object.Destroy(unityObject);
                }
                sprites.Clear();
                context.Log.Info("Destroyed and cleared AuraRadiance sprite cache");
            }
            context.Log.Info("Aura-specific deactivation completed; supplemental DDOL, component, camera and static-field cleanup ran");
        }
    }
}
