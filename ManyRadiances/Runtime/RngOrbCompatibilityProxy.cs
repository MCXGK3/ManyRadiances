using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Exact-binary target for RNGRadiance.any1.ModifyOrb. The original method edits
    /// pooled Orb Control actions after the object has already run Init, then relies on
    /// Destroy to keep those edits out of the global pool. The host session makes both
    /// parts deterministic and owns the affected instances.
    /// </summary>
    public static class RngOrbCompatibilityProxy
    {
        private static readonly Dictionary<Assembly, RngOrbCompatibilitySession> Sessions =
            new Dictionary<Assembly, RngOrbCompatibilitySession>();

        internal static void Register(Assembly assembly, RngOrbCompatibilitySession session)
        {
            if (assembly != null && session != null) Sessions[assembly] = session;
        }

        internal static void Unregister(Assembly assembly, RngOrbCompatibilitySession session)
        {
            if (assembly != null && Sessions.TryGetValue(assembly, out RngOrbCompatibilitySession current) &&
                ReferenceEquals(current, session))
                Sessions.Remove(assembly);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Install(MonoBehaviour owner)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!Sessions.TryGetValue(caller, out RngOrbCompatibilitySession session)) return;
            try
            {
                session.Install(owner);
            }
            catch (Exception exception)
            {
                session.RecordFailure("Install RNG orb compatibility", exception);
            }
        }

        internal static bool TryDestroy(
            Assembly caller, UObject target, float delay, bool immediate, bool allowDestroyingAssets)
        {
            if (caller == null || target == null ||
                !Sessions.TryGetValue(caller, out RngOrbCompatibilitySession session)) return false;
            GameObject gameObject = target as GameObject ?? (target as Component)?.gameObject;
            return gameObject != null && session.TryDestroyTouched(
                gameObject, target, delay, immediate, allowDestroyingAssets, "normalized module call");
        }
    }
}
