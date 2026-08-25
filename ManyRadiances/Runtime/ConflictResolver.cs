using System;
using System.Collections.Generic;
using System.Linq;

namespace ManyRadiances.Runtime
{
    public sealed class ConflictResolver
    {
        private static readonly Dictionary<string, int> GroupLimits =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["absrad.fullReplacement"] = 1,
                ["absrad.legacyMutator"] = int.MaxValue,
                ["absrad.addon"] = int.MaxValue
            };

        private readonly ModuleCatalog _catalog;

        public ConflictResolver(ModuleCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public ConflictResolution Resolve(LoadoutProfile profile)
        {
            ConflictResolution result = new ConflictResolution();
            if (profile == null)
            {
                result.MutableErrors.Add("Loadout is null");
                return result;
            }

            List<string> selectedIds = profile.GetModuleIds().ToList();
            foreach (IGrouping<string, string> duplicate in selectedIds.GroupBy(id => id, StringComparer.OrdinalIgnoreCase))
                if (duplicate.Count() > 1)
                    result.MutableErrors.Add($"Module '{duplicate.Key}' is selected more than once");

            List<ModuleDescriptor> selected = new List<ModuleDescriptor>();
            foreach (string id in selectedIds.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ModuleDescriptor module = _catalog.Find(id);
                if (module == null)
                {
                    result.MutableWarnings.Add($"Module '{id}' was not discovered and has been disabled");
                    continue;
                }
                if (module.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired ||
                    module.State == ModuleRuntimeState.RestartRequired)
                {
                    result.MutableWarnings.Add(
                        $"Module '{id}' requires a game restart and cannot be used by the hot-switch runtime; it has been disabled");
                    continue;
                }
                if (!module.IsUsable)
                {
                    result.MutableWarnings.Add($"Module '{id}' is invalid and has been disabled");
                    continue;
                }
                selected.Add(module);
            }

            ValidateProfileSlots(profile, selected, result);
            ValidateGroups(selected, result);
            ValidatePairwiseConflicts(selected, result);
            ValidateDefaultRoleCompatibility(selected, result);
            if (result.IsValid)
                TopologicalSort(selected, result);
            return result;
        }

        private static void ValidateProfileSlots(
            LoadoutProfile profile,
            IReadOnlyCollection<ModuleDescriptor> selected,
            ConflictResolution result)
        {
            if (!string.IsNullOrWhiteSpace(profile.BaseModuleId))
            {
                ModuleDescriptor basis = selected.FirstOrDefault(module =>
                    string.Equals(module.Id, profile.BaseModuleId, StringComparison.OrdinalIgnoreCase));
                if (basis != null && basis.Manifest.Role != ModuleRole.FullReplacement)
                    result.MutableErrors.Add($"Base slot module '{basis.Id}' is not a fullReplacement");
            }

            foreach (string id in profile.MutatorIds ?? Enumerable.Empty<string>())
            {
                ModuleDescriptor module = selected.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
                if (module != null && module.Manifest.Role != ModuleRole.LegacyMutator &&
                    module.Manifest.Role != ModuleRole.BuiltInLegacy)
                    result.MutableErrors.Add($"Mutator slot module '{id}' has role {module.Manifest.Role}");
            }

            foreach (string id in profile.AddonIds ?? Enumerable.Empty<string>())
            {
                ModuleDescriptor module = selected.FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
                if (module != null && module.Manifest.Role != ModuleRole.Addon)
                    result.MutableErrors.Add($"Addon slot module '{id}' has role {module.Manifest.Role}");
            }
        }

        private static void ValidateGroups(IEnumerable<ModuleDescriptor> selected, ConflictResolution result)
        {
            foreach (IGrouping<string, ModuleDescriptor> group in selected
                         .SelectMany(module => module.Manifest.ExclusiveGroups.Select(name => new { name, module }))
                         .GroupBy(item => item.name, item => item.module, StringComparer.OrdinalIgnoreCase))
            {
                int limit = GroupLimits.TryGetValue(group.Key, out int configured) ? configured : 1;
                if (group.Count() > limit)
                    result.MutableErrors.Add(
                        $"Conflict group '{group.Key}' allows {limit}, selected: {string.Join(", ", group.Select(module => module.Id))}");
            }

            ModuleDescriptor[] replacements = selected
                .Where(module => module.Manifest.Role == ModuleRole.FullReplacement).ToArray();
            if (replacements.Length > 1)
                result.MutableErrors.Add("Only one fullReplacement may be enabled: " +
                                         string.Join(", ", replacements.Select(module => module.Id)));
        }

        private static void ValidatePairwiseConflicts(IReadOnlyList<ModuleDescriptor> selected, ConflictResolution result)
        {
            for (int leftIndex = 0; leftIndex < selected.Count; leftIndex++)
            for (int rightIndex = leftIndex + 1; rightIndex < selected.Count; rightIndex++)
            {
                ModuleDescriptor left = selected[leftIndex];
                ModuleDescriptor right = selected[rightIndex];
                if (ContainsId(left.Manifest.ConflictsWith, right.Id) || ContainsId(right.Manifest.ConflictsWith, left.Id))
                    result.MutableErrors.Add($"Modules '{left.Id}' and '{right.Id}' explicitly conflict");
            }
        }

        private static void ValidateDefaultRoleCompatibility(
            IReadOnlyCollection<ModuleDescriptor> selected,
            ConflictResolution result)
        {
            ModuleDescriptor replacement = selected.FirstOrDefault(module => module.Manifest.Role == ModuleRole.FullReplacement);
            if (replacement == null) return;
            foreach (ModuleDescriptor module in selected.Where(module => module != replacement))
            {
                bool explicitCompatibility = ContainsId(replacement.Manifest.CompatibleWith, module.Id) ||
                                             ContainsId(module.Manifest.CompatibleWith, replacement.Id);
                if (!explicitCompatibility)
                    result.MutableErrors.Add(
                        $"Full replacement '{replacement.Id}' is incompatible with '{module.Id}' unless compatibility is declared");
            }
        }

        private static void TopologicalSort(List<ModuleDescriptor> selected, ConflictResolution result)
        {
            Dictionary<string, ModuleDescriptor> byId = selected.ToDictionary(module => module.Id, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, HashSet<string>> dependencies = selected.ToDictionary(
                module => module.Id,
                module => new HashSet<string>(module.Manifest.LoadAfter.Where(byId.ContainsKey), StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

            foreach (ModuleDescriptor module in selected)
            foreach (string dependencyId in dependencies[module.Id])
            {
                ModuleDescriptor dependency = byId[dependencyId];
                if (dependency.Manifest.LoadPhase > module.Manifest.LoadPhase)
                    result.MutableErrors.Add(
                        $"'{module.Id}' cannot load after later phase module '{dependency.Id}'");
            }
            if (!result.IsValid) return;

            HashSet<string> emitted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (emitted.Count < selected.Count)
            {
                ModuleDescriptor next = selected
                    .Where(module => !emitted.Contains(module.Id) && dependencies[module.Id].All(emitted.Contains))
                    .OrderBy(module => module.Manifest.LoadPhase)
                    .ThenBy(module => module.Id, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (next == null)
                {
                    result.MutableErrors.Add("loadAfter contains a cycle among selected modules");
                    return;
                }
                emitted.Add(next.Id);
                result.MutableOrder.Add(next);
            }
        }

        private static bool ContainsId(IEnumerable<string> values, string id) =>
            (values ?? Enumerable.Empty<string>()).Any(value => string.Equals(value, id, StringComparison.OrdinalIgnoreCase));
    }
}
