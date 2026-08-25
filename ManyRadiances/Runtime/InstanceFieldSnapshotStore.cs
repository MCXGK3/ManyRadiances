using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class InstanceFieldSnapshotStore
    {
        private readonly ModuleLog _log;
        private readonly List<Snapshot> _snapshots = new List<Snapshot>();

        public InstanceFieldSnapshotStore(ModuleLog log)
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
                    string[] parts = selector.Split(new[] { "::" }, StringSplitOptions.None);
                    if (parts.Length != 2) throw new FormatException("Expected Root::Field");
                    object target = ResolveRoot(parts[0]);
                    if (target == null) throw new InvalidOperationException($"Root '{parts[0]}' is unavailable");
                    string[] path = parts[1].Split('.');
                    for (int index = 0; index < path.Length - 1; index++)
                    {
                        MemberAccessor step = FindMember(target.GetType(), path[index], requireWrite: false);
                        if (step == null) throw new MissingMemberException(target.GetType().FullName, path[index]);
                        target = step.Get(target);
                        if (target == null) throw new InvalidOperationException($"Member '{path[index]}' is null");
                    }
                    MemberAccessor member = FindMember(target.GetType(), path[path.Length - 1], requireWrite: true);
                    if (member == null) throw new MissingMemberException(target.GetType().FullName, path[path.Length - 1]);
                    _snapshots.Add(new Snapshot(selector, target, member, member.Get(target)));
                    _log.Info($"Captured instance field {selector}");
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, $"Capture instance field {selector}");
                }
            }
            return complete;
        }

        public bool Restore()
        {
            bool complete = true;
            foreach (Snapshot snapshot in Enumerable.Reverse(_snapshots))
            {
                try
                {
                    snapshot.Member.Set(snapshot.Target, snapshot.Value);
                    _log.Info($"Restored instance field {snapshot.Selector}");
                }
                catch (Exception exception)
                {
                    complete = false;
                    _log.Error(exception, $"Restore instance field {snapshot.Selector}");
                }
            }
            _snapshots.Clear();
            return complete;
        }

        private static object ResolveRoot(string root)
        {
            switch (root)
            {
                case "PlayerData": return PlayerData.instance;
                case "HeroController": return HeroController.instance;
                case "GameManager": return GameManager.instance;
                case "GameCameras": return GameCameras.instance;
                case "CameraMain": return Camera.main;
                default: return null;
            }
        }

        private static MemberAccessor FindMember(Type type, string name, bool requireWrite)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null && (!requireWrite || !field.IsInitOnly)) return new MemberAccessor(field);
                PropertyInfo property = current.GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (property != null && property.CanRead && (!requireWrite || property.CanWrite))
                    return new MemberAccessor(property);
            }
            return null;
        }

        private sealed class Snapshot
        {
            public Snapshot(string selector, object target, MemberAccessor member, object value)
            {
                Selector = selector;
                Target = target;
                Member = member;
                Value = value;
            }
            public string Selector { get; }
            public object Target { get; }
            public MemberAccessor Member { get; }
            public object Value { get; }
        }

        private sealed class MemberAccessor
        {
            private readonly FieldInfo _field;
            private readonly PropertyInfo _property;

            public MemberAccessor(FieldInfo field) { _field = field; }
            public MemberAccessor(PropertyInfo property) { _property = property; }
            public object Get(object target) => _field != null ? _field.GetValue(target) : _property.GetValue(target, null);
            public void Set(object target, object value)
            {
                if (_field != null) _field.SetValue(target, value);
                else _property.SetValue(target, value, null);
            }
        }
    }
}
