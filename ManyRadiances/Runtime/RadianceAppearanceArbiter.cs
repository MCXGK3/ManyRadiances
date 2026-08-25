using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public enum RadianceSkinIntegrationState
    {
        Missing,
        Supported,
        Compatible,
        Unsupported,
        Failed
    }

    public sealed class RadianceAppearanceArbiter : IDisposable
    {
        public const string SupportedHash =
            "8d471261a7fb134496e6d9f9dbefd53a6d02c73b114ad8624e4e3e3be4c19020";

        private readonly LoadoutManager _loadouts;
        private readonly RuntimeLog _log;
        private readonly On.PlayMakerFSM.hook_OnEnable _fsmHook;
        private readonly Func<GameObject, GameObject> _poolCaptureHook;
        private readonly Func<GameObject, GameObject> _poolApplyHook;
        private readonly On.SpriteFlash.hook_flashFocusHeal _flashHook;
        private readonly RadianceVanillaVisualBaseline _vanilla;
        private RadianceVisualSession _session;
        private AppearanceRunner _runner;
        private Mod _radianceSkin;
        private bool _started;
        private bool _requested;
        private bool _inManagedScene;
        private bool _tookControl;
        private bool _hostControlEnabled;
        private bool _finishedLoadingObserved;
        private int _sceneHandle;
        private RadianceAppearanceMode _combatMode;
        private bool _hasCombatMode;
        private int _lastSkinId = -1;
        private string _compatibilityDetails;
        private readonly Dictionary<string, Sprite> _statueSprites = new Dictionary<string, Sprite>();

        public RadianceAppearanceArbiter(LoadoutManager loadouts, RuntimeLog log)
        {
            _loadouts = loadouts ?? throw new ArgumentNullException(nameof(loadouts));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _hostControlEnabled = _loadouts.HostEnabled;
            _vanilla = new RadianceVanillaVisualBaseline(_log);
            _fsmHook = OnFsmEnable;
            _poolCaptureHook = CapturePoolObject;
            _poolApplyHook = ApplyPoolObject;
            _flashHook = OnFlashFocusHeal;
        }

        public event Action SelectionChanged;
        public RadianceSkinIntegrationState IntegrationState { get; private set; }
        public string DetectedHash { get; private set; }
        public string DetectedVersion { get; private set; }
        public bool IsRadianceSkinSelectable => IsSelectableState(IntegrationState);
        public bool HostControlEnabled => _hostControlEnabled;
        public RadianceAppearanceMode CombatMode => _hasCombatMode ? _combatMode : EffectiveMode;
        public bool HasPendingCombatMode => _hasCombatMode && _combatMode != EffectiveMode;
        public string SelectedSkinName
        {
            get
            {
                if (!IsRadianceSkinSelectable || _radianceSkin == null) return "—";
                int id = ReadSkinId();
                if (!(GetField(_radianceSkin, "skinNames") is IList names) || id < 0 || id >= names.Count)
                    return "#" + id;
                return Convert.ToString(names[id]) ?? "#" + id;
            }
        }
        public string SelectionFingerprint => (HostControlEnabled ? "managed" : "pass-through") + ":" +
            (IsRadianceSkinSelectable
                ? $"{IntegrationState}:{DetectedVersion}:{ShortHash(DetectedHash)}:{ReadSkinId()}"
                : IntegrationState.ToString());
        public RadianceAppearanceMode EffectiveMode => ResolveEffectiveMode(
            _loadouts.AppearanceMode, IntegrationState);

        public static RadianceAppearanceMode ResolveEffectiveMode(
            RadianceAppearanceMode requested,
            RadianceSkinIntegrationState state) =>
            requested == RadianceAppearanceMode.RadianceSkin && !IsSelectableState(state)
                ? RadianceAppearanceMode.Module
                : requested;

        public static bool IsSelectableState(RadianceSkinIntegrationState state) =>
            state == RadianceSkinIntegrationState.Supported ||
            state == RadianceSkinIntegrationState.Compatible;

        public static bool IsTestedHash(string hash) =>
            string.Equals(hash, SupportedHash, StringComparison.OrdinalIgnoreCase);

        public string Status
        {
            get
            {
                switch (IntegrationState)
                {
                    case RadianceSkinIntegrationState.Supported:
                        return HostStatus($"tested {DetectedVersion ?? "unknown"} / {ShortHash(DetectedHash)}");
                    case RadianceSkinIntegrationState.Compatible:
                        return HostStatus($"structure-compatible (untested) {DetectedVersion ?? "unknown"} / " +
                                          ShortHash(DetectedHash));
                    case RadianceSkinIntegrationState.Unsupported:
                        return "incompatible structure: " + (_compatibilityDetails ?? "unknown reason");
                    case RadianceSkinIntegrationState.Failed:
                        return "detected but arbitration failed";
                    default:
                        return "not installed or disabled";
                }
            }
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            GameObject owner = new GameObject("ManyRadiances.AppearanceArbiter");
            UObject.DontDestroyOnLoad(owner);
            _runner = owner.AddComponent<AppearanceRunner>();
            _runner.Owner = this;
            On.PlayMakerFSM.OnEnable += _fsmHook;
            ModHooks.ObjectPoolSpawnHook += _poolCaptureHook;
            ModHooks.ObjectPoolSpawnHook += _poolApplyHook;
            On.SpriteFlash.flashFocusHeal += _flashHook;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += SceneLoaded;
            ModHooks.FinishedLoadingModsHook += FinishedLoadingMods;
            DetectRadianceSkin();
        }

        public void Dispose()
        {
            if (!_started) return;
            EndManagedScene();
            ModHooks.FinishedLoadingModsHook -= FinishedLoadingMods;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= SceneLoaded;
            On.SpriteFlash.flashFocusHeal -= _flashHook;
            ModHooks.ObjectPoolSpawnHook -= _poolApplyHook;
            ModHooks.ObjectPoolSpawnHook -= _poolCaptureHook;
            On.PlayMakerFSM.OnEnable -= _fsmHook;
            if (_tookControl) RestoreOriginalRadianceSkinHooks();
            if (_runner != null) UObject.Destroy(_runner.gameObject);
            foreach (Sprite sprite in _statueSprites.Values)
                if (sprite != null) UObject.Destroy(sprite);
            _statueSprites.Clear();
            _runner = null;
            _started = false;
        }

        public void BeginManagedScene(bool bossSequence)
        {
            EndManagedScene();
            if (!HostControlEnabled)
            {
                _log.Info("Appearance boundary skipped because the ManyRadiances host is disabled");
                return;
            }
            _requested = true;
            _combatMode = EffectiveMode;
            _hasCombatMode = true;
            _session = new RadianceVisualSession(this, _vanilla, _log);
            ReorderApplyHooksLast();
            _log.Info($"Appearance boundary armed; selected={_loadouts.AppearanceMode}; effective={EffectiveMode}; " +
                      $"bossSequence={bossSequence}; RadianceSkin={Status}");
        }

        internal void CaptureVanillaBaseline(
            Dictionary<string, Dictionary<string, GameObject>> preloadedObjects) =>
            _vanilla.Capture(preloadedObjects);

        public bool TrySetMode(RadianceAppearanceMode mode)
        {
            if (mode == RadianceAppearanceMode.RadianceSkin && !IsRadianceSkinSelectable) return false;
            _loadouts.AppearanceMode = mode;
            _log.Info($"Appearance mode changed to {mode}; combat applies at the next safe Radiance entry");
            NotifySelectionChanged("mode-change");
            return true;
        }

        public void SetHostControlEnabled(bool enabled)
        {
            bool changed = _hostControlEnabled != enabled;
            _hostControlEnabled = enabled;
            if (!_started) return;

            if (!enabled)
            {
                EndManagedScene();
                if (_tookControl)
                {
                    RestoreOriginalRadianceSkinHooks();
                    _tookControl = false;
                }
                if (changed) _log.Info("Released RadianceSkin hooks because the ManyRadiances host is disabled");
            }
            else
            {
                DetectRadianceSkin();
                if (changed) _log.Info("Reacquired appearance arbitration for the enabled ManyRadiances host");
            }
            NotifySelectionChanged("host-toggle");
            if (!enabled) RefreshOriginalRadianceSkinStatue();
        }

        public void RestoreStatueBaseline(SpriteRenderer renderer)
        {
            if (renderer == null || !IsRadianceSkinSelectable) return;
            Sprite original = GetField(GetField(_radianceSkin, "oriSkin"), "statue") as Sprite;
            if (original != null && renderer.sprite != original) renderer.sprite = original;
        }

        public bool ApplyStatue(SpriteRenderer renderer)
        {
            if (!HostControlEnabled || renderer == null || EffectiveMode != RadianceAppearanceMode.RadianceSkin ||
                !TryGetCurrentSkin(out object skin, out _)) return false;
            Texture2D texture = GetField(skin, "statue") as Texture2D;
            if (texture == null) return false;
            float ppu = renderer.sprite != null ? renderer.sprite.pixelsPerUnit : 64f;
            string key = texture.GetInstanceID() + ":" + ppu.ToString("R");
            if (!_statueSprites.TryGetValue(key, out Sprite sprite) || sprite == null)
            {
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), ppu);
                _statueSprites[key] = sprite;
            }
            renderer.sprite = sprite;
            renderer.sprite.name = "GG_statues_0014_13";
            return true;
        }

        internal bool TryGetCurrentSkin(out object skin, out object local)
        {
            skin = null;
            local = null;
            if (!IsRadianceSkinSelectable || _radianceSkin == null) return false;
            object settings = GetField(_radianceSkin, "set");
            int id = Convert.ToInt32(GetField(settings, "skinID") ?? 0);
            if (!(GetField(_radianceSkin, "skinNames") is IList names) ||
                id <= 0 || id >= names.Count || !(GetField(_radianceSkin, "skins") is IDictionary skins))
                return false;
            object key = names[id];
            if (key == null || !skins.Contains(key)) return false;
            skin = skins[key];
            local = GetField(skin, "local");
            return skin != null;
        }

        internal static object GetField(object target, string name) => target?.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(target);

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == SwitchCoordinator.RadianceScene && _requested)
            {
                _inManagedScene = true;
                _sceneHandle = scene.handle;
                _runner?.StartCoroutine(ApplyDeferred(scene.handle));
                return;
            }
            if (_inManagedScene || _requested) EndManagedScene();
        }

        private void EndManagedScene()
        {
            _requested = false;
            _inManagedScene = false;
            _sceneHandle = 0;
            _hasCombatMode = false;
            _session?.RestoreOwnedWrites();
            _session?.Dispose();
            _session = null;
        }

        private void OnFsmEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            bool managed = _requested && self != null && self.gameObject != null &&
                           self.gameObject.scene.name == SwitchCoordinator.RadianceScene;
            if (managed) _session?.Capture(self);
            orig(self);
            if (managed && _runner != null) _runner.StartCoroutine(ApplyDeferred(self.gameObject.scene.handle));
        }

        private IEnumerator ApplyDeferred(int handle)
        {
            yield return null;
            if (!_requested || _session == null) yield break;
            Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.handle != handle) yield break;
            _session.Apply(CombatMode);
        }

        private GameObject CapturePoolObject(GameObject value)
        {
            if (_requested) _session?.CapturePool(value);
            return value;
        }

        private GameObject ApplyPoolObject(GameObject value)
        {
            if (_requested) _session?.ApplyPool(value, CombatMode);
            return value;
        }

        private void OnFlashFocusHeal(On.SpriteFlash.orig_flashFocusHeal orig, SpriteFlash self)
        {
            orig(self);
            if (!_inManagedScene || CombatMode != RadianceAppearanceMode.RadianceSkin || self == null ||
                (self.gameObject.name != "Absolute Radiance" && self.gameObject.name != "Legs") ||
                !TryGetCurrentSkin(out _, out object local)) return;
            FieldInfo amount = typeof(SpriteFlash).GetField("amount",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object hitLight = GetField(local, "hitLight");
            if (amount != null && hitLight != null) amount.SetValue(self, Convert.ToSingle(hitLight));
        }

        private void ReorderApplyHooksLast()
        {
            On.PlayMakerFSM.OnEnable -= _fsmHook;
            On.PlayMakerFSM.OnEnable += _fsmHook;
            ModHooks.ObjectPoolSpawnHook -= _poolApplyHook;
            ModHooks.ObjectPoolSpawnHook += _poolApplyHook;
        }

        private void DetectRadianceSkin()
        {
            try
            {
                IMod found = ModHooks.GetAllMods(onlyEnabled: true).FirstOrDefault(mod =>
                    mod.GetType().FullName == "RadianceSkin.RadianceSkin");
                if (found == null)
                {
                    IntegrationState = RadianceSkinIntegrationState.Missing;
                    FallbackUnavailableSelection("RadianceSkin is missing or disabled");
                    return;
                }
                if (!(found is Mod entry))
                {
                    RejectCompatibility("RadianceSkin entry is not a Modding.Mod");
                    return;
                }
                _radianceSkin = entry;
                DetectedVersion = SafeVersion(found);
                string location = entry.GetType().Assembly.Location;
                DetectedHash = !string.IsNullOrWhiteSpace(location) && File.Exists(location)
                    ? ComputeSha256(location)
                    : null;
                RadianceSkinCompatibilityReport typeReport =
                    RadianceSkinCompatibilityProbe.InspectType(entry.GetType());
                if (!typeReport.IsCompatible)
                {
                    RejectCompatibility(typeReport.Summary);
                    return;
                }
                bool tested = IsTestedHash(DetectedHash);
                RadianceSkinIntegrationState compatibleState = tested
                    ? RadianceSkinIntegrationState.Supported
                    : RadianceSkinIntegrationState.Compatible;
                if (!_tookControl && !IsRadianceSkinInitialized())
                {
                    if (_finishedLoadingObserved)
                    {
                        RejectCompatibility("RadianceSkin fields exist but its skin collections were not initialized");
                        return;
                    }
                    IntegrationState = compatibleState;
                    _log.InfoOnce("radiance-skin.await-initialize",
                        $"RadianceSkin {CompatibilityLabel(tested)} build found before its Initialize; " +
                        $"version={DetectedVersion}; hash={DetectedHash ?? "unavailable"}; " +
                        "arbitration waits for FinishedLoadingMods");
                    return;
                }
                RadianceSkinCompatibilityReport runtimeReport =
                    RadianceSkinCompatibilityProbe.InspectRuntime(entry);
                if (!runtimeReport.IsCompatible)
                {
                    RejectCompatibility(runtimeReport.Summary);
                    return;
                }
                if (!HostControlEnabled)
                {
                    IntegrationState = compatibleState;
                    _compatibilityDetails = null;
                    _lastSkinId = ReadSkinId();
                    _log.InfoOnce("radiance-skin.host-pass-through",
                        $"RadianceSkin detected while ManyRadiances is disabled; original hooks remain active; " +
                        $"version={DetectedVersion}; hash={DetectedHash ?? "unavailable"}");
                    NotifySelectionChanged("integration-pass-through");
                    return;
                }
                if (!_tookControl)
                {
                    ((ITogglableMod)entry).Unload();
                    _tookControl = true;
                }
                IntegrationState = compatibleState;
                _compatibilityDetails = null;
                _lastSkinId = ReadSkinId();
                string message = $"RadianceSkin structural adapter active; trust={CompatibilityLabel(tested)}; " +
                                 $"version={DetectedVersion}; hash={DetectedHash ?? "unavailable"}; " +
                                 $"selectedSkin={_lastSkinId}";
                if (tested) _log.Info(message);
                else _log.WarnLimited("radiance-skin.structure-compatible-untested", message);
                NotifySelectionChanged("integration-ready");
            }
            catch (Exception exception)
            {
                IntegrationState = RadianceSkinIntegrationState.Failed;
                _log.Error("RadianceSkin detection/arbitration failed: " + exception);
                FallbackUnavailableSelection("RadianceSkin arbitration failed");
            }
        }

        private void RejectCompatibility(string reason)
        {
            _compatibilityDetails = reason;
            IntegrationState = RadianceSkinIntegrationState.Unsupported;
            _log.WarnLimited("radiance-skin.incompatible-structure",
                $"RadianceSkin compatibility probe rejected version={DetectedVersion ?? "unknown"}; " +
                $"hash={DetectedHash ?? "unavailable"}; reason={reason}");
            FallbackUnavailableSelection("RadianceSkin structure is incompatible: " + reason);
        }

        private static string CompatibilityLabel(bool tested) => tested ? "tested" : "compatible-untested";

        private static string SafeVersion(IMod mod)
        {
            try { return mod?.GetVersion() ?? "unknown"; }
            catch (Exception) { return "unknown"; }
        }

        private void FallbackUnavailableSelection(string reason)
        {
            if (!_finishedLoadingObserved && IntegrationState == RadianceSkinIntegrationState.Missing) return;
            if (_loadouts.AppearanceMode != RadianceAppearanceMode.RadianceSkin) return;
            _loadouts.AppearanceMode = RadianceAppearanceMode.Module;
            _log.Warn(reason + "; appearance fell back to Boss Module");
            NotifySelectionChanged("fallback");
        }

        internal void PollSelection()
        {
            if (!IsRadianceSkinSelectable) return;
            int current = ReadSkinId();
            if (current == _lastSkinId) return;
            _lastSkinId = current;
            _log.Info($"RadianceSkin selected skin changed to index {current}; refreshing workshop preview");
            NotifySelectionChanged("skin-selection");
        }

        private void NotifySelectionChanged(string reason)
        {
            Delegate[] handlers = SelectionChanged?.GetInvocationList();
            if (handlers == null) return;
            foreach (Action handler in handlers)
            {
                try { handler(); }
                catch (Exception exception)
                {
                    _log.Error($"RadianceSkin selection notification '{reason}' failed without rejecting the setting: " +
                               exception);
                }
            }
        }

        private int ReadSkinId() => Convert.ToInt32(GetField(GetField(_radianceSkin, "set"), "skinID") ?? 0);

        private void FinishedLoadingMods()
        {
            _finishedLoadingObserved = true;
            DetectRadianceSkin();
        }

        private bool IsRadianceSkinInitialized() =>
            GetField(_radianceSkin, "skinNames") is IList names && names.Count > 0;

        private void RestoreOriginalRadianceSkinHooks()
        {
            AttachOriginal(typeof(On.PlayMakerFSM), "OnEnable", "ReplaceSkin");
            AttachOriginal(typeof(ModHooks), "LanguageGetHook", "Changelanguage");
            AttachOriginal(typeof(ModHooks), "ObjectPoolSpawnHook", "RemoveOrbLight");
            AttachOriginal(typeof(On.SpriteFlash), "flashFocusHeal", "FlashLight");
            AttachOriginal(typeof(UnityEngine.SceneManagement.SceneManager), "activeSceneChanged", "FindStatue");
        }

        private void RefreshOriginalRadianceSkinStatue()
        {
            try
            {
                Scene current = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (!string.Equals(current.name, "GG_Workshop", StringComparison.Ordinal)) return;
                MethodInfo method = _radianceSkin?.GetType().GetMethod("FindStatue",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (method == null) return;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 2) method.Invoke(_radianceSkin, new object[] { default(Scene), current });
                else if (parameters.Length == 1) method.Invoke(_radianceSkin, new object[] { current });
                else if (parameters.Length == 0) method.Invoke(_radianceSkin, null);
            }
            catch (Exception exception)
            {
                _log.WarnLimited("radiance-skin.statue-pass-through",
                    "RadianceSkin hooks were restored, but its workshop preview could not be refreshed immediately: " +
                    exception.GetBaseException().Message);
            }
        }

        private string HostStatus(string value) => HostControlEnabled ? value : "pass-through / " + value;

        private void AttachOriginal(Type owner, string eventName, string methodName)
        {
            EventInfo eventInfo = owner.GetEvent(eventName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo method = _radianceSkin?.GetType().GetMethod(methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (eventInfo == null || method == null) return;
            Delegate handler = Delegate.CreateDelegate(eventInfo.EventHandlerType, _radianceSkin, method);
            eventInfo.AddEventHandler(null, handler);
        }

        private static string ComputeSha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static string ShortHash(string hash) => string.IsNullOrWhiteSpace(hash)
            ? "unknown"
            : hash.Substring(0, Math.Min(8, hash.Length));

        internal sealed class AppearanceRunner : MonoBehaviour
        {
            internal RadianceAppearanceArbiter Owner;
            private float _nextPoll;
            private void Update()
            {
                if (Time.unscaledTime < _nextPoll) return;
                _nextPoll = Time.unscaledTime + 0.25f;
                Owner?.PollSelection();
            }
        }
    }
}
