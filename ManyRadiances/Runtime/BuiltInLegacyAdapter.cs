using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public sealed class BuiltInLegacyAdapter : IRadianceModuleAdapter
    {
        private readonly LeakAuditor _auditor;
        public const string Any1Id = "any-radiance-1";
        public const string Any2Id = "any-radiance-2";
        public const string Any3Id = "any-radiance-3";
        public const string UltimatumId = "ultimatum-radiance";
        public const string DumbId = "dumb-radiance";
        public const string SupernovaId = "supernova-radiance";
        public const string AnyPrimeId = "any-radiance-prime";
        public const string AtomicId = "atomic-radiance";
        public const string IronHeadId = "iron-head-radiance";
        public const string ForgottenLightId = "forgotten-light";
        public const string ImmortalLightId = "immortal-light";

        private static readonly HashSet<string> ActiveIds =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string Id => "builtInLegacy";

        public BuiltInLegacyAdapter(LeakAuditor auditor = null)
        {
            _auditor = auditor;
        }

        public ModuleValidationResult Validate(ModuleContext context) => ModuleValidationResult.Success();

        public IEnumerator Prepare(ModuleContext context)
        {
            context.Log.Info("Using the retained Forgotten Light source implementation");
            yield break;
        }

        public IEnumerator Activate(ModuleContext context)
        {
            if (context.Descriptor.Id == ForgottenLightId)
                forgottenlight.BeginPooledTrackingSession();
            ActiveIds.Add(context.Descriptor.Id);
            context.Log.Info("Enabled built-in legacy fallback for the next Radiance scene");
            yield break;
        }

        public IEnumerator Deactivate(ModuleContext context)
        {
            ActiveIds.Remove(context.Descriptor.Id);
            Type componentType = ComponentType(context.Descriptor.Id);
            int removed = 0;
            if (componentType != null)
            {
                foreach (Component component in Resources.FindObjectsOfTypeAll<Component>()
                             .Where(component => component != null && component.GetType() == componentType).ToArray())
                {
                    UnityEngine.Object.Destroy(component);
                    removed++;
                }
            }
            int restored = context.Descriptor.Id == ForgottenLightId
                ? forgottenlight.RestorePooledProjectileState()
                : 0;
            if (context.Descriptor.Id == ForgottenLightId && restored == 0)
                restored = forgottenlight.LastPooledRestoreCount;
            context.Log.Info($"Disabled built-in legacy fallback; removedComponents={removed}, " +
                             $"restoredPooledFsmActions={restored}");
            yield return null;
        }

        public ModuleAuditResult Audit(ModuleContext context)
        {
            ModuleAuditResult result = new ModuleAuditResult();
            Type componentType = ComponentType(context.Descriptor.Id);
            if (componentType == null) return result;
            int remaining = Resources.FindObjectsOfTypeAll<Component>()
                .Count(component => component != null && component.GetType() == componentType);
            if (remaining > 0) result.Add($"{remaining} built-in {componentType.FullName} component(s) remain");
            if (context.Descriptor.Id == ForgottenLightId && forgottenlight.PendingPooledMutationCount > 0)
                result.Add($"{forgottenlight.PendingPooledMutationCount} Forgotten Light pooled FSM mutation(s) remain");
            IReadOnlyList<string> callbacks = _auditor?.FindCallbacksForTypes(new[] { componentType });
            if (callbacks?.Count > 0)
                result.Add($"{callbacks.Count} built-in callback(s) remain: {string.Join(", ", callbacks.Take(5))}");
            return result;
        }

        public static void ApplyToBoss(GameObject boss)
        {
            if (boss == null) return;
            AddIfActive<forgottenlight>(boss, ForgottenLightId);
        }

        public static IReadOnlyList<ModuleDescriptor> CreateDescriptors()
        {
            return new[] { Create(ForgottenLightId, "Forgotten Light (retained source)") };
        }

        public static void ClearAll()
        {
            ActiveIds.Clear();
            forgottenlight.RestorePooledProjectileState();
        }

        private static ModuleDescriptor Create(string id, string displayName)
        {
            return new ModuleDescriptor
            {
                IsBuiltIn = true,
                State = ModuleRuntimeState.Discovered,
                Manifest = new ModuleManifest
                {
                    SchemaVersion = 1,
                    Id = id,
                    DisplayName = displayName,
                    Version = "0.1.0.0",
                    AssemblyFile = string.Empty,
                    EntryType = string.Empty,
                    Sha256 = string.Empty,
                    RoleName = "builtInLegacy",
                    Adapter = "builtInLegacy",
                    Lifecycle = "sceneBoundary",
                    ActivationBoundary = SwitchCoordinator.RadianceScene,
                    SupportLevelName = "Experimental",
                    LoadPhaseName = "LegacyMutator",
                    ExclusiveGroups = new List<string> { "absrad.legacyMutator" },
                    Capabilities = new ModuleCapabilities
                    {
                        SupportsStacking = true,
                        SupportsBossSequence = true
                    }
                }
            };
        }

        private static void AddIfActive<T>(GameObject boss, string id) where T : Component
        {
            if (ActiveIds.Contains(id)) AddIfMissing<T>(boss);
        }

        private static void AddIfMissing<T>(GameObject boss) where T : Component
        {
            if (boss.GetComponent<T>() == null) boss.AddComponent<T>();
        }

        private static Type ComponentType(string id)
        {
            if (id == ForgottenLightId) return typeof(forgottenlight);
            return null;
        }
    }
}
