using HutongGames.PlayMaker;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class FsmSnapshotStore
    {
        private readonly ModuleLog _log;
        private readonly List<FsmStateSnapshot> _snapshots = new List<FsmStateSnapshot>();

        public FsmSnapshotStore(ModuleLog log)
        {
            _log = log;
        }

        public bool Capture(IEnumerable<string> selectors)
        {
            bool complete = true;
            foreach (string selector in selectors ?? Enumerable.Empty<string>())
            {
                try
                {
                    FsmState state = Resolve(selector);
                    if (state == null)
                    {
                        complete = false;
                        _log.Warn($"FSM snapshot target not found: {selector}");
                        continue;
                    }
                    _snapshots.Add(new FsmStateSnapshot(selector, state));
                    _log.Info($"Captured FSM snapshot {selector}");
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, $"Capture FSM snapshot {selector}");
                }
            }
            return complete;
        }

        public bool Restore()
        {
            bool complete = true;
            foreach (FsmStateSnapshot snapshot in Enumerable.Reverse(_snapshots))
            {
                try
                {
                    snapshot.Restore();
                    _log.Info($"Restored FSM snapshot {snapshot.Selector}");
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, $"Restore FSM snapshot {snapshot.Selector}");
                }
            }
            _snapshots.Clear();
            return complete;
        }

        private static FsmState Resolve(string selector)
        {
            string[] parts = (selector ?? string.Empty).Split(new[] { "::" }, StringSplitOptions.None);
            GameObject target;
            string fsmName;
            string stateName;
            if (parts.Length == 3 && parts[0] == "HeroController")
            {
                target = HeroController.instance?.gameObject;
                fsmName = parts[1];
                stateName = parts[2];
            }
            else if (parts.Length == 4 && parts[0] == "GameObject")
            {
                target = Resources.FindObjectsOfTypeAll<GameObject>()
                    .FirstOrDefault(gameObject => gameObject != null && gameObject.name == parts[1]);
                fsmName = parts[2];
                stateName = parts[3];
            }
            else
            {
                throw new FormatException(
                    "FSM selector must be HeroController::<fsm>::<state> or GameObject::<name>::<fsm>::<state>");
            }

            PlayMakerFSM fsm = target?.GetComponents<PlayMakerFSM>()
                .FirstOrDefault(candidate => candidate.FsmName == fsmName);
            return fsm?.FsmStates?.FirstOrDefault(state => state.Name == stateName);
        }

        private sealed class FsmStateSnapshot
        {
            private readonly FsmState _state;
            private readonly FsmStateAction[] _actions;
            private readonly FsmTransition[] _transitions;
            private readonly List<ObjectFieldsSnapshot> _objectSnapshots;

            public FsmStateSnapshot(string selector, FsmState state)
            {
                Selector = selector;
                _state = state;
                _actions = state.Actions?.ToArray() ?? Array.Empty<FsmStateAction>();
                _transitions = state.Transitions?.ToArray() ?? Array.Empty<FsmTransition>();
                _objectSnapshots = _actions.Cast<object>().Concat(_transitions.Cast<object>())
                    .Where(value => value != null)
                    .Select(value => new ObjectFieldsSnapshot(value))
                    .ToList();
            }

            public string Selector { get; }

            public void Restore()
            {
                foreach (ObjectFieldsSnapshot snapshot in _objectSnapshots) snapshot.Restore();
                _state.Actions = _actions;
                _state.Transitions = _transitions;
            }
        }

        private sealed class ObjectFieldsSnapshot
        {
            private readonly object _instance;
            private readonly List<FieldValue> _fields = new List<FieldValue>();

            public ObjectFieldsSnapshot(object instance)
            {
                _instance = instance;
                for (Type type = instance.GetType(); type != null && type != typeof(object); type = type.BaseType)
                foreach (FieldInfo field in type.GetFields(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.IsInitOnly || field.IsLiteral) continue;
                    _fields.Add(new FieldValue(field, field.GetValue(instance)));
                }
            }

            public void Restore()
            {
                foreach (FieldValue value in _fields) value.Field.SetValue(_instance, value.Value);
            }
        }

        private sealed class FieldValue
        {
            public FieldValue(FieldInfo field, object value) { Field = field; Value = value; }
            public FieldInfo Field { get; }
            public object Value { get; }
        }
    }
}
