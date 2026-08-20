using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ManyRadiances.Runtime
{
    internal sealed class RotaelisFsmSafety
    {
        private readonly HashSet<string> _reportedFailures =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> _scheduledCallbacks = new HashSet<int>();
        private bool _reportedWrapping;
        private bool _reportedPurityComponent;
        public void BeginActivation(ModuleContext context)
        {
            _reportedFailures.Clear();
            _scheduledCallbacks.Clear();
            _reportedWrapping = false;
            _reportedPurityComponent = false;
            NeutralizePurityWaveTween(context);
        }

        public void AfterModulePatched(ModuleContext context, PlayMakerFSM self)
        {
            if (self == null) return;
            EnsurePurityHardModeComponent(context, self.gameObject);
            int wrapped = WrapVasiCallbacks(context, self);
            if (wrapped > 0 && !_reportedWrapping)
            {
                _reportedWrapping = true;
                context.Log.Info("Installed exception boundaries around module-owned Vasi FSM callbacks");
            }
        }

        public void ReportHookFailure(ModuleContext context, string operation, Exception exception)
        {
            string key = operation + "|" + exception.GetType().FullName + "|" + exception.Message;
            if (_reportedFailures.Add(key)) context.Log.Error(exception, operation);
        }

        private int WrapVasiCallbacks(ModuleContext context, PlayMakerFSM self)
        {
            int wrapped = 0;
            foreach (FsmState state in self.FsmStates ?? Array.Empty<FsmState>())
            foreach (FsmStateAction action in state.Actions ?? Array.Empty<FsmStateAction>())
            {
                try
                {
                    if (!string.Equals(action?.GetType().FullName, "Vasi.InvokeMethod", StringComparison.Ordinal))
                        continue;
                    FieldInfo actionField = action.GetType().GetField("_action",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (!(actionField?.GetValue(action) is Action original) ||
                        original.Method.DeclaringType?.Assembly != context.Assembly)
                        continue;

                    Action replacement;
                    if (IsPurityFinalCleanup(context, self, state, original))
                        replacement = () => RunPurityFinalCleanupSafely(context, self.gameObject);
                    else if (IsSunsetArenaInitialization(context, self, state, original))
                        replacement = () => ScheduleSunsetArenaInitialization(context, original);
                    else
                        replacement = () => InvokeSafely(context, self, state, original);
                    actionField.SetValue(action, replacement);
                    wrapped++;
                }
                catch (Exception exception)
                {
                    ReportHookFailure(context,
                        $"Wrap module FSM callback {self.gameObject?.name}/{self.FsmName}/{state.Name}", exception);
                }
            }
            return wrapped;
        }

        private void InvokeSafely(
            ModuleContext context, PlayMakerFSM self, FsmState state, Action original)
        {
            if (context.IsCallbacksBlocked) return;
            try { original(); }
            catch (Exception exception)
            {
                string operation = $"Module FSM callback {self.gameObject?.name}/{self.FsmName}/" +
                                   $"{state.Name}/{original.Method.Name}";
                ReportHookFailure(context, operation, exception);
            }
        }

        private void ScheduleSunsetArenaInitialization(ModuleContext context, Action original)
        {
            if (context.IsCallbacksBlocked) return;
            int key = RuntimeHelpers.GetHashCode(original);
            if (!_scheduledCallbacks.Add(key)) return;
            MonoBehaviour owner = GameManager.instance;
            if (owner == null)
            {
                ReportHookFailure(context, "Defer Sunset arena initialization",
                    new InvalidOperationException("GameManager is unavailable"));
                return;
            }
            try
            {
                Coroutine coroutine = owner.StartCoroutine(InitializeSunsetArenaWhenReady(context, original));
                context.Lifetime.TrackCoroutine(owner, coroutine);
                context.Log.Info("Deferred Sunset arena recolor until its scene objects are ready");
            }
            catch (Exception exception)
            {
                ReportHookFailure(context, "Defer Sunset arena initialization", exception);
            }
        }

        private IEnumerator InitializeSunsetArenaWhenReady(ModuleContext context, Action original)
        {
            for (int frame = 0; frame < 120; frame++)
            {
                if (context.IsCallbacksBlocked ||
                    !string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                        "GG_Radiance", StringComparison.Ordinal))
                    yield break;
                if (SunsetArenaIsReady(context))
                {
                    if (SunsetArenaWasAlreadyInitialized())
                    {
                        context.Log.Info("Skipped duplicate Sunset arena initialization; scene watcher already applied it");
                        yield break;
                    }
                    try
                    {
                        original();
                        context.Log.Info($"Sunset arena initialization completed after {frame} deferred frame(s)");
                    }
                    catch (Exception exception)
                    {
                        ReportHookFailure(context, "Deferred Sunset arena initialization", exception);
                    }
                    yield break;
                }
                yield return null;
            }
            ReportHookFailure(context, "Deferred Sunset arena initialization",
                new TimeoutException("Required GG_Radiance arena objects were not ready within 120 frames"));
        }

        private static bool SunsetArenaIsReady(ModuleContext context)
        {
            GameObject arena = GameObject.Find("GG_Arena_Prefab");
            GameObject camera = context.Assembly.GetType(
                    "SETTINGSUN_RADIANCE.SUNSET_RADIANCE", false)?
                .GetField("Camera", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?
                .GetValue(null) as GameObject;
            Type colorType = context.Assembly.GetType(
                "SETTINGSUN_RADIANCE.SUNSET_RADIANCE+ChangeColor", false);
            return arena?.transform.Find("BG/throne") != null &&
                   GameObject.Find("GG_pillar_top") != null &&
                   FindSceneObject("Godseeker Crowd") != null &&
                   camera != null && colorType != null && camera.GetComponent(colorType) != null;
        }

        private static bool SunsetArenaWasAlreadyInitialized()
        {
            GameObject crowd = FindSceneObject("Godseeker Crowd");
            return crowd != null && !crowd.activeSelf;
        }

        private static GameObject FindSceneObject(string name) =>
            Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(candidate =>
                candidate != null && candidate.scene.IsValid() && candidate.scene.isLoaded &&
                string.Equals(candidate.name, name, StringComparison.Ordinal));

        private static bool IsSunsetArenaInitialization(
            ModuleContext context, PlayMakerFSM self, FsmState state, Action original) =>
            string.Equals(context.Descriptor.Id, "sunset-radiance", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(self.gameObject?.name, "Boss Control", StringComparison.Ordinal) &&
            string.Equals(self.FsmName, "Control", StringComparison.Ordinal) &&
            string.Equals(state.Name, "Init", StringComparison.Ordinal) &&
            string.Equals(original.Method.Name, "<PlayMakerFSM_Start>b__77_0", StringComparison.Ordinal);

        private static bool IsPurityFinalCleanup(
            ModuleContext context, PlayMakerFSM self, FsmState state, Action original) =>
            string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(self.gameObject?.name, "Absolute Radiance", StringComparison.Ordinal) &&
            string.Equals(self.FsmName, "Control", StringComparison.Ordinal) &&
            string.Equals(state.Name, "Final Impact", StringComparison.Ordinal) &&
            string.Equals(original.Method.Name, "<PlayMakerFSM_Start>b__11", StringComparison.Ordinal);

        private static void RunPurityFinalCleanup(ModuleContext context, GameObject boss)
        {
            if (context.IsCallbacksBlocked) return;
            int recycled = 0;
            foreach (GameObject candidate in UnityEngine.Object.FindObjectsOfType<GameObject>())
            {
                if (candidate == null || !(candidate.name.Contains("Orb") ||
                    candidate.name.Contains("Nail") || candidate.name.Contains("Beam"))) continue;
                PlayMakerFSM recyclable = candidate.GetComponents<PlayMakerFSM>().FirstOrDefault(fsm =>
                    fsm != null && (fsm.FsmStates ?? Array.Empty<FsmState>())
                        .Any(state => string.Equals(state.Name, "Recycle", StringComparison.Ordinal)));
                if (recyclable == null) continue;
                try { recyclable.SetState("Recycle"); recycled++; }
                catch (Exception exception)
                {
                    context.Log.Error(exception, "Recycle PURITY final-phase object " + candidate.name);
                }
            }
            foreach (string typeName in new[] { "BeamSkillP4", "OrbSkillP4", "NailSkill6_H" })
            {
                Type type = context.Assembly.GetType("PURITY.PURITY+" + typeName, false);
                if (type != null && boss?.GetComponent(type) is Behaviour behaviour) behaviour.enabled = false;
            }
            // Fix-B1: 也要禁用 BeamSkill2 — 它持有 Beam 字段引用, 上面的循环已把含 "Beam" 的
            // GameObject SetState("Recycle"), 但 BeamSkill2 组件仍在 BOSS 上, FixedUpdate 会继续
            // 访问已 Recycle 的 Beam.transform → NRE 刷屏 2000+ 次/局 (原生 PURITY 无此问题,
            // 因为它自己的 Final Impact 回调时序不同; ManyRadiances 的提前 cleanup 触发了此 bug)
            Type beamSkill2Type = context.Assembly.GetType("PURITY.PURITY+BeamSkill2", false);
            if (beamSkill2Type != null && boss?.GetComponent(beamSkill2Type) is Behaviour beamSkill2)
                beamSkill2.enabled = false;
            context.Log.Info($"Completed safe PURITY final cleanup; recycled={recycled}");
        }

        private void RunPurityFinalCleanupSafely(ModuleContext context, GameObject boss)
        {
            try { RunPurityFinalCleanup(context, boss); }
            catch (Exception exception)
            {
                ReportHookFailure(context, "PURITY final-phase object cleanup", exception);
            }
        }

        private void EnsurePurityHardModeComponent(ModuleContext context, GameObject boss)
        {
            if (!string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase) ||
                boss == null || !string.Equals(boss.name, "Absolute Radiance", StringComparison.Ordinal)) return;
            Type type = context.Assembly.GetType("PURITY.PURITY+BeamSight_2", false);
            if (type == null || boss.GetComponent(type) != null) return;
            boss.AddComponent(type);
            if (!_reportedPurityComponent)
            {
                _reportedPurityComponent = true;
                context.Log.Info("Added missing PURITY BeamSight_2 component required by hard-mode FSM callbacks");
            }
        }

        private static void NeutralizePurityWaveTween(ModuleContext context)
        {
            if (!string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase)) return;
            Type entryType = context.Assembly.GetType("PURITY.PURITY", false);
            GameObject prefab = entryType?.GetField("WAVE_Prefab",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?
                .GetValue(null) as GameObject;
            int changed = 0;
            foreach (PlayMakerFSM fsm in prefab?.GetComponentsInChildren<PlayMakerFSM>(true) ??
                     Array.Empty<PlayMakerFSM>())
            foreach (iTweenScaleBy action in (fsm.FsmStates ?? Array.Empty<FsmState>())
                     .SelectMany(state => state.Actions ?? Array.Empty<FsmStateAction>())
                     .OfType<iTweenScaleBy>())
            {
                if (action.stopOnExit == null || !action.stopOnExit.Value) continue;
                action.stopOnExit.Value = false;
                changed++;
            }
            if (changed > 0)
                context.Log.Info($"Disabled stopOnExit on {changed} PURITY wave tween(s) to avoid legacy iTween.Stop faults");
        }
    }
}
