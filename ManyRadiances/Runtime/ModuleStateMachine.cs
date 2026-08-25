using System;
using System.Collections.Generic;

namespace ManyRadiances.Runtime
{
    public static class ModuleStateMachine
    {
        private static readonly Dictionary<ModuleRuntimeState, HashSet<ModuleRuntimeState>> Allowed =
            new Dictionary<ModuleRuntimeState, HashSet<ModuleRuntimeState>>
            {
                [ModuleRuntimeState.Discovered] = Set(ModuleRuntimeState.Invalid, ModuleRuntimeState.LoadedInactive,
                    ModuleRuntimeState.Prepared, ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.Invalid] = Set(ModuleRuntimeState.Discovered),
                [ModuleRuntimeState.LoadedInactive] = Set(ModuleRuntimeState.Prepared, ModuleRuntimeState.PendingActivation,
                    ModuleRuntimeState.Invalid, ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.Prepared] = Set(ModuleRuntimeState.PendingActivation, ModuleRuntimeState.LoadedInactive,
                    ModuleRuntimeState.Invalid, ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.PendingActivation] = Set(ModuleRuntimeState.Active, ModuleRuntimeState.LoadedInactive,
                    ModuleRuntimeState.Dirty, ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.Active] = Set(ModuleRuntimeState.PendingDeactivation, ModuleRuntimeState.Dirty,
                    ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.PendingDeactivation] = Set(ModuleRuntimeState.LoadedInactive, ModuleRuntimeState.Active,
                    ModuleRuntimeState.Dirty, ModuleRuntimeState.RestartRequired),
                [ModuleRuntimeState.Dirty] = Set(),
                [ModuleRuntimeState.RestartRequired] = Set(ModuleRuntimeState.Active)
            };

        public static void Transition(ModuleDescriptor descriptor, ModuleRuntimeState next, ModuleLog log)
        {
            if (descriptor.State == next) return;
            if (!Allowed.TryGetValue(descriptor.State, out HashSet<ModuleRuntimeState> nextStates) || !nextStates.Contains(next))
                throw new InvalidOperationException($"Illegal module state transition {descriptor.State} -> {next} for {descriptor.Id}");
            ModuleRuntimeState previous = descriptor.State;
            descriptor.State = next;
            log?.Info($"State {previous} -> {next}");
        }

        private static HashSet<ModuleRuntimeState> Set(params ModuleRuntimeState[] states) =>
            new HashSet<ModuleRuntimeState>(states);
    }
}
