using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public sealed class BiblicalLasersAdapter : ExternalAdapterBase
    {
        private const string Hash = "ddcc0262cd2a331ba9df6bebbad3f6f200301209130ef6993f3eef8d797e7ef1";
        private Modding.Delegates.OnEnableEnemyHandler _enemyHook;
        private readonly List<BiblicalLaserFsmGuard> _guards = new List<BiblicalLaserFsmGuard>();

        public BiblicalLasersAdapter(LeakAuditor auditor, PreloadBroker preloads) : base(auditor, preloads) { }
        public override string Id => "biblicalLasers";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!string.Equals(context.Descriptor.Id, "biblically-accurate-lasers", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(context.Descriptor.SourceSha256, Hash, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", "Biblical Lasers adapter is bound to the exact supported DLL hash");
            if (!string.Equals(context.Manifest.EntryType,
                    "BiblicallyAccurateLasers.BiblicallyAccurateLasers", StringComparison.Ordinal))
                result.AddError("adapter.entry", "Unexpected Biblical Lasers Entry type");
            bool hasPreload = context.Manifest.Preloads.Any(value => value.Scene == "GG_Radiance" &&
                value.ObjectName == "Boss Control/Absolute Radiance/Eye Beam Glow");
            if (!hasPreload || context.Manifest.Capabilities?.NeedsCachedPreloadsOnReactivate != true)
                result.AddError("adapter.preload", "Biblical Lasers requires its cached Eye Beam Glow preload");
            foreach (string type in new[]
                     {
                         "BiblicallyAccurateLasers.RadianceLaserControl",
                         "BiblicallyAccurateLasers.LaserEye",
                         "BiblicallyAccurateLasers.Spin"
                     })
                if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains(type))
                    result.AddError("adapter.cleanup", $"Missing component cleanup: {type}");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            SetModOn(context, true);
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            _enemyHook = (enemy, alreadyDead) =>
            {
                if (!alreadyDead && enemy != null && enemy.name.Contains("Radiance"))
                    InstallGuard(context, enemy);
                return alreadyDead;
            };
            ModHooks.OnEnableEnemyHook += _enemyHook;
            context.Lifetime.CompleteActivationSnapshot(context.OwnedAssemblies);
            context.Log.Info($"Installed Biblical Lasers terminal-FSM guard; bossSequence={context.IsBossSequenceActivation}");
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            if (_enemyHook != null) ModHooks.OnEnableEnemyHook -= _enemyHook;
            _enemyHook = null;
            foreach (BiblicalLaserFsmGuard guard in _guards.ToArray())
            {
                if (guard == null) continue;
                guard.RestoreAll();
                UObject.Destroy(guard);
            }
            _guards.Clear();
            SetModOn(context, false);

            IEnumerator cleanup = Cleanup(context, null);
            while (cleanup.MoveNext()) yield return cleanup.Current;
            ClearStaticCaches(context);
            context.Log.Info("Cleared Biblical Lasers hooks, terminal FSM actions, generated sprites and preload dictionary");
        }

        private void InstallGuard(ModuleContext context, GameObject enemy)
        {
            BiblicalLaserFsmGuard guard = enemy.GetComponent<BiblicalLaserFsmGuard>() ??
                                           enemy.AddComponent<BiblicalLaserFsmGuard>();
            guard.Configure(context.Log, context.IsBossSequenceActivation || BossSequenceController.IsInSequence);
            if (!_guards.Contains(guard)) _guards.Add(guard);
        }

        private static void SetModOn(ModuleContext context, bool value)
        {
            object settings = context.Entry.GetType().GetField("settings",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(context.Entry);
            settings?.GetType().GetField("modOn",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(settings, value);
        }

        private static void ClearStaticCaches(ModuleContext context)
        {
            Type entry = context.Entry.GetType();
            FieldInfo objectsField = entry.GetField("_gameObjects",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (objectsField?.GetValue(null) is IDictionary objects) objects.Clear();

            FieldInfo spriteField = entry.GetField("<SpriteDict>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            object textureStrings = spriteField?.GetValue(context.Entry);
            FieldInfo dictionaryField = textureStrings?.GetType().GetField("_dict",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (dictionaryField?.GetValue(textureStrings) is IDictionary sprites)
            {
                HashSet<int> textures = new HashSet<int>();
                foreach (object value in sprites.Values.Cast<object>().ToArray())
                {
                    if (!(value is Sprite sprite) || sprite == null) continue;
                    if (sprite.texture != null && textures.Add(sprite.texture.GetInstanceID()))
                        UObject.Destroy(sprite.texture);
                    UObject.Destroy(sprite);
                }
                sprites.Clear();
            }
            spriteField?.SetValue(context.Entry, null);
            entry.GetField("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?.SetValue(null, null);
        }
    }

    internal sealed class BiblicalLaserFsmGuard : MonoBehaviour
    {
        private readonly List<StateSnapshot> _states = new List<StateSnapshot>();
        private ModuleLog _log;
        private bool _configured;
        private bool _sequence;
        private bool _terminalCleaned;
        private PlayMakerFSM _control;

        internal void Configure(ModuleLog log, bool sequence)
        {
            if (_configured) return;
            _configured = true;
            _log = log;
            _sequence = sequence;
            _control = GetComponents<PlayMakerFSM>()
                .FirstOrDefault(value => string.Equals(value.FsmName, "Control", StringComparison.Ordinal));
            Capture("Phase Control", "Stun 1", terminal: false);
            Capture("Phase Control", "Idle 4", terminal: false);
            Capture("Control", "Kill Hit", terminal: true);
            Capture("Control", "Final Impact", terminal: true);
            Capture("Teleport", "Antic", terminal: false);
            Capture("Teleport", "Notify", terminal: false);
            if (_sequence) StartCoroutine(RestoreTerminalsAfterStart());
            _log.Info($"Captured {_states.Count} Biblical Lasers FSM state(s); sequence={_sequence}");
        }

        private void Update()
        {
            if (!_sequence || _terminalCleaned || _control == null) return;
            string state = _control.ActiveStateName;
            if (state != "Kill Hit" && state != "Final Impact" && state != "Final Explode" &&
                state != "Ending Scene" && state != "Return to workshop") return;
            _terminalCleaned = true;
            Transform holder = transform.Find("Eye Ring Holder");
            if (holder != null) holder.gameObject.SetActive(false);
            _log.Info($"BossSequence completion guard disabled Biblical laser ring in Control/{state}");
        }

        internal void RestoreAll()
        {
            StopAllCoroutines();
            foreach (StateSnapshot state in _states.AsEnumerable().Reverse()) state.Restore();
            _states.Clear();
        }

        private IEnumerator RestoreTerminalsAfterStart()
        {
            yield return null;
            int restored = 0;
            foreach (StateSnapshot state in _states.Where(value => value.Terminal))
            {
                state.Restore();
                restored++;
            }
            _log.Info($"BossSequence safety restored {restored} vanilla terminal FSM state(s) after laser setup");
        }

        private void Capture(string fsmName, string stateName, bool terminal)
        {
            PlayMakerFSM fsm = GetComponents<PlayMakerFSM>()
                .FirstOrDefault(value => string.Equals(value.FsmName, fsmName, StringComparison.Ordinal));
            FsmState state = fsm?.FsmStates?.FirstOrDefault(value =>
                string.Equals(value.Name, stateName, StringComparison.Ordinal));
            if (state == null)
            {
                _log.Warn($"Biblical Lasers FSM guard could not find {fsmName}/{stateName}");
                return;
            }
            _states.Add(new StateSnapshot(state, terminal));
        }

        private sealed class StateSnapshot
        {
            private readonly FsmState _state;
            private readonly FsmStateAction[] _actions;
            private readonly FsmTransition[] _transitions;
            internal StateSnapshot(FsmState state, bool terminal)
            {
                _state = state;
                _actions = state.Actions?.ToArray() ?? Array.Empty<FsmStateAction>();
                _transitions = state.Transitions?.ToArray() ?? Array.Empty<FsmTransition>();
                Terminal = terminal;
            }
            internal bool Terminal { get; }
            internal void Restore()
            {
                if (_state == null) return;
                _state.Actions = _actions;
                _state.Transitions = _transitions;
            }
        }
    }
}
