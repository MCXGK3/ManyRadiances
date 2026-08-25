using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// PURITY writes directly into a MusicCue channel. Give each GG_Radiance scene a
    /// private cue and private channel records, then restore the action on scene exit.
    /// Sunset intentionally stays on the untouched vanilla cue.
    /// </summary>
    internal sealed class RotaelisMusicCueSession : IDisposable
    {
        private readonly ModuleContext _context;
        private readonly bool _enabled;
        private readonly List<Binding> _bindings = new List<Binding>();
        private int _sceneHandle = -1;

        internal RotaelisMusicCueSession(ModuleContext context, bool enabled)
        {
            _context = context;
            _enabled = enabled;
        }

        internal void BeginScene(Scene scene)
        {
            if (!_enabled) return;
            if (_sceneHandle != scene.handle) EndScene();
            _sceneHandle = scene.handle;
        }

        internal void PrepareBeforeModulePatch(PlayMakerFSM fsm, Scene scene)
        {
            if (!_enabled || !RotaelisArenaCompatibilityProxy.IsBattleScene(scene) ||
                scene.handle != _sceneHandle || fsm == null || fsm.gameObject.scene.handle != scene.handle ||
                !string.Equals(fsm.gameObject.name, "Boss Control", StringComparison.Ordinal) ||
                !string.Equals(fsm.FsmName, "Control", StringComparison.Ordinal)) return;

            ApplyMusicCue action = FindTitleCue(fsm);
            if (action?.musicCue == null || action.musicCue.Value == null ||
                _bindings.Any(value => ReferenceEquals(value.Action, action))) return;
            if (!(action.musicCue.Value is UnityEngine.Object originalCue)) return;

            try
            {
                UnityEngine.Object clonedCue = UnityEngine.Object.Instantiate(originalCue);
                clonedCue.name = originalCue.name + ".ManyRadiances.PURITY." + scene.handle;
                CloneChannelInfos(originalCue, clonedCue);
                UnityEngine.Object originalValue = action.musicCue.Value;
                action.musicCue.Value = clonedCue;
                _bindings.Add(new Binding(action, originalValue, clonedCue, scene.handle));
                _context.Log.InfoOnce($"rotaelis.music.clone.{scene.handle}",
                    $"Cloned PURITY MusicCue scene={scene.name}/{scene.handle}, original={Describe(originalCue)}, " +
                    $"clone={Describe(clonedCue)}, channelClip={DescribeClip(clonedCue)}");
            }
            catch (Exception exception)
            {
                _context.Log.ErrorLimited($"rotaelis.music.clone.{scene.handle}", exception,
                    "Clone PURITY MusicCue and channelInfos");
            }
        }

        internal void AfterModulePatched(PlayMakerFSM fsm)
        {
            if (!_enabled || fsm == null || !string.Equals(fsm.gameObject.name, "Boss Control", StringComparison.Ordinal) ||
                !string.Equals(fsm.FsmName, "Control", StringComparison.Ordinal)) return;
            Binding binding = _bindings.LastOrDefault(value => value.SceneHandle == _sceneHandle);
            if (binding != null)
                _context.Log.InfoOnce($"rotaelis.music.patched.{_sceneHandle}",
                    $"PURITY selected private scene music cue={Describe(binding.Clone)}, clip={DescribeClip(binding.Clone)}");
        }

        internal void EndScene()
        {
            int restored = 0;
            foreach (Binding binding in _bindings.AsEnumerable().Reverse())
            {
                try
                {
                    if (binding.Action?.musicCue != null && ReferenceEquals(binding.Action.musicCue.Value, binding.Clone))
                    {
                        binding.Action.musicCue.Value = binding.Original;
                        restored++;
                    }
                    if (binding.Clone != null) UnityEngine.Object.Destroy(binding.Clone);
                }
                catch (Exception exception)
                {
                    _context.Log.ErrorLimited("rotaelis.music.restore", exception, "Restore PURITY MusicCue action");
                }
            }
            _bindings.Clear();
            if (restored > 0) _context.Log.Info($"Restored {restored} PURITY MusicCue action reference(s)");
            _sceneHandle = -1;
        }

        public void Dispose() => EndScene();

        private static ApplyMusicCue FindTitleCue(PlayMakerFSM fsm)
        {
            FsmState title = (fsm.FsmStates ?? Array.Empty<FsmState>())
                .FirstOrDefault(state => string.Equals(state.Name, "Title Up", StringComparison.Ordinal));
            FsmStateAction[] actions = title?.Actions ?? Array.Empty<FsmStateAction>();
            if (actions.Length > 3 && actions[3] is ApplyMusicCue indexed) return indexed;
            return actions.OfType<ApplyMusicCue>().FirstOrDefault();
        }

        private static void CloneChannelInfos(UnityEngine.Object originalCue, UnityEngine.Object clonedCue)
        {
            FieldInfo field = FindField(originalCue.GetType(), "channelInfos");
            if (!(field?.GetValue(originalCue) is Array original)) return;
            Type elementType = original.GetType().GetElementType();
            Array copy = Array.CreateInstance(elementType, original.Length);
            MethodInfo memberwiseClone = typeof(object).GetMethod("MemberwiseClone",
                BindingFlags.Instance | BindingFlags.NonPublic);
            for (int index = 0; index < original.Length; index++)
            {
                object value = original.GetValue(index);
                object clone = value == null || elementType.IsValueType ? value : memberwiseClone.Invoke(value, null);
                copy.SetValue(clone, index);
            }
            field.SetValue(clonedCue, copy);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }

        private static string Describe(UnityEngine.Object value) => value == null ? "null" :
            $"{value.name}#{value.GetInstanceID()}:{value.GetType().FullName}";

        private static string DescribeClip(UnityEngine.Object cue)
        {
            try
            {
                FieldInfo field = FindField(cue?.GetType(), "channelInfos");
                if (!(field?.GetValue(cue) is Array infos) || infos.Length == 0) return "none";
                object info = infos.GetValue(0);
                FieldInfo clipField = FindField(info?.GetType(), "clip");
                return clipField?.GetValue(info) is AudioClip clip ? Describe(clip) : "null";
            }
            catch (Exception) { return "unavailable"; }
        }

        private sealed class Binding
        {
            internal Binding(ApplyMusicCue action, UnityEngine.Object original, UnityEngine.Object clone, int sceneHandle)
            {
                Action = action;
                Original = original;
                Clone = clone;
                SceneHandle = sceneHandle;
            }
            internal ApplyMusicCue Action { get; }
            internal UnityEngine.Object Original { get; }
            internal UnityEngine.Object Clone { get; }
            internal int SceneHandle { get; }
        }
    }
}
