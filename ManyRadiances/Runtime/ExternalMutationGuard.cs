using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    internal sealed class ExternalMutationGuard
    {
        private const string RadianceScene = "GG_Radiance";
        private readonly ModuleLog _log;
        private readonly HashSet<int> _blockedDestroyTargets = new HashSet<int>();
        private readonly HashSet<int> _blockedHeroFsms = new HashSet<int>();

        public ExternalMutationGuard(ModuleLog log) { _log = log; }

        public void BeginActivation()
        {
            _blockedDestroyTargets.Clear();
            _blockedHeroFsms.Clear();
        }

        public void Destroy(Assembly caller, UObject target, float delay, bool immediate, bool allowDestroyingAssets)
        {
            if (target == null) return;
            if (RngOrbCompatibilityProxy.TryDestroy(
                    caller, target, delay, immediate, allowDestroyingAssets)) return;
            GameObject gameObject = ResolveGameObject(target);
            if (gameObject != null && IsProtectedExternalObject(caller, target, gameObject))
            {
                int id = target.GetInstanceID();
                if (_blockedDestroyTargets.Add(id))
                {
                    GameObject root = gameObject.transform.root.gameObject;
                    _log.Warn($"Blocked module Destroy on external object '{HierarchyPath(gameObject)}'; " +
                              $"scene={root.scene.name}, type={target.GetType().FullName}");
                }
                return;
            }
            if (immediate)
                UObject.DestroyImmediate(target, allowDestroyingAssets);
            else if (delay > 0f)
                UObject.Destroy(target, delay);
            else
                UObject.Destroy(target);
        }

        public void SendFsmEvent(PlayMakerFSM fsm, string eventName)
        {
            if (fsm == null) return;
            if (string.Equals(eventName, "FSM CANCEL", StringComparison.Ordinal) && IsHeroFsm(fsm))
            {
                if (_blockedHeroFsms.Add(fsm.GetInstanceID()))
                    _log.Warn($"Blocked broad FSM CANCEL on Hero FSM '{fsm.FsmName}' state='{fsm.ActiveStateName}'");
                return;
            }
            fsm.SendEvent(eventName);
        }

        private static bool IsProtectedExternalObject(Assembly caller, UObject target, GameObject gameObject)
        {
            if (target.GetType().Assembly == caller) return false;
            GameObject root = gameObject.transform.root.gameObject;
            if (IsCorePersistentRoot(root)) return true;
            if (HasCallerBehaviour(gameObject, caller)) return false;
            if (!root.scene.IsValid()) return true;
            return !string.Equals(root.scene.name, RadianceScene, StringComparison.Ordinal);
        }

        private static bool IsCorePersistentRoot(GameObject root)
        {
            return root != null &&
                   (root == HeroController.instance?.gameObject ||
                    root == GameCameras.instance?.gameObject ||
                    root == GameManager.instance?.gameObject);
        }

        private static bool HasCallerBehaviour(GameObject root, Assembly caller)
        {
            try
            {
                return root.GetComponentsInChildren<MonoBehaviour>(true)
                    .Any(component => component != null && component.GetType().Assembly == caller);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsHeroFsm(PlayMakerFSM fsm)
        {
            HeroController hero = HeroController.instance;
            if (hero == null || fsm.transform == null) return false;
            return fsm.transform == hero.transform || fsm.transform.IsChildOf(hero.transform);
        }

        private static GameObject ResolveGameObject(UObject target)
        {
            if (target is GameObject gameObject) return gameObject;
            return (target as Component)?.gameObject;
        }

        private static string HierarchyPath(GameObject gameObject)
        {
            try
            {
                List<string> names = new List<string>();
                for (Transform current = gameObject.transform; current != null; current = current.parent)
                    names.Add(current.name);
                names.Reverse();
                return string.Join("/", names);
            }
            catch (Exception)
            {
                return gameObject == null ? "destroyed" : gameObject.name;
            }
        }
    }

    public static class ExternalMutationGuardProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Destroy(UObject target) =>
            RouteDestroy(Assembly.GetCallingAssembly(), target, 0f, immediate: false, allowDestroyingAssets: false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Destroy(UObject target, float delay) =>
            RouteDestroy(Assembly.GetCallingAssembly(), target, delay, immediate: false, allowDestroyingAssets: false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DestroyImmediate(UObject target) =>
            RouteDestroy(Assembly.GetCallingAssembly(), target, 0f, immediate: true, allowDestroyingAssets: false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DestroyImmediate(UObject target, bool allowDestroyingAssets) =>
            RouteDestroy(Assembly.GetCallingAssembly(), target, 0f, immediate: true,
                allowDestroyingAssets: allowDestroyingAssets);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SendEvent(PlayMakerFSM fsm, string eventName)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySendFsmEvent(caller, fsm, eventName)) fsm.SendEvent(eventName);
        }

        private static void RouteDestroy(
            Assembly caller, UObject target, float delay, bool immediate, bool allowDestroyingAssets)
        {
            if (ModuleLifetimeRegistry.TryDestroy(
                    caller, target, delay, immediate, allowDestroyingAssets)) return;
            if (immediate) UObject.DestroyImmediate(target, allowDestroyingAssets);
            else if (delay > 0f) UObject.Destroy(target, delay);
            else UObject.Destroy(target);
        }
    }
}
