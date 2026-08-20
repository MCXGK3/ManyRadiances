using System;
using System.Collections.Generic;

namespace ManyRadiances.Runtime
{
    internal static class KnownManifestUpgrade
    {
        private const string AuraHash = "02336b705293032c627a17fda9f7723595e1e2d34d6e11b7770b021507cd69e1";
        private const string PurityHash = "d6bf6dfd0af1b648542363b5d05be9cfccb1abab65d0dcfd4e1e4f71e8149dc7";
        private const string SunsetHash = "e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9";
        private static readonly Dictionary<string, string> Any3Hashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["any-radiance-3"] = "9860e2ae26450c151e3eb0408dd4044be0b61085b71b9d152997111f74ac3f6c",
                ["quasar-radiance"] = "5c8aa8a823d889f4ff3a56c2d3f59437d0ca653f9555cf33e14fa4ba7047ed41"
            };

        public static bool Apply(ModuleManifest manifest, ModuleLog log)
        {
            if (manifest == null) return false;
            EnsureContainers(manifest);
            if (ApplyRotaelis(manifest, log)) return true;
            if (string.Equals(manifest.Id, "aura-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(manifest.Sha256, AuraHash, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(manifest.Adapter, "auraRadiance", StringComparison.OrdinalIgnoreCase))
            {
                bool changed = AddUnique(manifest.Cleanup.RemoveComponentTypes, "AuraInfiniteDash");
                if (changed) log?.Warn("Upgraded the exact legacy Aura manifest in memory with AuraInfiniteDash cleanup");
                return changed;
            }

            if (!Any3Hashes.TryGetValue(manifest.Id ?? string.Empty, out string expectedHash) ||
                !string.Equals(manifest.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase) ||
                !(string.Equals(manifest.Adapter, "legacyShim", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase)))
                return false;

            string oldAdapter = manifest.Adapter;
            string oldSupport = manifest.SupportLevelName;
            manifest.Adapter = "any3Restricted";
            manifest.SupportLevelName = ModuleSupportLevel.Experimental.ToString();
            manifest.Capabilities.NativeUnload = false;
            manifest.Capabilities.MutatesHeroFsm = true;
            manifest.Capabilities.SupportsStacking = false;
            AddUnique(manifest.RequiresMods, "Vasi");
            foreach (string value in new[]
                     {
                         "AnyRadiance.Radiance.Radiance", "AnyRadiance.Radiance.Knight",
                         "AnyRadiance.RadianceFinder", "AnyRadiance.SceneLoader"
                     })
                AddUnique(manifest.Cleanup.RemoveComponentTypes, value);
            foreach (string value in new[]
                     {
                         "HeroController::Spell Control::Quake1 Down",
                         "HeroController::Spell Control::Quake2 Down",
                         "HeroController::Spell Control::Q2 Land"
                     })
                AddUnique(manifest.Cleanup.RestoreFsmSnapshots, value);
            int removedBroadSnapshots = manifest.Cleanup.RestoreInstanceFields.RemoveAll(value =>
                value.StartsWith("PlayerData::", StringComparison.Ordinal) ||
                value.StartsWith("HeroController::", StringComparison.Ordinal));
            foreach (string value in new[]
                     {
                         "AnyRadiance.AnyRadiance::<Instance>k__BackingField",
                         "AnyRadiance.ArenaInfo::CurrentLeft", "AnyRadiance.ArenaInfo::CurrentRight",
                         "AnyRadiance.ArenaInfo::CurrentCenterX", "AnyRadiance.ArenaInfo::CurrentWidth",
                         "AnyRadiance.ArenaInfo::CurrentTop", "AnyRadiance.ArenaInfo::CurrentBottom",
                         "AnyRadiance.ArenaInfo::CurrentHeight", "AnyRadiance.Radiance.Radiance::_logic",
                         "AnyRadiance.Radiance.Radiance::<Self>k__BackingField"
                     })
                AddUnique(manifest.Cleanup.ResetStaticFields, value);
            log?.Warn($"Upgraded exact legacy manifest in memory: adapter {oldAdapter} -> any3Restricted, " +
                      $"support {oldSupport} -> Experimental; removedBroadSnapshots={removedBroadSnapshots}");
            return true;
        }

        private static bool ApplyRotaelis(ModuleManifest manifest, ModuleLog log)
        {
            bool purity = string.Equals(manifest.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(manifest.Sha256, PurityHash, StringComparison.OrdinalIgnoreCase);
            bool sunset = string.Equals(manifest.Id, "sunset-radiance", StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(manifest.Sha256, SunsetHash, StringComparison.OrdinalIgnoreCase);
            if (!purity && !sunset) return false;

            manifest.Adapter = "rotaelisRadiance";
            manifest.SupportLevelName = ModuleSupportLevel.Experimental.ToString();
            manifest.Version = purity ? "0.0.3.0" : "0.0.1.0";
            manifest.Capabilities.NativeUnload = false;
            manifest.Capabilities.UsesDdol = false;
            manifest.Capabilities.SupportsStacking = false;
            manifest.Capabilities.NeedsCachedPreloadsOnReactivate = false;
            manifest.Modes.Clear();
            manifest.Modes.Add(new ModuleMode { Id = "normal", DisplayName = "Normal", DisplayNameZh = "普通" });
            manifest.Modes.Add(new ModuleMode { Id = "hard", DisplayName = "Hard", DisplayNameZh = "困难" });
            manifest.Preloads.Clear();
            if (purity)
            {
                AddPreload(manifest, "GG_Workshop", "GG_Statue_Radiance/Spotlight/Glow Response statue_beam/light_beam_particles 3");
                AddPreload(manifest, "GG_Workshop", "gg_radiant_gate (27)");
                AddPreload(manifest, "GG_Radiance", "Boss Control");
                AddPreload(manifest, "GG_Radiance", "Boss Control/Plat Sets/Ascend Set/Radiant Plat Small (10)");
                AddPreload(manifest, "Dream_Final_Boss", "Boss Control");
                AddPreload(manifest, "GG_Soul_Master", "Mage Lord");
                AddPreload(manifest, "GG_Watcher_Knights", "Battle Control/Black Knight 1");
                AddUnique(manifest.RequiresMods, "Vasi");
                AddUnique(manifest.RequiresMods, "HKMirror");
                AddUnique(manifest.RequiresMods, "WavLib");
                AddUnique(manifest.Cleanup.AllowedPersistentTypes, "PURITY.PURITY");
            }
            else
            {
                AddPreload(manifest, "GG_Workshop", "GG_Statue_Radiance/Spotlight/Glow Response statue_beam/light_beam_particles 3");
                AddPreload(manifest, "GG_Radiance", "Boss Control");
                AddPreload(manifest, "GG_Soul_Master", "Mage Lord");
                AddUnique(manifest.RequiresMods, "Vasi");
                AddUnique(manifest.RequiresMods, "HKMirror");
                AddUnique(manifest.Cleanup.AllowedPersistentTypes, "SETTINGSUN_RADIANCE.SUNSET_RADIANCE");
            }
            manifest.Cleanup.RestoreInstanceFields.RemoveAll(value =>
                string.Equals(value, "GameCameras::tk2dCam.ZoomFactor", StringComparison.Ordinal));
            log?.Warn($"Upgraded exact {manifest.Id} manifest in memory to the managed Normal/Hard adapter");
            return true;
        }

        private static void AddPreload(ModuleManifest manifest, string scene, string objectName) =>
            manifest.Preloads.Add(new ModulePreload { Scene = scene, ObjectName = objectName });

        private static void EnsureContainers(ModuleManifest manifest)
        {
            manifest.RequiresMods ??= new List<string>();
            manifest.Preloads ??= new List<ModulePreload>();
            manifest.Capabilities ??= new ModuleCapabilities();
            manifest.Cleanup ??= new ModuleCleanupManifest();
            manifest.Cleanup.RemoveComponentTypes ??= new List<string>();
            manifest.Cleanup.RestoreFsmSnapshots ??= new List<string>();
            manifest.Cleanup.RestoreInstanceFields ??= new List<string>();
            manifest.Cleanup.ResetStaticFields ??= new List<string>();
            manifest.Cleanup.AllowedPersistentTypes ??= new List<string>();
            manifest.Modes ??= new List<ModuleMode>();
        }

        private static bool AddUnique(List<string> values, string value)
        {
            if (values.Exists(item => string.Equals(item, value, StringComparison.Ordinal))) return false;
            values.Add(value);
            return true;
        }
    }
}
