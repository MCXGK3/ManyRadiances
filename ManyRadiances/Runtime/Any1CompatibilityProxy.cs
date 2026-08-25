using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public static class Any1CompatibilityProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void StartBeamSweeperClone(MonoBehaviour source)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (source == null) return;
            source.enabled = false;
            MonoBehaviour owner = GameManager.instance ?? source;
            IEnumerator routine = ApplyWhenReady(source, caller);
            Coroutine coroutine = owner.StartCoroutine(routine);
            if (ModuleLifetimeRegistry.TryGetScope(caller, out ModuleLifetimeScope scope))
            {
                scope.TrackCoroutine(owner, coroutine);
                scope.Log.Info("Redirected legacy Any1 BeamSweeperClone.Start to the FSM-compatible host shim");
            }
            else
            {
                Modding.Logger.LogWarn("[ManyRadiances] Any1 compatibility shim started without a lifetime scope");
            }
        }

        private static IEnumerator ApplyWhenReady(MonoBehaviour source, Assembly caller)
        {
            for (int frame = 0; frame < 30; frame++)
            {
                if (source == null || source.gameObject == null) yield break;
                PlayMakerFSM fsm = source.gameObject.LocateMyFSM("Control");
                if (fsm != null && TryApply(fsm, source.gameObject, out string result))
                {
                    Log(caller, $"Applied Any1 Beam Sweeper clone compatibility after {frame} frame(s): {result}");
                    yield break;
                }
                yield return null;
            }
            LogError(caller, "Any1 Beam Sweeper clone compatibility timed out after 30 frames");
        }

        private static bool TryApply(PlayMakerFSM fsm, GameObject clone, out string result)
        {
            result = null;
            FsmState init = FindState(fsm, "Init");
            FsmState idle = FindState(fsm, "Idle");
            if (init == null || idle == null) return false;
            TransitionPatch[] transitions =
            {
                new TransitionPatch("BEAM SWEEP L", "Beam Sweep R"),
                new TransitionPatch("BEAM SWEEP R", "Beam Sweep L"),
                new TransitionPatch("BEAM SWEEP L2", "Beam Sweep R 2"),
                new TransitionPatch("BEAM SWEEP R2", "Beam Sweep L 2")
            };
            if (transitions.Any(patch => FindTransition(idle, patch.EventName) == null ||
                                         FindState(fsm, patch.TargetState) == null)) return false;

            FsmGameObject self = fsm.FsmVariables?.FindFsmGameObject("Self");
            if (self != null) self.Value = clone;
            GetOwner owner = init.Actions?.OfType<GetOwner>().FirstOrDefault();
            if (owner != null) owner.storeGameObject = new FsmGameObject { Value = clone };

            foreach (TransitionPatch patch in transitions)
            {
                FsmTransition transition = FindTransition(idle, patch.EventName);
                transition.ToState = patch.TargetState;
                transition.ToFsmState = FindState(fsm, patch.TargetState);
            }

            int removed = 0;
            foreach (string stateName in new[]
                     { "Beam Sweep L", "Beam Sweep R", "Beam Sweep L 2", "Beam Sweep R 2" })
            {
                FsmState state = FindState(fsm, stateName);
                if (state?.Actions == null) continue;
                FsmStateAction[] filtered = state.Actions.Where(action => !(action is BoolTest)).ToArray();
                removed += state.Actions.Length - filtered.Length;
                state.Actions = filtered;
            }
            result = $"rewired={transitions.Length}; removedDirectionTests={removed}; clone={clone.name}";
            return true;
        }

        private static FsmState FindState(PlayMakerFSM fsm, string name) =>
            (fsm?.FsmStates ?? Array.Empty<FsmState>()).FirstOrDefault(state =>
                string.Equals(state.Name, name, StringComparison.Ordinal));

        private static FsmTransition FindTransition(FsmState state, string eventName) =>
            (state?.Transitions ?? Array.Empty<FsmTransition>()).FirstOrDefault(transition =>
                string.Equals(transition.EventName, eventName, StringComparison.Ordinal));

        private static void Log(Assembly assembly, string message)
        {
            if (ModuleLifetimeRegistry.TryGetScope(assembly, out ModuleLifetimeScope scope))
                scope.Log.Info(message);
            else Modding.Logger.Log("[ManyRadiances] " + message);
        }

        private static void LogError(Assembly assembly, string message)
        {
            if (ModuleLifetimeRegistry.TryGetScope(assembly, out ModuleLifetimeScope scope))
                scope.Log.Error(message);
            else Modding.Logger.LogError("[ManyRadiances] " + message);
        }

        private sealed class TransitionPatch
        {
            public TransitionPatch(string eventName, string targetState)
            {
                EventName = eventName;
                TargetState = targetState;
            }
            public string EventName { get; }
            public string TargetState { get; }
        }
    }
}
