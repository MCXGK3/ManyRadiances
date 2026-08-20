using System;
using System.Collections.Generic;
using System.Linq;

namespace ManyRadiances.Runtime
{
    public sealed class LoadoutProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseModuleId { get; set; }
        public List<string> MutatorIds { get; set; } = new List<string>();
        public List<string> AddonIds { get; set; } = new List<string>();
        public Dictionary<string, string> ModuleModes { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<string> GetModuleIds()
        {
            if (!string.IsNullOrWhiteSpace(BaseModuleId)) yield return BaseModuleId;
            foreach (string id in MutatorIds ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(id)) yield return id;
            foreach (string id in AddonIds ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(id)) yield return id;
        }

        public bool Contains(string moduleId) =>
            GetModuleIds().Any(id => string.Equals(id, moduleId, StringComparison.OrdinalIgnoreCase));

        public string GetMode(string moduleId) =>
            ModuleModes != null && ModuleModes.TryGetValue(moduleId, out string mode) ? mode : null;

        public LoadoutProfile Clone()
        {
            return new LoadoutProfile
            {
                Id = Id,
                Name = Name,
                BaseModuleId = BaseModuleId,
                MutatorIds = new List<string>(MutatorIds ?? new List<string>()),
                AddonIds = new List<string>(AddonIds ?? new List<string>()),
                ModuleModes = new Dictionary<string, string>(
                    ModuleModes ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    public sealed class LoadoutManager
    {
        private readonly Settings _settings;
        private readonly RuntimeLog _log;

        public LoadoutManager(Settings settings, RuntimeLog log)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _log = log ?? throw new ArgumentNullException(nameof(log));
            Normalize();
        }

        public IReadOnlyList<LoadoutProfile> Profiles => _settings.loadouts;
        public LoadoutProfile Current => Find(_settings.currentLoadoutId) ?? Profiles.First();
        public LoadoutProfile Pending => Find(_settings.pendingLoadoutId) ?? Current;

        public LoadoutProfile Find(string id) => _settings.loadouts.FirstOrDefault(
            profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));

        public LoadoutProfile Create(string name)
        {
            LoadoutProfile profile = new LoadoutProfile
            {
                Id = "loadout-" + Guid.NewGuid().ToString("N"),
                Name = MakeUniqueName(string.IsNullOrWhiteSpace(name) ? "New Loadout" : name.Trim())
            };
            _settings.loadouts.Add(profile);
            _settings.pendingLoadoutId = profile.Id;
            _log.Info($"Created loadout '{profile.Name}' ({profile.Id})");
            return profile;
        }

        public bool Rename(string id, string name)
        {
            LoadoutProfile profile = Find(id);
            if (profile == null || string.IsNullOrWhiteSpace(name)) return false;
            profile.Name = MakeUniqueName(name.Trim(), profile.Id);
            return true;
        }

        public bool Delete(string id)
        {
            LoadoutProfile profile = Find(id);
            if (profile == null || _settings.loadouts.Count <= 1) return false;
            if (string.Equals(_settings.currentLoadoutId, id, StringComparison.OrdinalIgnoreCase))
            {
                _log.Warn("Cannot delete the currently applied loadout; apply another loadout first");
                return false;
            }
            _settings.loadouts.Remove(profile);
            if (string.Equals(_settings.pendingLoadoutId, id, StringComparison.OrdinalIgnoreCase))
                _settings.pendingLoadoutId = _settings.currentLoadoutId;
            _log.Info($"Deleted loadout '{profile.Name}' ({profile.Id})");
            return true;
        }

        public bool SelectPending(string id)
        {
            LoadoutProfile profile = Find(id);
            if (profile == null) return false;
            _settings.pendingLoadoutId = id;
            _log.Info($"Pending loadout changed to {profile.Name}");
            return true;
        }

        public void MarkApplied(string id)
        {
            if (Find(id) != null) _settings.currentLoadoutId = id;
        }

        public void SetModuleEnabled(ModuleDescriptor module, bool enabled)
        {
            LoadoutProfile pending = Pending;
            RemoveModule(pending, module.Id);
            if (!enabled) return;
            switch (module.Manifest.Role)
            {
                case ModuleRole.FullReplacement:
                    if (!string.IsNullOrWhiteSpace(pending.BaseModuleId) &&
                        !string.Equals(pending.BaseModuleId, module.Id, StringComparison.OrdinalIgnoreCase))
                        RemoveModule(pending, pending.BaseModuleId);
                    pending.BaseModuleId = module.Id;
                    break;
                case ModuleRole.Addon: pending.AddonIds.Add(module.Id); break;
                default: pending.MutatorIds.Add(module.Id); break;
            }
            if ((module.Manifest.Modes?.Count ?? 0) > 0)
                pending.ModuleModes[module.Id] = module.Manifest.Modes[0].Id;
        }

        public void SetModuleMode(ModuleDescriptor module, string modeId)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            ModuleMode mode = module.Manifest.Modes?.FirstOrDefault(value =>
                string.Equals(value.Id, modeId, StringComparison.OrdinalIgnoreCase));
            if (mode == null)
            {
                SetModuleEnabled(module, false);
                return;
            }
            SetModuleEnabled(module, true);
            Pending.ModuleModes[module.Id] = mode.Id;
        }

        public IReadOnlyList<string> RemoveModulesIncompatibleWithBase(
            ModuleDescriptor basis,
            ModuleCatalog catalog)
        {
            List<string> removed = new List<string>();
            if (basis?.Manifest?.Role != ModuleRole.FullReplacement || catalog == null) return removed;
            foreach (string id in Pending.MutatorIds.Concat(Pending.AddonIds).ToArray())
            {
                ModuleDescriptor other = catalog.Find(id);
                if (other == null) continue;
                bool compatible = ContainsId(basis.Manifest.CompatibleWith, other.Id) ||
                                  ContainsId(other.Manifest.CompatibleWith, basis.Id);
                bool conflicts = ContainsId(basis.Manifest.ConflictsWith, other.Id) ||
                                 ContainsId(other.Manifest.ConflictsWith, basis.Id);
                if (compatible && !conflicts) continue;
                RemoveModule(Pending, id);
                removed.Add(id);
            }
            return removed;
        }

        public void NormalizeAgainstCatalog(ModuleCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            foreach (LoadoutProfile profile in _settings.loadouts)
            {
                string before = Describe(profile);
                string originalBase = profile.BaseModuleId;
                string[] originalMutators = profile.MutatorIds.ToArray();
                string[] originalAddons = profile.AddonIds.ToArray();
                Dictionary<string, string> originalModes = new Dictionary<string, string>(
                    profile.ModuleModes ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
                profile.BaseModuleId = null;
                profile.MutatorIds = new List<string>();
                profile.AddonIds = new List<string>();
                profile.ModuleModes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                Route(originalBase, ModuleRole.FullReplacement);
                foreach (string id in originalMutators) Route(id, ModuleRole.LegacyMutator);
                foreach (string id in originalAddons) Route(id, ModuleRole.Addon);
                Deduplicate(profile.MutatorIds);
                Deduplicate(profile.AddonIds);

                string after = Describe(profile);
                if (!string.Equals(before, after, StringComparison.Ordinal))
                    _log.Warn($"Normalized saved loadout slots: {before} -> {after}");

                void Route(string id, ModuleRole fallbackRole)
                {
                    if (string.IsNullOrWhiteSpace(id)) return;
                    ModuleDescriptor descriptor = catalog.Find(id);
                    if (descriptor?.Manifest?.SupportLevel == ModuleSupportLevel.RestartRequired ||
                        descriptor?.State == ModuleRuntimeState.RestartRequired)
                    {
                        _log.Warn($"Removed restart-only module '{id}' from hot-switch loadout '{profile.Name}'");
                        return;
                    }

                    ModuleRole role = descriptor?.Manifest?.Role ?? fallbackRole;
                    if (role == ModuleRole.FullReplacement)
                    {
                        if (string.IsNullOrWhiteSpace(profile.BaseModuleId))
                            profile.BaseModuleId = id;
                        else
                            _log.Warn($"Removed extra full replacement '{id}' from loadout '{profile.Name}'");
                    }
                    else if (role == ModuleRole.Addon)
                    {
                        profile.AddonIds.Add(id);
                    }
                    else
                    {
                        profile.MutatorIds.Add(id);
                    }

                    if ((descriptor?.Manifest?.Modes?.Count ?? 0) > 0)
                    {
                        string saved = originalModes.TryGetValue(id, out string value) ? value : null;
                        ModuleMode mode = descriptor.Manifest.Modes.FirstOrDefault(candidate =>
                            string.Equals(candidate.Id, saved, StringComparison.OrdinalIgnoreCase)) ??
                                          descriptor.Manifest.Modes[0];
                        profile.ModuleModes[id] = mode.Id;
                    }
                }
            }
            _settings.schemaVersion = Math.Max(_settings.schemaVersion, 4);
        }

        public static string Describe(LoadoutProfile profile)
        {
            if (profile == null) return "<null>";
            return $"{profile.Name} ({profile.Id}) base={profile.BaseModuleId ?? "vanilla"}; " +
                   $"mutators=[{string.Join(",", profile.MutatorIds ?? new List<string>())}]; " +
                   $"addons=[{string.Join(",", profile.AddonIds ?? new List<string>())}]; " +
                   $"modes=[{string.Join(",", profile.ModuleModes ?? new Dictionary<string, string>())}]";
        }

        private void Normalize()
        {
            _settings.loadouts ??= new List<LoadoutProfile>();
            _settings.loadouts.RemoveAll(profile => profile == null);
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LoadoutProfile profile in _settings.loadouts)
            {
                if (string.IsNullOrWhiteSpace(profile.Id) || !ids.Add(profile.Id))
                    profile.Id = "loadout-" + Guid.NewGuid().ToString("N");
                profile.Name = string.IsNullOrWhiteSpace(profile.Name) ? "Unnamed Loadout" : profile.Name.Trim();
                profile.MutatorIds ??= new List<string>();
                profile.AddonIds ??= new List<string>();
                profile.ModuleModes = new Dictionary<string, string>(
                    profile.ModuleModes ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
                Deduplicate(profile.MutatorIds);
                Deduplicate(profile.AddonIds);
            }

            if (_settings.loadouts.Count == 0)
                _settings.loadouts.Add(new LoadoutProfile { Id = "vanilla", Name = "Vanilla" });
            if (Find(_settings.currentLoadoutId) == null)
                _settings.currentLoadoutId = _settings.loadouts[0].Id;
            if (Find(_settings.pendingLoadoutId) == null)
                _settings.pendingLoadoutId = _settings.currentLoadoutId;
        }

        private string MakeUniqueName(string requested, string exceptId = null)
        {
            string candidate = requested;
            int suffix = 2;
            while (_settings.loadouts.Any(profile =>
                       !string.Equals(profile.Id, exceptId, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(profile.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                candidate = requested + " " + suffix++;
            return candidate;
        }

        private static void RemoveModule(LoadoutProfile profile, string id)
        {
            if (string.Equals(profile.BaseModuleId, id, StringComparison.OrdinalIgnoreCase)) profile.BaseModuleId = null;
            profile.MutatorIds.RemoveAll(value => string.Equals(value, id, StringComparison.OrdinalIgnoreCase));
            profile.AddonIds.RemoveAll(value => string.Equals(value, id, StringComparison.OrdinalIgnoreCase));
            profile.ModuleModes?.Remove(id);
        }

        private static void Deduplicate(List<string> values)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            values.RemoveAll(value => string.IsNullOrWhiteSpace(value) || !seen.Add(value));
        }

        private static bool ContainsId(IEnumerable<string> values, string id) =>
            (values ?? Enumerable.Empty<string>()).Any(value =>
                string.Equals(value, id, StringComparison.OrdinalIgnoreCase));
    }

    public static class SettingsMigrator
    {
        public static void MigrateLegacy(Settings settings, RuntimeLog log)
        {
            if (settings == null || settings.legacySettingsMigrated) return;
            settings.loadouts ??= new List<LoadoutProfile>();
            if (settings.loadouts.Count == 0)
            {
                LoadoutProfile migrated = new LoadoutProfile { Id = "migrated-legacy", Name = "Migrated Legacy" };
                AddIf(settings.any1, migrated.MutatorIds, BuiltInLegacyAdapter.Any1Id);
                AddIf(settings.any2, migrated.MutatorIds, BuiltInLegacyAdapter.Any2Id);
                AddIf(settings.any3, migrated.MutatorIds, BuiltInLegacyAdapter.Any3Id);
                AddIf(settings.Ultimatum, migrated.MutatorIds, BuiltInLegacyAdapter.UltimatumId);
                AddIf(settings.Dumb, migrated.MutatorIds, BuiltInLegacyAdapter.DumbId);
                AddIf(settings.Supernova, migrated.MutatorIds, BuiltInLegacyAdapter.SupernovaId);
                AddIf(settings.anyPrime, migrated.MutatorIds, BuiltInLegacyAdapter.AnyPrimeId);
                AddIf(settings.Atomic != 0, migrated.MutatorIds, BuiltInLegacyAdapter.AtomicId);
                AddIf(settings.IronHead, migrated.MutatorIds, BuiltInLegacyAdapter.IronHeadId);
                AddIf(settings.forgottenlight, migrated.MutatorIds, BuiltInLegacyAdapter.ForgottenLightId);
                AddIf(settings.immortalLight, migrated.MutatorIds, BuiltInLegacyAdapter.ImmortalLightId);
                settings.loadouts.Add(migrated);
                settings.currentLoadoutId = migrated.Id;
                settings.pendingLoadoutId = migrated.Id;
                log.Info($"Migrated {migrated.MutatorIds.Count} legacy toggle(s) into '{migrated.Name}'");
            }
            settings.legacySettingsMigrated = true;
            settings.schemaVersion = Math.Max(settings.schemaVersion, 4);
        }

        private static void AddIf(bool enabled, ICollection<string> target, string id)
        {
            if (enabled) target.Add(id);
        }
    }
}
