using HutongGames.PlayMaker;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Preserves only the vanilla Godhome completion states while module hooks patch the boss.
    /// Attack states and player-owned/DEBUG state are intentionally outside this guard.
    /// </summary>
    public sealed class PantheonCompletionGuard : IDisposable
    {
        private static readonly string[] ControlTerminalStates =
        {
            "Final Impact", "Kill Hit", "Final Stream", "Final Explode",
            "Ending Scene", "Godseeker Dialogue", "Return to workshop"
        };

        private static readonly string[] DreamReturnStates =
        {
            "Fade Out", "New Scene", "Idle", "Get PlayerData", "Statue", "Door",
            "Heal", "Cinematic?", "Cinematic", "Change Scene", "Get Scene D", "Get Scene E"
        };

        private readonly RuntimeLog _log;
        private readonly Dictionary<int, GuardedFsmSnapshot> _snapshots =
            new Dictionary<int, GuardedFsmSnapshot>();
        private readonly On.PlayMakerFSM.hook_OnEnable _onEnable;
        private readonly On.PlayMakerFSM.hook_Start _onStart;
        private PantheonGuardRunner _runner;
        private bool _armed;
        private int _generation;

        public PantheonCompletionGuard(RuntimeLog log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _onEnable = OnFsmEnable;
            _onStart = OnFsmStart;
        }

        public bool IsArmed => _armed;
        public int CapturedFsmCount => _snapshots.Count;
        public static IReadOnlyList<string> ProtectedControlStates => ControlTerminalStates;
        public static IReadOnlyList<string> ProtectedDreamReturnStates => DreamReturnStates;

        public void Arm(IEnumerable<ModuleDescriptor> modules)
        {
            Disarm(log: false);
            _armed = true;
            _generation++;
            GameObject owner = new GameObject("ManyRadiances.PantheonCompletionGuard");
            UObject.DontDestroyOnLoad(owner);
            _runner = owner.AddComponent<PantheonGuardRunner>();
            _runner.Owner = this;

            // Installed after module adapters so this wrapper snapshots before, then restores after,
            // their OnEnable/Start callbacks return.
            On.PlayMakerFSM.OnEnable += _onEnable;
            On.PlayMakerFSM.Start += _onStart;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += SceneLoaded;
            _log.Info("Pantheon completion guard armed after modules; protectedStates=[" +
                      string.Join(",", ControlTerminalStates) + "]; modules=[" +
                      string.Join(",", (modules ?? Enumerable.Empty<ModuleDescriptor>()).Select(value => value.Id)) + "]");
        }

        public void Disarm() => Disarm(log: true);

        public void Dispose() => Disarm(log: false);

        private void Disarm(bool log)
        {
            if (_armed)
            {
                On.PlayMakerFSM.OnEnable -= _onEnable;
                On.PlayMakerFSM.Start -= _onStart;
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= SceneLoaded;
            }
            bool hadState = _armed || _snapshots.Count > 0;
            _armed = false;
            _snapshots.Clear();
            if (_runner != null) UObject.Destroy(_runner.gameObject);
            _runner = null;
            if (log && hadState) _log.Info("Pantheon completion guard disarmed in a safe scene");
        }

        private void OnFsmEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            GuardedFsmSnapshot snapshot = Capture(self, "OnEnable");
            orig(self);
            Restore(snapshot, "OnEnable module chain");
        }

        private void OnFsmStart(On.PlayMakerFSM.orig_Start orig, PlayMakerFSM self)
        {
            GuardedFsmSnapshot snapshot = Capture(self, "Start");
            orig(self);
            Restore(snapshot, "Start module chain");
        }

        private GuardedFsmSnapshot Capture(PlayMakerFSM self, string source)
        {
            if (!_armed || self == null || self.gameObject == null ||
                !BossSequenceController.IsInSequence) return null;
            string objectName = Normalize(self.gameObject.name);
            string[] states = null;
            if (objectName == "absoluteradiance" && self.FsmName == "Control")
                states = ControlTerminalStates;
            else if (objectName == "bossscenecontroller" && self.FsmName == "Dream Return")
                states = DreamReturnStates;
            if (states == null) return null;

            int id = self.GetInstanceID();
            int availableStateCount = (self.FsmStates ?? Array.Empty<FsmState>())
                .Count(state => state != null && states.Contains(state.Name));
            if (_snapshots.TryGetValue(id, out GuardedFsmSnapshot existing) &&
                existing.StateCount >= availableStateCount) return existing;
            if (existing != null)
                _log.Info($"Pantheon completion guard is recapturing {self.gameObject.name}/{self.FsmName}; " +
                          $"previousStates={existing.StateCount}, availableStates={availableStateCount}, source={source}");
            GuardedFsmSnapshot snapshot = new GuardedFsmSnapshot(self, states);
            _snapshots[id] = snapshot;
            _log.Info($"Pantheon completion guard captured {snapshot.StateCount} state(s) from " +
                      $"{self.gameObject.name}/{self.FsmName} before {source}");
            return snapshot;
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_armed || !string.Equals(scene.name, SwitchCoordinator.RadianceScene,
                    StringComparison.Ordinal)) return;
            RestoreAll("sceneLoaded tail");
            if (_runner != null) _runner.StartCoroutine(RestoreAfterStartup(_generation, scene.handle));
        }

        private IEnumerator RestoreAfterStartup(int generation, int sceneHandle)
        {
            for (int frame = 1; frame <= 3; frame++)
            {
                yield return null;
                if (!_armed || generation != _generation) yield break;
                Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (!scene.IsValid() || scene.handle != sceneHandle ||
                    !string.Equals(scene.name, SwitchCoordinator.RadianceScene, StringComparison.Ordinal)) yield break;
                RestoreAll("startup frame " + frame);
            }
        }

        private void RestoreAll(string source)
        {
            int restored = 0;
            foreach (GuardedFsmSnapshot snapshot in _snapshots.Values)
                restored += snapshot.RestoreChangedStates();
            if (restored > 0)
                _log.WarnLimited("pantheon.completion-restored",
                    $"Pantheon completion guard restored {restored} module-modified terminal state(s) at {source}");
        }

        private void Restore(GuardedFsmSnapshot snapshot, string source)
        {
            int restored = snapshot?.RestoreChangedStates() ?? 0;
            if (restored > 0)
                _log.WarnLimited("pantheon.completion-restored",
                    $"Pantheon completion guard restored {restored} module-modified terminal state(s) after {source}");
        }

        private static string Normalize(string value) => new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private sealed class GuardedFsmSnapshot
        {
            private readonly List<StateSnapshot> _states;

            internal GuardedFsmSnapshot(PlayMakerFSM fsm, IEnumerable<string> names)
            {
                HashSet<string> selected = new HashSet<string>(names, StringComparer.Ordinal);
                _states = (fsm.FsmStates ?? Array.Empty<FsmState>())
                    .Where(state => state != null && selected.Contains(state.Name))
                    .Select(state => new StateSnapshot(state))
                    .ToList();
            }

            internal int StateCount => _states.Count;
            internal int RestoreChangedStates() => _states.Count(state => state.RestoreIfChanged());
        }

        private sealed class StateSnapshot
        {
            private readonly FsmState _state;
            private readonly FsmStateAction[] _actions;
            private readonly FsmTransition[] _transitions;

            internal StateSnapshot(FsmState state)
            {
                _state = state;
                _actions = state.Actions?.ToArray() ?? Array.Empty<FsmStateAction>();
                _transitions = state.Transitions?.ToArray() ?? Array.Empty<FsmTransition>();
            }

            internal bool RestoreIfChanged()
            {
                if (_state == null) return false;
                bool changed = !Same(_state.Actions, _actions) || !Same(_state.Transitions, _transitions);
                if (!changed) return false;
                _state.Actions = _actions.ToArray();
                _state.Transitions = _transitions.ToArray();
                return true;
            }

            private static bool Same<T>(T[] left, T[] right) where T : class =>
                left != null && right != null && left.Length == right.Length &&
                left.Zip(right, ReferenceEquals).All(value => value);
        }
    }

    internal sealed class PantheonGuardRunner : MonoBehaviour
    {
        internal PantheonCompletionGuard Owner;
    }
}
