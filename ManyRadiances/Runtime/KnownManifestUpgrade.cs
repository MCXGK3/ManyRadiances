using System;
using System.Collections.Generic;

namespace ManyRadiances.Runtime
{
    internal static class KnownManifestUpgrade
    {
        private const string AuraHash = "02336b705293032c627a17fda9f7723595e1e2d34d6e11b7770b021507cd69e1";
        private const string PurityHash = "d6bf6dfd0af1b648542363b5d05be9cfccb1abab65d0dcfd4e1e4f71e8149dc7";
        private const string SunsetHash = "e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9";
        private static readonly Dictionary<string, string> RemainingAddonHashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["abskoth"] = "aaa9fa5a573ff3fcdd7cadabb34cf47f152bbbd5399f0ebfca2c151f040be59a",
                ["marmalade"] = "ae10f2d2b73083b333e038f837a30860b7137dd35f33ec31aa16e644991acae9",
                ["radiance-extras"] = "bc4fafb1af8f932c553cf5b76ffd9afdf4926ab4327f32f172abdbfae54c167f",
                ["biblically-accurate-lasers"] = "ddcc0262cd2a331ba9df6bebbad3f6f200301209130ef6993f3eef8d797e7ef1"
            };
        private static readonly Dictionary<string, string> Any3Hashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["any-radiance-3"] = "9860e2ae26450c151e3eb0408dd4044be0b61085b71b9d152997111f74ac3f6c",
                ["quasar-radiance"] = "5c8aa8a823d889f4ff3a56c2d3f59437d0ca653f9555cf33e14fa4ba7047ed41"
            };
        private static readonly Dictionary<string, string> PantheonSupportedHashes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["abskoth"] = "aaa9fa5a573ff3fcdd7cadabb34cf47f152bbbd5399f0ebfca2c151f040be59a",
                ["any-radiance-1"] = "1b80125a42ed1ea0c50c27553de0336e8acc71cf8d8404d876b9dbb4d1f78f5f",
                ["any-radiance-2"] = "3cdec19396c7dc0a93e127f7b6eb81c1f76ec008001b430b1433485ec06ae2da",
                ["any-radiance-3"] = "9860e2ae26450c151e3eb0408dd4044be0b61085b71b9d152997111f74ac3f6c",
                ["any-radiance-prime"] = "47c211cfa8551a57f0811023fcbcb0f4a923b94ca988148a3c8a14f70fde485d",
                ["atomic-radiance"] = "dcb32241afbc3114dc2342719c3017c633df21eac922f5234be9a743d02c6400",
                ["aura-radiance"] = AuraHash,
                ["biblically-accurate-lasers"] = "ddcc0262cd2a331ba9df6bebbad3f6f200301209130ef6993f3eef8d797e7ef1",
                ["double-radiance"] = "1e67b23f6f20eab1383b934bd5dfd14bc263702947fab1f41cafca61efea592a",
                ["dumb-radiance"] = "bdfe230fd9ffcc1d9c33bc3e468551a1fb650d997e8e30d057bc77fa0e445dbc",
                ["immortal-light"] = "f24ad23bb242aa778d59868febf83cdb40df16f8f5eb2029fb68551a3b634e9b",
                ["iron-head-radiance"] = "e92e98cb934f2ac198a653f0570d7e9c929be2af9bb2f86ca0c0ca4a69f43731",
                ["laser-hudiance-sin"] = "2d6ada0b177a49673fbba3df29ced6293e13ffae76653bc531023631c6c763ba",
                ["marmalade"] = "ae10f2d2b73083b333e038f837a30860b7137dd35f33ec31aa16e644991acae9",
                ["nightclub-radiance"] = "4c596e412ee98b312516dd3774576f0c49558c76b303ac4b50da820872b8dbac",
                ["omega-radiance"] = "e3dc183164a37ef713ce4bec4a7c3ff57d921d79e72906d417fa845e6d63ce10",
                ["purity-radiance"] = PurityHash,
                ["quasar-radiance"] = "5c8aa8a823d889f4ff3a56c2d3f59437d0ca653f9555cf33e14fa4ba7047ed41",
                ["radiance-extras"] = "bc4fafb1af8f932c553cf5b76ffd9afdf4926ab4327f32f172abdbfae54c167f",
                ["sunset-radiance"] = SunsetHash,
                ["rng-radiance"] = RngRadianceAdapter.ExactSha256,
                ["supernova-radiance"] = "752d1de3f67a88361bb4cd9c3ba78b78a0328c8dc2b4d02f3b32c841593db989",
                ["ultimatum-radiance"] = AssemblyNormalizer.Ultimatum15Sha256,
                ["uradiance"] = "8b54845b723525921f22cc24ec72ec50e5f184df6c021cef8d5df86ac38f64a6"
            };

        public static bool Apply(ModuleManifest manifest, ModuleLog log)
        {
            if (manifest == null) return false;
            EnsureContainers(manifest);
            bool pantheonChanged = ApplyKnownPantheonCapability(manifest, log);
            if (ApplyRotaelis(manifest, log)) return true;
            if (ApplyRemainingAddon(manifest, log)) return true;
            if (string.Equals(manifest.Id, "aura-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(manifest.Sha256, AuraHash, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(manifest.Adapter, "auraRadiance", StringComparison.OrdinalIgnoreCase))
            {
                bool changed = AddUnique(manifest.Cleanup.RemoveComponentTypes, "AuraInfiniteDash");
                if (changed) log?.Warn("Upgraded the exact legacy Aura manifest in memory with AuraInfiniteDash cleanup");
                return changed || pantheonChanged;
            }

            if (!Any3Hashes.TryGetValue(manifest.Id ?? string.Empty, out string expectedHash) ||
                !string.Equals(manifest.Sha256, expectedHash, StringComparison.OrdinalIgnoreCase) ||
                !(string.Equals(manifest.Adapter, "legacyShim", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase)))
                return pantheonChanged;

            string oldAdapter = manifest.Adapter;
            string oldSupport = manifest.SupportLevelName;
            if (string.Equals(manifest.Id, "any-radiance-3", StringComparison.OrdinalIgnoreCase))
                manifest.DisplayName = "Any Radiance 3";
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

        private static bool ApplyKnownPantheonCapability(ModuleManifest manifest, ModuleLog log)
        {
            if (!PantheonSupportedHashes.TryGetValue(manifest.Id ?? string.Empty, out string hash) ||
                !string.Equals(manifest.Sha256, hash, StringComparison.OrdinalIgnoreCase)) return false;
            bool changed = false;
            if (!manifest.Capabilities.SupportsBossSequence)
            {
                manifest.Capabilities.SupportsBossSequence = true;
                changed = true;
            }
            if (string.Equals(manifest.Id, "immortal-light", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(manifest.Adapter, "immortalLight", StringComparison.OrdinalIgnoreCase))
            {
                manifest.Adapter = "immortalLight";
                changed = true;
            }
            if (changed)
                log?.InfoOnce("pantheon-capability",
                    "Enabled experimental Pantheon support for the exact known DLL; vanilla completion states are host-guarded");
            return changed;
        }

        private static bool ApplyRemainingAddon(ModuleManifest manifest, ModuleLog log)
        {
            if (!RemainingAddonHashes.TryGetValue(manifest.Id ?? string.Empty, out string hash) ||
                !string.Equals(manifest.Sha256, hash, StringComparison.OrdinalIgnoreCase)) return false;

            manifest.SupportLevelName = ModuleSupportLevel.Experimental.ToString();
            manifest.LoadPhaseName = ModuleLoadPhase.AttackAddon.ToString();
            manifest.Capabilities.NativeUnload = false;
            manifest.Capabilities.SupportsStacking = true;
            manifest.Capabilities.NeedsCachedPreloadsOnReactivate = true;
            manifest.Capabilities.SupportsBossSequence = true;
            manifest.Preloads.Clear();

            switch (manifest.Id.ToLowerInvariant())
            {
                case "abskoth":
                    manifest.Adapter = "abskoth";
                    manifest.Capabilities.UsesDdol = true;
                    AddPreload(manifest, "Deepnest_East_16", "Warrior/Ghost Warrior Markoth");
                    AddUnique(manifest.Cleanup.RemoveComponentTypes, "Abskoth.AbskothBehaviour");
                    AddUnique(manifest.Cleanup.ResetStaticFields, "Abskoth.Abskoth::Instance");
                    break;
                case "marmalade":
                    manifest.Adapter = "marmalade";
                    manifest.Warning = "Crash risk: each replaced fireball spawn creates a complete Marmu boss with no upstream count cap; high-rate combinations such as Any Radiance 2 can accumulate bosses until the game stalls or crashes.";
                    manifest.WarningZh = "崩溃风险：每次被替换的火球生成都会创建一个完整的马尔穆 Boss，原模块没有数量上限；与 Any Radiance 2 等高频模块叠加时可能持续堆积，最终卡死或崩溃。";
                    AddUnique(manifest.RequiresMods, "Satchel");
                    AddPreload(manifest, "Fungus3_40_boss", "Warrior/Ghost Warrior Marmu");
                    AddUnique(manifest.Cleanup.ResetStaticFields, "Marmalade.Marmalade::marmuPrefab");
                    SetLoadAfter(manifest, "abskoth");
                    break;
                case "radiance-extras":
                    manifest.Adapter = "radianceExtras";
                    manifest.Version = "1.0.0.0";
                    manifest.Capabilities.UsesDdol = true;
                    AddUnique(manifest.RequiresMods, "Satchel");
                    for (int index = 1; index <= 4; index++)
                        AddPreload(manifest, "RestingGrounds_02_boss",
                            "Warrior/Ghost Warrior Xero/Sword " + index);
                    AddPreload(manifest, "Mines_07", "Crystal Flyer");
                    AddPreload(manifest, "GG_Watcher_Knights", "Battle Control/Black Knight 1");
                    AddPreload(manifest, "Deepnest_East_16", "Warrior/Ghost Warrior Markoth");
                    AddUnique(manifest.Cleanup.RemoveComponentTypes, "Mod1.DummyComponent");
                    SetLoadAfter(manifest, "marmalade");
                    break;
                case "biblically-accurate-lasers":
                    manifest.Adapter = "biblicalLasers";
                    AddPreload(manifest, "GG_Radiance", "Boss Control/Absolute Radiance/Eye Beam Glow");
                    foreach (string type in new[]
                             {
                                 "BiblicallyAccurateLasers.RadianceLaserControl",
                                 "BiblicallyAccurateLasers.LaserEye",
                                 "BiblicallyAccurateLasers.Spin"
                             })
                        AddUnique(manifest.Cleanup.RemoveComponentTypes, type);
                    SetLoadAfter(manifest, "radiance-extras");
                    break;
            }

            log?.Warn($"Upgraded exact {manifest.Id} manifest in memory to the experimental scene-boundary adapter");
            return true;
        }

        private static void SetLoadAfter(ModuleManifest manifest, string moduleId)
        {
            manifest.LoadAfter.RemoveAll(value => string.Equals(value, moduleId, StringComparison.OrdinalIgnoreCase));
            manifest.LoadAfter.Add(moduleId);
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
            manifest.LoadAfter ??= new List<string>();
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
