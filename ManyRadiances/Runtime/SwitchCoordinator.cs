using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public sealed class SwitchCoordinator : IDisposable
    {
        public const string RadianceScene = "GG_Radiance";

        private readonly LoadoutManager _loadouts;
        private readonly ConflictResolver _conflicts;
        private readonly ModuleHost _host;
        private readonly RadianceAppearanceArbiter _appearance;
        private readonly PantheonCompletionGuard _pantheonCompletion;
        private readonly RuntimeLog _log;
        private readonly List<ModuleDescriptor> _active = new List<ModuleDescriptor>();
        private RuntimeCoroutineRunner _runner;
        private bool _started;
        private bool _safeSceneObserved;
        private bool _hasEnteredRadiance;
        private bool _deactivationRunning;
        private LoadoutProfile _appliedProfile;
        private bool _appliedHostEnabled;
        private bool _appliedPantheonEnabled;
        private readonly List<string> _pantheonBlockers = new List<string>();

        public SwitchCoordinator(
            LoadoutManager loadouts,
            ConflictResolver conflicts,
            ModuleHost host,
            RadianceAppearanceArbiter appearance,
            RuntimeLog log)
        {
            _loadouts = loadouts ?? throw new ArgumentNullException(nameof(loadouts));
            _conflicts = conflicts ?? throw new ArgumentNullException(nameof(conflicts));
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _pantheonCompletion = new PantheonCompletionGuard(_log);
            _appliedProfile = _loadouts.Current.Clone();
            _appliedHostEnabled = _loadouts.HostEnabled;
            _appliedPantheonEnabled = _loadouts.EnableInPantheons;
        }

        public bool IsDirty { get; private set; }
        public bool IsRestartLocked { get; private set; }
        public string LastFailure { get; private set; }
        public ConflictResolution LastResolution { get; private set; }
        public IReadOnlyList<ModuleDescriptor> ActiveModules => _active;
        public IReadOnlyList<string> PantheonBlockers => _pantheonBlockers;
        public bool IsHostApplied => _appliedHostEnabled;
        public bool IsPantheonApplied => _appliedPantheonEnabled;
        public LoadoutProfile AppliedProfile => _appliedProfile?.Clone();
        public bool HasPendingChange => _appliedHostEnabled != _loadouts.HostEnabled ||
                                        _appliedPantheonEnabled != _loadouts.EnableInPantheons ||
                                        _appearance.HasPendingCombatMode ||
                                        !Equivalent(_appliedProfile, _loadouts.Pending);
        public string GetAppliedMode(string moduleId) => _appliedProfile?.GetMode(moduleId);

        public void ReloadAppliedConfiguration()
        {
            if (_started || _active.Count > 0) return;
            _appliedProfile = _loadouts.Current.Clone();
            _appliedHostEnabled = _loadouts.HostEnabled;
            _appliedPantheonEnabled = _loadouts.EnableInPantheons;
            _appearance.SetHostControlEnabled(_appliedHostEnabled);
            _log.Info("SwitchCoordinator adopted settings loaded by Modding API: " +
                      LoadoutManager.Describe(_appliedProfile));
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            GameObject runnerObject = new GameObject("ManyRadiances.RuntimeCoordinator");
            UObject.DontDestroyOnLoad(runnerObject);
            _runner = runnerObject.AddComponent<RuntimeCoroutineRunner>();
            string currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            _safeSceneObserved = !string.Equals(currentScene, RadianceScene, StringComparison.Ordinal);
            _appliedHostEnabled = _loadouts.HostEnabled;
            _appliedPantheonEnabled = _loadouts.EnableInPantheons;
            _appearance.SetHostControlEnabled(_appliedHostEnabled);
            ModHooks.BeforeSceneLoadHook += BeforeSceneLoad;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += SceneLoaded;
            _log.Info($"SwitchCoordinator started; currentScene={currentScene}; safe={_safeSceneObserved}; " +
                      $"sceneBoundarySource=SceneManager.sceneLoaded; current={LoadoutManager.Describe(_loadouts.Current)}; " +
                       $"pending={LoadoutManager.Describe(_loadouts.Pending)}; hostEnabled={_appliedHostEnabled}");
        }

        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            ModHooks.BeforeSceneLoadHook -= BeforeSceneLoad;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= SceneLoaded;
            if (_runner != null) _runner.StopAllCoroutines();
            _pantheonCompletion.Dispose();
            _host.EmergencyUnloadAll();
            _active.Clear();
            if (_runner != null) UObject.Destroy(_runner.gameObject);
            _runner = null;
            _log.Info("SwitchCoordinator stopped and hooks removed");
        }

        public ConflictResolution ValidatePending()
        {
            LastResolution = _conflicts.Resolve(_loadouts.Pending);
            return LastResolution;
        }

        public void LockForExternalMod(string description)
        {
            IsRestartLocked = true;
            LastFailure = "Conflicting Modding API module is already loaded: " + description;
            _log.Error(LastFailure);
        }

        public void NotifyHostSettingChanged()
        {
            if (!_started) return;
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            _log.Info($"Host switch change deferred until a safe scene; requested={_loadouts.HostEnabled}; " +
                      $"applied={_appliedHostEnabled}; scene={scene}; active={_active.Count}");
        }

        public void NotifyPantheonSettingChanged()
        {
            if (!_started) return;
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            _log.Info($"Pantheon setting change deferred until a safe scene; " +
                      $"requested={_loadouts.EnableInPantheons}; applied={_appliedPantheonEnabled}; " +
                      $"scene={scene}; active={_active.Count}");
        }

        private string BeforeSceneLoad(string targetScene)
        {
            string currentScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            _log.Info($"BeforeSceneLoad current={currentScene}; target={targetScene}; safeObserved={_safeSceneObserved}; " +
                      $"deactivationRunning={_deactivationRunning}; active=[{string.Join(",", _active.Select(module => module.Id))}]; " +
                      $"pending={LoadoutManager.Describe(_loadouts.Pending)}");
            if (!string.Equals(targetScene, RadianceScene, StringComparison.Ordinal)) return targetScene;
            try
            {
                bool bossSequence = BossSequenceController.IsInSequence;
                if (_active.Count > 0)
                {
                    _log.Info("GG_Radiance requested while modules are still active; treating this as a direct battle reload " +
                              "and preserving the current active loadout");
                    BeginManagedBoundary(bossSequence);
                    return targetScene;
                }
                if (!_safeSceneObserved)
                {
                    _log.Info("No safe non-Radiance scene was observed; pending loadout remains deferred");
                    BeginManagedBoundary(bossSequence);
                    return targetScene;
                }

                ApplyHostSettingAtSafeBoundary("GG_Radiance activation boundary");
                ApplyPantheonSettingAtSafeBoundary("GG_Radiance activation boundary");
                if (!_appliedHostEnabled)
                {
                    _pantheonBlockers.Clear();
                    _pantheonCompletion.Disarm();
                    _log.Info("ManyRadiances host is disabled; entering untouched vanilla Absolute Radiance");
                    return targetScene;
                }
                if (bossSequence && !_appliedPantheonEnabled)
                {
                    _pantheonBlockers.Clear();
                    _log.Info("BossSequence detected while Enable in Pantheons is off; keeping vanilla Absolute Radiance");
                    BeginManagedBoundary(bossSequence: true);
                    return targetScene;
                }
                if (IsDirty || IsRestartLocked)
                {
                    _log.Error("Runtime is locked; refusing a new module combination until game restart");
                    BeginManagedBoundary(bossSequence);
                    return targetScene;
                }

                ApplyPendingAtBoundary(bossSequence);
            }
            catch (Exception exception)
            {
                LastFailure = exception.ToString();
                _log.Error($"BeforeSceneLoad activation failed; falling back to vanilla: {exception}");
                BeginManagedBoundary(BossSequenceController.IsInSequence);
            }
            return targetScene;
        }

        private void ApplyPendingAtBoundary(bool bossSequence)
        {
            LoadoutProfile pending = _loadouts.Pending.Clone();
            _log.Info("Resolving pending profile at activation boundary: " + LoadoutManager.Describe(pending));
            ConflictResolution resolution = _conflicts.Resolve(pending);
            LastResolution = resolution;
            foreach (string warning in resolution.Warnings) _log.Warn($"Loadout '{pending.Name}': {warning}");
            if (!resolution.IsValid)
            {
                LastFailure = string.Join("; ", resolution.Errors);
                foreach (string error in resolution.Errors) _log.Error($"Loadout '{pending.Name}': {error}");
                _log.Warn("Invalid pending loadout was not applied; entering vanilla Radiance");
                BeginManagedBoundary(bossSequence);
                return;
            }
            _pantheonBlockers.Clear();
            if (bossSequence)
            {
                PantheonGateResult gate = PantheonSafetyGate.Evaluate(
                    _loadouts.EnableInPantheons, resolution.OrderedModules);
                _pantheonBlockers.AddRange(gate.Blockers);
                if (_pantheonBlockers.Count > 0)
                {
                    LastFailure = "Pantheon loadout blocked by: " + string.Join(", ", _pantheonBlockers);
                    _log.Warn($"Pantheon strict gate rejected the entire module combination; blockers=[{string.Join(",", _pantheonBlockers)}]; entering vanilla Radiance");
                    BeginManagedBoundary(bossSequence: true);
                    return;
                }
            }
            _log.Info("Resolved activation order: [" +
                      string.Join(",", resolution.OrderedModules.Select(module => module.Id)) + "]");

            List<ModuleDescriptor> activatedThisAttempt = new List<ModuleDescriptor>();
            bool startupActivation = !_hasEnteredRadiance;
            try
            {
                foreach (ModuleDescriptor module in resolution.OrderedModules)
                {
                    _log.Info($"Activating module '{module.Id}' ({module.State})");
                    _host.ActivateSynchronously(module, pending, startupActivation, bossSequence);
                    activatedThisAttempt.Add(module);
                }
            }
            catch (Exception activationError)
            {
                _log.Error($"Loadout activation failed, rolling back {activatedThisAttempt.Count} module(s): {activationError}");
                RollbackActivated(activatedThisAttempt);
                if (resolution.OrderedModules.Any(module => module.State == ModuleRuntimeState.Dirty))
                    IsDirty = true;
                LastFailure = activationError.ToString();
                throw;
            }

            _active.AddRange(activatedThisAttempt);
            _loadouts.MarkApplied(pending.Id);
            _appliedProfile = pending.Clone();
            LastFailure = null;
            _safeSceneObserved = false;
            BeginManagedBoundary(bossSequence);
            _log.Info($"Applied loadout '{pending.Name}' with {_active.Count} module(s) before {RadianceScene}; bossSequence={bossSequence}");
        }

        private void RollbackActivated(IEnumerable<ModuleDescriptor> activated)
        {
            foreach (ModuleDescriptor module in activated.Reverse())
            {
                try
                {
                    CoroutineExecution.RunWithoutWaiting(_host.Deactivate(module));
                }
                catch (RestartRequiredTransitionException exception)
                {
                    IsRestartLocked = true;
                    _log.Error(exception.ToString());
                }
                catch (Exception exception)
                {
                    IsDirty = true;
                    _log.Error($"Rollback failed for {module.Id}: {exception}");
                }
            }
        }

        private void SceneLoaded(Scene current, LoadSceneMode mode)
        {
            _log.Info($"Unity sceneLoaded current={current.name}; mode={mode}; loaded={current.isLoaded}");
            HandleSceneChanged(current.name);
        }

        private void HandleSceneChanged(string targetScene)
        {
            _log.Info($"SceneChanged target={targetScene}; active=[{string.Join(",", _active.Select(module => module.Id))}]; " +
                      $"deactivationRunning={_deactivationRunning}; pendingChange={HasPendingChange}");
            if (string.Equals(targetScene, RadianceScene, StringComparison.Ordinal))
            {
                _hasEnteredRadiance = true;
                _safeSceneObserved = false;
                _log.Info($"Entered {RadianceScene}; active=[{string.Join(", ", _active.Select(module => module.Id))}]");
                return;
            }

            _safeSceneObserved = true;
            _pantheonCompletion.Disarm();
            if (_active.Count == 0 || _deactivationRunning)
            {
                if (_active.Count == 0 && !_deactivationRunning)
                {
                    ApplyHostSettingAtSafeBoundary("sceneLoaded " + targetScene);
                    ApplyPantheonSettingAtSafeBoundary("sceneLoaded " + targetScene);
                }
                return;
            }
            _deactivationRunning = true;
            _runner.StartCoroutine(DeactivateAfterSafeScene(targetScene));
        }

        private IEnumerator DeactivateAfterSafeScene(string safeScene)
        {
            _log.Info($"Observed safe scene '{safeScene}'; waiting one frame before reverse-order deactivation");
            yield return null;
            List<ModuleDescriptor> deactivated = new List<ModuleDescriptor>();
            foreach (ModuleDescriptor module in _active.AsEnumerable().Reverse().ToArray())
            {
                _log.Info($"Beginning reverse-order deactivation of '{module.Id}' ({module.State}) in safe scene '{safeScene}'");
                IEnumerator routine = null;
                Exception failure = null;
                try { routine = _host.Deactivate(module); }
                catch (Exception exception) { failure = exception; }

                while (failure == null)
                {
                    bool moved = false;
                    object yielded = null;
                    try
                    {
                        moved = routine.MoveNext();
                        if (moved) yielded = routine.Current;
                    }
                    catch (Exception exception) { failure = exception; }
                    if (failure != null || !moved) break;
                    yield return yielded;
                }

                if (failure != null)
                {
                    HandleDeactivationFailure(module, failure);
                    break;
                }
                deactivated.Add(module);
                _log.Info($"Completed deactivation of '{module.Id}'; state={module.State}; " +
                          $"auditClean={module.LastAudit?.IsClean}; findings={module.LastAudit?.Findings.Count ?? 0}");
            }

            foreach (ModuleDescriptor module in deactivated) _active.Remove(module);
            _deactivationRunning = false;
            ApplyHostSettingAtSafeBoundary("completed module deactivation in " + safeScene);
            ApplyPantheonSettingAtSafeBoundary("completed module deactivation in " + safeScene);
            if (!IsDirty && !IsRestartLocked)
                _log.Info("All active modules were behavior-unloaded; pending loadout may apply on next entry");
        }

        private void HandleDeactivationFailure(ModuleDescriptor module, Exception exception)
        {
            LastFailure = exception.ToString();
            if (exception is RestartRequiredTransitionException)
            {
                IsRestartLocked = true;
                _log.Error($"Restart required: {exception.Message}");
            }
            else
            {
                IsDirty = true;
                _log.Error($"Runtime locked Dirty while deactivating {module.Id}: {exception}");
            }
        }

        private void BeginManagedBoundary(bool bossSequence)
        {
            if (_appliedHostEnabled) _appearance.BeginManagedScene(bossSequence);
            if (bossSequence && _appliedHostEnabled && _active.Count > 0)
                _pantheonCompletion.Arm(_active);
            else
                _pantheonCompletion.Disarm();
        }

        private void ApplyHostSettingAtSafeBoundary(string reason)
        {
            bool requested = _loadouts.HostEnabled;
            bool changed = requested != _appliedHostEnabled ||
                           requested != _appearance.HostControlEnabled;
            _appliedHostEnabled = requested;
            _appearance.SetHostControlEnabled(requested);
            if (!requested) _pantheonCompletion.Disarm();
            if (changed)
                _log.Info($"Applied ManyRadiances host switch at safe boundary; enabled={requested}; reason={reason}");
        }

        private void ApplyPantheonSettingAtSafeBoundary(string reason)
        {
            bool requested = _loadouts.EnableInPantheons;
            if (requested == _appliedPantheonEnabled) return;
            _appliedPantheonEnabled = requested;
            _log.Info($"Applied Pantheon setting at safe boundary; enabled={requested}; reason={reason}");
        }

        private static bool Equivalent(LoadoutProfile left, LoadoutProfile right)
        {
            if (left == null || right == null) return ReferenceEquals(left, right);
            return string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase) &&
                   left.GetModuleIds().SequenceEqual(right.GetModuleIds(), StringComparer.OrdinalIgnoreCase) &&
                   ModesEquivalent(left.ModuleModes, right.ModuleModes);
        }

        private static bool ModesEquivalent(
            IDictionary<string, string> left,
            IDictionary<string, string> right)
        {
            left ??= new Dictionary<string, string>();
            right ??= new Dictionary<string, string>();
            if (left.Count != right.Count) return false;
            return left.All(pair => right.TryGetValue(pair.Key, out string value) &&
                                    string.Equals(pair.Value, value, StringComparison.OrdinalIgnoreCase));
        }
    }

    internal sealed class RuntimeCoroutineRunner : MonoBehaviour { }
}
