using System;
using System.Collections.Generic;
using System.Linq;

namespace ManyRadiances.Runtime
{
    public sealed class PantheonGateResult
    {
        public bool SettingEnabled { get; internal set; }
        public bool CanActivate { get; internal set; }
        public IReadOnlyList<string> Blockers { get; internal set; } = Array.Empty<string>();
    }

    public static class PantheonSafetyGate
    {
        public static PantheonGateResult Evaluate(
            bool settingEnabled,
            IEnumerable<ModuleDescriptor> modules)
        {
            ModuleDescriptor[] selected = (modules ?? Enumerable.Empty<ModuleDescriptor>()).ToArray();
            string[] blockers = selected
                .Where(module => module?.Manifest?.Capabilities?.SupportsBossSequence != true)
                .Select(module => module.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new PantheonGateResult
            {
                SettingEnabled = settingEnabled,
                CanActivate = settingEnabled && blockers.Length == 0,
                Blockers = blockers
            };
        }
    }
}
