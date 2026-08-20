using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class PlayerDataMutationTracker
    {
        private readonly ModuleLog _log;
        private PlayerData _invincibilityTarget;
        private bool _invincibilityCaptured;
        private bool _invincibilityBaseline;
        private bool _invincibilityLastWritten;
        private PlayerData _hazardTarget;
        private bool _hazardCaptured;
        private Vector3 _hazardBaseline;
        private bool _hazardFacingBaseline;
        private Vector3 _hazardLastWritten;
        private bool _hazardFacingLastWritten;

        public PlayerDataMutationTracker(ModuleLog log) { _log = log; }

        public void SetInvincibility(PlayerData target, bool value)
        {
            if (target == null) throw new NullReferenceException("PlayerData target is null");
            if (!_invincibilityCaptured || !ReferenceEquals(_invincibilityTarget, target))
            {
                _invincibilityTarget = target;
                _invincibilityBaseline = target.isInvincible;
                _invincibilityCaptured = true;
                _log.Info($"Tracked module PlayerData.isInvincible write; baseline={_invincibilityBaseline}");
            }
            else if (target.isInvincible != _invincibilityLastWritten)
            {
                _invincibilityBaseline = target.isInvincible;
                _log.Info($"Observed external PlayerData.isInvincible change; new preserved baseline={_invincibilityBaseline}");
            }

            target.isInvincible = value;
            _invincibilityLastWritten = target.isInvincible;
        }

        public void SetHazardRespawn(PlayerData target, Vector3 position, bool facingRight)
        {
            if (target == null) throw new NullReferenceException("PlayerData target is null");
            CaptureOrRefreshHazardBaseline(target);
            target.SetHazardRespawn(position, facingRight);
            _hazardLastWritten = target.hazardRespawnLocation;
            _hazardFacingLastWritten = target.hazardRespawnFacingRight;
        }

        public void SetHazardRespawn(PlayerData target, HazardRespawnMarker marker)
        {
            if (target == null) throw new NullReferenceException("PlayerData target is null");
            CaptureOrRefreshHazardBaseline(target);
            target.SetHazardRespawn(marker);
            _hazardLastWritten = target.hazardRespawnLocation;
            _hazardFacingLastWritten = target.hazardRespawnFacingRight;
        }

        public bool Restore()
        {
            bool complete = true;
            try { RestoreInvincibility(); }
            catch (Exception exception)
            {
                complete = false;
                _log.Error(exception, "Restore tracked PlayerData.isInvincible mutation");
            }
            try { RestoreHazard(); }
            catch (Exception exception)
            {
                complete = false;
                _log.Error(exception, "Restore tracked PlayerData hazard respawn mutation");
            }
            return complete;
        }

        private void RestoreInvincibility()
        {
            if (!_invincibilityCaptured) return;
            PlayerData target = _invincibilityTarget;
            if (target != null && DebugModState.OwnsPlayerInvincibility(out string detail))
            {
                target.isInvincible = true;
                _log.Info("Preserved DebugMod-owned player invincibility: " + detail);
            }
            else if (target != null && target.isInvincible == _invincibilityLastWritten)
            {
                target.isInvincible = _invincibilityBaseline;
                _log.Info($"Restored module-owned PlayerData.isInvincible to {_invincibilityBaseline}");
            }
            else if (target != null)
            {
                _log.Info($"Preserved externally changed PlayerData.isInvincible={target.isInvincible}");
            }
            ClearInvincibility();
        }

        private void RestoreHazard()
        {
            if (!_hazardCaptured) return;
            PlayerData target = _hazardTarget;
            if (target != null && target.hazardRespawnLocation == _hazardLastWritten &&
                target.hazardRespawnFacingRight == _hazardFacingLastWritten)
            {
                target.SetHazardRespawn(_hazardBaseline, _hazardFacingBaseline);
                _log.Info($"Restored module-owned hazard respawn to {_hazardBaseline}");
            }
            else if (target != null)
            {
                _log.Info($"Preserved externally changed hazard respawn at {target.hazardRespawnLocation}");
            }
            ClearHazard();
        }

        private void CaptureOrRefreshHazardBaseline(PlayerData target)
        {
            if (!_hazardCaptured || !ReferenceEquals(_hazardTarget, target))
            {
                _hazardTarget = target;
                _hazardBaseline = target.hazardRespawnLocation;
                _hazardFacingBaseline = target.hazardRespawnFacingRight;
                _hazardCaptured = true;
                _log.Info($"Tracked module hazard respawn write; baseline={_hazardBaseline}");
            }
            else if (target.hazardRespawnLocation != _hazardLastWritten ||
                     target.hazardRespawnFacingRight != _hazardFacingLastWritten)
            {
                _hazardBaseline = target.hazardRespawnLocation;
                _hazardFacingBaseline = target.hazardRespawnFacingRight;
                _log.Info($"Observed external hazard respawn change; new preserved baseline={_hazardBaseline}");
            }
        }

        private void ClearInvincibility()
        {
            _invincibilityTarget = null;
            _invincibilityCaptured = false;
        }

        private void ClearHazard()
        {
            _hazardTarget = null;
            _hazardCaptured = false;
        }
    }

    internal static class DebugModState
    {
        public static bool OwnsPlayerInvincibility(out string detail)
        {
            detail = null;
            try
            {
                Type type = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(assembly => assembly.GetType("DebugMod.DebugMod", false))
                    .FirstOrDefault(candidate => candidate != null);
                FieldInfo field = type?.GetField("playerInvincible",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (!(field?.GetValue(null) is bool enabled) || !enabled) return false;
                detail = $"{type.Assembly.GetName().Name}::{field.Name}=true";
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static class PlayerDataMutationTrackerProxy
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetInvincibility(PlayerData target, bool value)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySetPlayerInvincibility(caller, target, value))
                target.isInvincible = value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetHazardRespawn(PlayerData target, Vector3 position, bool facingRight)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySetHazardRespawn(caller, target, position, facingRight))
                target.SetHazardRespawn(position, facingRight);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SetHazardRespawn(PlayerData target, HazardRespawnMarker marker)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (!ModuleLifetimeRegistry.TrySetHazardRespawn(caller, target, marker))
                target.SetHazardRespawn(marker);
        }
    }
}
