using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public sealed class AnyRadiance3Adapter : ExternalAdapterBase
    {
        private const string EntryType = "AnyRadiance.AnyRadiance";
        private const string RadianceType = "AnyRadiance.Radiance.Radiance";
        private const string KnightType = "AnyRadiance.Radiance.Knight";
        private static readonly Dictionary<string, string> ExactHashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["any-radiance-3"] = "9860e2ae26450c151e3eb0408dd4044be0b61085b71b9d152997111f74ac3f6c",
                ["quasar-radiance"] = "5c8aa8a823d889f4ff3a56c2d3f59437d0ca653f9555cf33e14fa4ba7047ed41"
            };
        private static readonly string[] RequiredComponentCleanup =
        {
            RadianceType, KnightType, "AnyRadiance.RadianceFinder", "AnyRadiance.SceneLoader"
        };
        private static readonly string[] RequiredFsmSnapshots =
        {
            "HeroController::Spell Control::Quake1 Down",
            "HeroController::Spell Control::Quake2 Down",
            "HeroController::Spell Control::Q2 Land"
        };

        private readonly AnyRadianceMusicSnapshot _music = new AnyRadianceMusicSnapshot();
        private readonly AnyRadianceSharedStateGuard _sharedState = new AnyRadianceSharedStateGuard();
        private UnityAction<Scene, LoadSceneMode> _sceneLoaded;
        private Func<string, string> _beforeSceneLoad;
        private bool _injectionRunning;
        private bool _sceneExitRestored;
        private bool _completionFallbackStarted;

        public AnyRadiance3Adapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "any3Restricted";

        internal static ModuleValidationResult ValidateManifestBinding(ModuleManifest manifest)
        {
            ModuleValidationResult result = new ModuleValidationResult();
            if (manifest == null || !ExactHashes.TryGetValue(manifest.Id ?? string.Empty, out string expectedHash))
            {
                result.AddError("adapter.module", "any3Restricted is only bound to Any Radiance 3 and Quasar Radiance");
                return result;
            }
            if (!string.Equals(manifest.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", $"any3Restricted requires exact SHA-256 {expectedHash}");
            if (!string.Equals(manifest.EntryType, EntryType, StringComparison.Ordinal))
                result.AddError("adapter.entry", $"any3Restricted requires Entry type {EntryType}");
            if (manifest.SupportLevel != ModuleSupportLevel.Experimental)
                result.AddError("adapter.support", "any3Restricted must remain Experimental until game-loop audit passes");
            if (manifest.Capabilities?.MutatesHeroFsm != true)
                result.AddError("adapter.heroFsm", "any3Restricted must declare mutatesHeroFsm=true");
            if (manifest.Preloads?.Count > 0)
                result.AddError("adapter.preloads", "The bound Any 3/Quasar binaries do not use Mod preloads");
            if (manifest.RequiresMods?.Contains("Vasi") != true)
                result.AddError("adapter.dependency", "The bound Any 3/Quasar binaries require Vasi");
            RequireAll(result, manifest.Cleanup?.RemoveComponentTypes, RequiredComponentCleanup, "cleanup.components");
            RequireAll(result, manifest.Cleanup?.RestoreFsmSnapshots, RequiredFsmSnapshots, "cleanup.fsm");
            if (manifest.Cleanup?.RestoreInstanceFields?.Any(value =>
                    value.StartsWith("PlayerData::", StringComparison.Ordinal) ||
                    value.StartsWith("HeroController::", StringComparison.Ordinal)) == true)
                result.AddError("cleanup.ownership",
                    "any3Restricted uses tracked writes and terminal signatures instead of broad PlayerData/Hero snapshots");
            return result;
        }

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            result.Merge(ValidateManifestBinding(context.Manifest));
            foreach (string typeName in RequiredComponentCleanup)
                if (context.Assembly?.GetType(typeName, false) == null)
                    result.AddError("adapter.type", $"Exact bound type is missing: {typeName}");
            if (ReflectiveUnloadAdapter.FindUnload(context.Entry) == null)
                result.AddError("adapter.unload", "Exact bound Entry no longer exposes Unload()");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            _sceneExitRestored = false;
            _completionFallbackStarted = false;
            ClearEntryCaches(context);
            ResetFrameworkState(context);
            _sharedState.BeginActivation(context);
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            int removed = Auditor.RemoveExternalCallbacks(context);
            context.Log.Info($"Suppressed {removed} module-owned save/language/statue callback(s); " +
                             "ManyRadiances now owns selection and scene injection");
            InstallSceneHandler(context);
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            RestoreSceneExitOnce(context, "module deactivation");
            UninstallSceneHandler();
            context.IsCallbacksBlocked = true;
            context.Lifetime.BlockCallbacks();
            context.Lifetime.DisableBehavioursAndStopCoroutines();
            int callbacks = Auditor.RemoveExternalCallbacks(context);
            int components = DestroyOwnedComponents(context);
            context.Log.Info($"Restricted pre-clean removed {callbacks} callback(s) and queued {components} component(s) for destruction");
            if (components > 0) yield return null;

            IEnumerator cleanup = Cleanup(context, () =>
            {
                MethodInfo unload = ReflectiveUnloadAdapter.FindUnload(context.Entry) ??
                                    throw new MissingMethodException(EntryType, "Unload");
                unload.Invoke(context.Entry, null);
            });
            while (cleanup.MoveNext()) yield return cleanup.Current;

            ClearEntryCaches(context);
            ResetFrameworkState(context);
            ClearCameraRumble(context.Log);
        }

        public override ModuleAuditResult Audit(ModuleContext context)
        {
            ModuleAuditResult result = base.Audit(context);
            foreach (string finding in _sharedState.Audit())
            {
                result.Add(finding);
                context.Log.Error("Shared-state audit: " + finding);
            }
            return result;
        }

        private void InstallSceneHandler(ModuleContext context)
        {
            UninstallSceneHandler();
            _sceneLoaded = (scene, mode) => OnSceneLoaded(context, scene, mode);
            _beforeSceneLoad = target => BeforeSceneLoad(context, target);
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += _sceneLoaded;
            ModHooks.BeforeSceneLoadHook += _beforeSceneLoad;
            context.Lifetime.TrackCleanup(UninstallSceneHandler);
            context.Log.Info("Installed host-owned GG_Radiance injection and pre-exit restoration; " +
                             "third-party statue handlers remain disabled");
        }

        private void UninstallSceneHandler()
        {
            if (_sceneLoaded != null)
            {
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= _sceneLoaded;
                _sceneLoaded = null;
            }
            if (_beforeSceneLoad != null)
            {
                ModHooks.BeforeSceneLoadHook -= _beforeSceneLoad;
                _beforeSceneLoad = null;
            }
            _injectionRunning = false;
        }

        private string BeforeSceneLoad(ModuleContext context, string targetScene)
        {
            string current = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (context.Descriptor.State == ModuleRuntimeState.Active &&
                string.Equals(current, SwitchCoordinator.RadianceScene, StringComparison.Ordinal))
                RestoreSceneExitOnce(context, $"BeforeSceneLoad {current} -> {targetScene}");
            return targetScene;
        }

        private void OnSceneLoaded(ModuleContext context, Scene scene, LoadSceneMode mode)
        {
            if (!string.Equals(scene.name, SwitchCoordinator.RadianceScene, StringComparison.Ordinal))
            {
                string activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
                if (context.Descriptor.State == ModuleRuntimeState.Active &&
                    !string.Equals(activeScene, SwitchCoordinator.RadianceScene, StringComparison.Ordinal))
                    RestoreSceneExitOnce(context, "safe sceneLoaded fallback: " + scene.name);
                return;
            }
            _sceneExitRestored = false;
            _completionFallbackStarted = false;
            if (context.Descriptor.State != ModuleRuntimeState.Active || BossSequenceController.IsInSequence ||
                _injectionRunning)
                return;
            GameManager owner = GameManager.instance;
            if (owner == null)
            {
                context.Log.Error("Cannot inject Any 3 architecture: GameManager is unavailable");
                return;
            }
            _injectionRunning = true;
            Coroutine coroutine = owner.StartCoroutine(InjectAfterSceneStart(context, scene));
            context.Lifetime.TrackCoroutine(owner, coroutine);
        }

        private IEnumerator InjectAfterSceneStart(ModuleContext context, Scene scene)
        {
            yield return null;
            Component added = null;
            try
            {
                if (context.Descriptor.State != ModuleRuntimeState.Active || !scene.IsValid() || !scene.isLoaded)
                    yield break;
                GameObject boss = Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(gameObject =>
                    gameObject != null && gameObject.scene == scene && gameObject.name == "Absolute Radiance");
                if (boss == null) throw new InvalidOperationException("Absolute Radiance was not found after one scene frame");

                Type radianceType = context.Assembly.GetType(RadianceType, true, false);
                added = boss.GetComponent(radianceType) ?? boss.AddComponent(radianceType);
                if (added == null) throw new InvalidOperationException($"Unity did not attach {RadianceType}");
                try { _music.Apply(context, scene); }
                catch (Exception musicError) { context.Log.Error(musicError, "Apply module music (boss injection remains active)"); }

                // Scene loading creates game-owned Hero effect DDOL roots after module activation.
                // Direct module DDOL calls are instrumented, so late scans only need behaviours.
                context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies, scanDdol: false);
                GameManager owner = GameManager.instance;
                if (owner != null)
                {
                    Coroutine monitor = owner.StartCoroutine(MonitorSceneLifecycle(context, scene, boss));
                    context.Lifetime.TrackCoroutine(owner, monitor);
                }
                int knightCount = HeroController.instance?.gameObject?
                    .GetComponents(context.Assembly.GetType(KnightType, true, false)).Length ?? 0;
                context.Log.Info($"Injected {RadianceType} from {context.Assembly.GetName().Name}; " +
                                 $"boss={boss.name}, knightComponents={knightCount}, sceneMode={modeName(scene)}");
            }
            catch (Exception exception)
            {
                context.Descriptor.LastError = exception.ToString();
                context.Log.Error(exception, "Host-owned Any 3/Quasar scene injection");
                _music.Restore(context.Log);
                if (added != null) UObject.Destroy(added);
            }
            finally
            {
                _injectionRunning = false;
            }
        }

        private IEnumerator MonitorSceneLifecycle(ModuleContext context, Scene scene, GameObject boss)
        {
            float prepareDeadline = Time.realtimeSinceStartup + 15f;
            bool prepared = false;
            while (context.Descriptor.State == ModuleRuntimeState.Active && scene.isLoaded &&
                   Time.realtimeSinceStartup < prepareDeadline)
            {
                if (_sharedState.TryPrepareScene(context, boss))
                {
                    prepared = true;
                    context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies, scanDdol: false);
                    break;
                }
                yield return null;
            }
            if (!prepared)
            {
                context.Log.Error("Any 3 shared-state guard did not observe completed boss Awake within 15 seconds");
                yield break;
            }

            FieldInfo phaseField = context.Assembly.GetType(RadianceType, false)?
                .GetField("_phase", BindingFlags.Instance | BindingFlags.NonPublic);
            Component radiance = boss.GetComponent(context.Assembly.GetType(RadianceType, true, false));
            HealthManager health = boss.GetComponent<HealthManager>();
            int lastPhase = -1;
            float finalDeathObservedAt = -1f;
            while (context.Descriptor.State == ModuleRuntimeState.Active && scene.isLoaded && boss != null)
            {
                int phase = ReadPhase(phaseField, radiance);
                if (phase != lastPhase)
                {
                    lastPhase = phase;
                    context.Log.Info($"Observed Any 3 phase={phase}; hp={health?.hp}; " +
                                     $"position={boss.transform.position}; hudOut={IsHudOut()}");
                }
                if (phase >= 3 && health != null && health.hp <= 0)
                {
                    _sharedState.MarkTerminalStateOwned(context.Log);
                    if (finalDeathObservedAt < 0)
                    {
                        finalDeathObservedAt = Time.realtimeSinceStartup;
                        context.Log.Warn($"Observed Any 3 final death at {boss.transform.position}; " +
                                         "starting 18-second completion watchdog");
                    }
                    else if (!_completionFallbackStarted &&
                             Time.realtimeSinceStartup - finalDeathObservedAt >= 18f)
                    {
                        _completionFallbackStarted = true;
                        context.Log.Error("Any 3 final death did not leave GG_Radiance within 18 seconds; " +
                                          "running host completion fallback");
                        RestoreSceneExitOnce(context, "final-death watchdog");
                        BossSceneController controller = BossSceneController.Instance;
                        if (controller != null) controller.EndBossScene();
                        else context.Log.Error("Completion fallback could not find BossSceneController.Instance");
                        yield break;
                    }
                }
                yield return null;
            }
        }

        private void RestoreSceneExitOnce(ModuleContext context, string reason)
        {
            if (_sceneExitRestored) return;
            _sceneExitRestored = true;
            _music.Restore(context.Log);
            _sharedState.RestoreBeforeSceneExit(context, reason);
            ClearCameraRumble(context.Log);
        }

        private static int ReadPhase(FieldInfo field, Component radiance)
        {
            try { return field == null || radiance == null ? -1 : Convert.ToInt32(field.GetValue(radiance)); }
            catch (Exception) { return -1; }
        }

        private static bool IsHudOut()
        {
            try { return PlayMakerGlobals.Instance?.Variables?.GetFsmBool("Is HUD Out")?.Value == true; }
            catch (Exception) { return false; }
        }

        private static string modeName(Scene scene) => scene.isLoaded ? "loaded" : "unloaded";

        private static int DestroyOwnedComponents(ModuleContext context)
        {
            Component[] owned = Resources.FindObjectsOfTypeAll<Component>()
                .Where(component => component != null && context.OwnsAssembly(component.GetType().Assembly))
                .ToArray();
            foreach (Component component in owned) UObject.Destroy(component);
            return owned.Length;
        }

        private static void ClearEntryCaches(ModuleContext context)
        {
            foreach (string fieldName in new[] { "AudioClips", "GameObjects", "Particles" })
            {
                FieldInfo field = context.Entry?.GetType().GetField(fieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field?.GetValue(context.Entry) is IDictionary values && values.Count > 0)
                {
                    int count = values.Count;
                    values.Clear();
                    context.Log.Info($"Cleared Entry cache {fieldName} ({count} item(s))");
                }
            }
        }

        private static void ResetFrameworkState(ModuleContext context)
        {
            FieldInfo tracked = context.Assembly?.GetType("HKAIFramework.RandomUtil", false)?
                .GetField("_trackedItems", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (tracked?.GetValue(null) is IDictionary items && items.Count > 0)
            {
                int count = items.Count;
                items.Clear();
                context.Log.Info($"Cleared HKAIFramework.RandomUtil tracked state ({count} item(s))");
            }

            foreach (Type type in SafeTypes(context.Assembly))
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                object value;
                try { value = field.GetValue(null); }
                catch (Exception) { continue; }
                if (value == null) continue;
                string backingName = value.GetType().FullName == "HKAIFramework.ActionSequence"
                    ? "<CurrentAction>k__BackingField"
                    : value.GetType().FullName == "HKAIFramework.ActionSet" ? "<CurrentSequence>k__BackingField" : null;
                value.GetType().GetField(backingName ?? string.Empty,
                    BindingFlags.Instance | BindingFlags.NonPublic)?.SetValue(value, null);
            }
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            if (assembly == null) return Enumerable.Empty<Type>();
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return exception.Types.Where(type => type != null); }
        }

        private static void ClearCameraRumble(ModuleLog log)
        {
            try
            {
                PlayMakerFSM shake = GameCameras.instance?.cameraShakeFSM;
                FsmBool medium = shake?.FsmVariables?.GetFsmBool("RumblingMed");
                FsmBool big = shake?.FsmVariables?.GetFsmBool("RumblingBig");
                if (medium != null) medium.Value = false;
                if (big != null) big.Value = false;
            }
            catch (Exception exception) { log.Error(exception, "Clear camera rumble state"); }
        }

        private static void RequireAll(ModuleValidationResult result, IEnumerable<string> actual,
            IEnumerable<string> required, string code)
        {
            HashSet<string> values = new HashSet<string>(actual ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (string item in required)
                if (!values.Contains(item)) result.AddError(code, $"Required cleanup selector is missing: {item}");
        }
    }
}
