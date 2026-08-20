using ManyRadiances.Runtime;
using Mono.Cecil;
using NUnit.Framework;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace ManyRadiances.Tests
{
    [TestFixture]
    [NonParallelizable]
    public sealed class RuntimeTests
    {
        private string _root;
        private RuntimeLog _log;
        private string _fixtureAssembly;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ManyRadiances.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _log = new RuntimeLog(_ => { }, _ => { }, _ => { });
            _fixtureAssembly = typeof(TestFixture.FixtureMod).Assembly.Location;
        }

        [TearDown]
        public void TearDown()
        {
            _log.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void Catalog_accepts_valid_hashed_fixture()
        {
            CreateModule("valid-module", "legacyMutator");
            ModuleCatalog catalog = Scan();

            ModuleDescriptor module = catalog.Find("valid-module");
            Assert.That(module, Is.Not.Null);
            Assert.That(module.IsUsable, Is.True,
                string.Join("; ", module.Validation.Issues.Select(issue => issue.ToString())));
            Assert.That(module.Metadata.EntryInterfaces, Does.Contain("Modding.ITogglableMod"));
        }

        [Test]
        public void Laser_sin_manifest_is_exact_and_conflicts_reciprocally_with_nightclub()
        {
            string root = Path.Combine(RepositoryRoot(), "Examples", "LegacyLocal");
            ModuleManifest sin = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(
                Path.Combine(root, "laser-hudiance-sin", "module.json")));
            ModuleManifest nightclub = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(
                Path.Combine(root, "nightclub-radiance", "module.json")));

            Assert.That(sin.Sha256, Is.EqualTo(
                "5bf1831f758cc6ed78d669435a963af745496a3d0db98401ba30df5f67a47623"));
            Assert.That(sin.EntryType, Is.EqualTo("ElderFu.ElderFu"));
            Assert.That(sin.RequiresMods, Does.Contain("Satchel"));
            Assert.That(sin.Cleanup.RemoveComponentTypes, Does.Contain("ElderFu.Radiance"));
            Assert.That(sin.ConflictsWith, Does.Contain(nightclub.Id));
            Assert.That(nightclub.ConflictsWith, Does.Contain(sin.Id));
        }

        [Test]
        public void Catalog_rejects_hash_mismatch_path_escape_and_unknown_adapter()
        {
            ModuleManifest badHash = CreateModule("bad-hash", "legacyMutator");
            badHash.Sha256 = new string('0', 64);
            RewriteManifest("bad-hash", badHash);

            ModuleManifest escape = CreateModule("path-escape", "legacyMutator");
            escape.AssemblyFile = "../Fixture.dll";
            RewriteManifest("path-escape", escape);

            ModuleManifest adapter = CreateModule("bad-adapter", "legacyMutator");
            adapter.Adapter = "executeFromJson";
            RewriteManifest("bad-adapter", adapter);

            ModuleCatalog catalog = Scan();
            Assert.That(catalog.Find("bad-hash").Validation.Issues.Any(issue => issue.Code == "sha256.mismatch"), Is.True);
            Assert.That(catalog.Find("path-escape").Validation.Issues.Any(issue => issue.Code == "assemblyFile.invalid"), Is.True);
            Assert.That(catalog.Find("bad-adapter").Validation.Issues.Any(issue => issue.Code == "adapter.untrusted"), Is.True);
        }

        [Test]
        public void Catalog_rejects_duplicate_json_properties()
        {
            ModuleManifest manifest = CreateModule("duplicate-json", "legacyMutator");
            string path = Path.Combine(_root, "Modules", "duplicate-json", "module.json");
            string json = JsonConvert.SerializeObject(manifest, Formatting.Indented);
            json = json.Replace("\"id\": \"duplicate-json\",",
                "\"id\": \"duplicate-json\",\r\n  \"id\": \"shadow-id\",");
            File.WriteAllText(path, json);

            ModuleDescriptor descriptor = Scan().Modules.Single();
            Assert.That(descriptor.State, Is.EqualTo(ModuleRuntimeState.Invalid));
            Assert.That(descriptor.Validation.Issues.Any(issue => issue.Code == "manifest.read"), Is.True);
        }

        [Test]
        public void Rotaelis_cleanup_preserves_fixed_attack_choice_arrays()
        {
            MethodInfo clear = typeof(RotaelisRadianceAdapter).GetMethod(
                "TryClearDynamicCollection", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(clear, Is.Not.Null);

            int[] attackChoices = { 1, 2, 3, 4, 5 };
            List<int> transientObjects = new List<int> { 1, 2, 3 };

            Assert.That(clear.Invoke(null, new object[] { attackChoices }), Is.False);
            Assert.That(attackChoices, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
            Assert.That(clear.Invoke(null, new object[] { transientObjects }), Is.True);
            Assert.That(transientObjects, Is.Empty);
        }

        [Test]
        public void Rotaelis_cleanup_detaches_raw_and_host_wrapped_battle_hooks()
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                       typeof(RotaelisRadianceAdapter).Assembly.Location))
            {
                MethodDefinition detach = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == typeof(RotaelisRadianceAdapter).FullName)
                    .Methods.Single(method => method.Name == "DetachKnownHooks");
                string[] fields = detach.Body.Instructions
                    .Select(instruction => instruction.Operand as FieldReference)
                    .Where(field => field != null).Select(field => field.Name).Distinct().ToArray();
                Assert.That(fields, Does.Contain("_moduleFsmStart"));
                Assert.That(fields, Does.Contain("_fsmStart"));
                Assert.That(fields, Does.Contain("_moduleTakeDamage"));
                Assert.That(fields, Does.Contain("_takeDamage"));
            }
        }

        [Test]
        public void Rotaelis_adapter_never_installs_the_original_hero_lifecycle_hook()
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                       typeof(RotaelisRadianceAdapter).Assembly.Location))
            {
                TypeDefinition adapter = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == typeof(RotaelisRadianceAdapter).FullName);
                MethodDefinition install = adapter.Methods.Single(method => method.Name == "InstallBattleHooks");
                string[] fields = install.Body.Instructions.Select(instruction => instruction.Operand as FieldReference)
                    .Where(field => field != null).Select(field => field.Name).Distinct().ToArray();
                Assert.That(fields, Does.Contain("_fsmStart"));
                Assert.That(fields, Does.Not.Contain("_heroUpdate"));

                string[] activationFields = Flatten(adapter).SelectMany(type => type.Methods)
                    .Where(method => method.HasBody && (method.Name == "Activate" || method.Name == "MoveNext"))
                    .SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as FieldReference)
                    .Where(field => field != null).Select(field => field.Name).ToArray();
                Assert.That(activationFields, Does.Contain("_battleSession"));
            }
        }

        [Test]
        public void Rotaelis_arena_proxy_is_scene_handle_scoped_and_idempotent()
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                       typeof(RotaelisRadianceAdapter).Assembly.Location))
            {
                TypeDefinition proxy = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == "ManyRadiances.Runtime.RotaelisArenaCompatibilityProxy");
                MethodDefinition find = proxy.Methods.Single(method => method.Name == "FindInScene");
                Assert.That(find.Body.Instructions.Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method != null).Select(method => method.Name), Does.Contain("GetRootGameObjects"));

                TypeDefinition session = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == "ManyRadiances.Runtime.RotaelisArenaSession");
                MethodDefinition apply = session.Methods.Single(method => method.Name == "TryApply");
                MethodDefinition begin = session.Methods.Single(method => method.Name == "BeginScene");
                string[] fields = new[] { apply, begin }.SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as FieldReference)
                    .Where(field => field != null).Select(field => field.Name).Distinct().ToArray();
                Assert.That(fields, Does.Contain("_sceneHandle"));
                Assert.That(fields, Does.Contain("_applied"));
            }
        }

        [Test]
        public void Rotaelis_music_session_clones_and_conditionally_restores_the_action_cue()
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                       typeof(RotaelisRadianceAdapter).Assembly.Location))
            {
                TypeDefinition session = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == "ManyRadiances.Runtime.RotaelisMusicCueSession");
                MethodDefinition prepare = session.Methods.Single(method => method.Name == "PrepareBeforeModulePatch");
                Assert.That(prepare.Body.Instructions.Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method != null).Select(method => method.Name), Does.Contain("Instantiate"));
                MethodDefinition end = session.Methods.Single(method => method.Name == "EndScene");
                string[] calls = end.Body.Instructions.Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method != null).Select(method => method.Name).ToArray();
                Assert.That(calls, Does.Contain("set_Value"));
                Assert.That(calls, Does.Contain("Destroy"));
            }
        }

        [Test]
        public void Statue_preview_never_calls_logical_dream_owner_or_state_mutators()
        {
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                       typeof(RadianceStatueController).Assembly.Location))
            {
                TypeDefinition controller = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == typeof(RadianceStatueController).FullName);
                string[] calls = controller.Methods.Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method != null).Select(method => method.Name).ToArray();
                Assert.That(calls, Does.Not.Contain("SetOwner"));
                Assert.That(calls, Does.Not.Contain("SetDreamVersion"));
                Assert.That(calls, Does.Not.Contain("SetState"));
            }
        }

        [Test]
        public void PlayerData_tracker_preserves_a_later_external_debug_write()
        {
            List<string> messages = new List<string>();
            using (RuntimeLog log = new RuntimeLog(messages.Add, messages.Add, messages.Add))
            {
                PlayerData player = (PlayerData)System.Runtime.Serialization.FormatterServices
                    .GetUninitializedObject(typeof(PlayerData));
                player.isInvincible = false;
                Type trackerType = typeof(ModuleManifest).Assembly.GetType(
                    "ManyRadiances.Runtime.PlayerDataMutationTracker", true);
                object tracker = Activator.CreateInstance(trackerType, log.ForModule("debug-boundary"));
                trackerType.GetMethod("SetInvincibility").Invoke(tracker, new object[] { player, true });

                player.isInvincible = false; // Simulates a later Debug/other-mod write.
                trackerType.GetMethod("Restore").Invoke(tracker, null);

                Assert.That(player.isInvincible, Is.False);
                Assert.That(messages.Any(value => value.Contains(
                    "Preserved externally changed PlayerData.isInvincible=False")), Is.True);
            }
        }

        [Test]
        public void Dependency_validation_rejects_missing_mod_and_bundled_shared_library()
        {
            ModuleManifest manifest = CreateModule("dependency-test", "legacyMutator");
            manifest.RequiresMods.Add("DefinitelyMissingManyRadiancesDependency");
            RewriteManifest("dependency-test", manifest);
            string moduleDirectory = Path.Combine(_root, "Modules", "dependency-test");
            string fakeWavLib = Path.Combine(moduleDirectory, "WavLib.dll");
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                _fixtureAssembly, new ReaderParameters { InMemory = true }))
            {
                assembly.Name.Name = "WavLib";
                assembly.MainModule.Name = "WavLib.dll";
                assembly.Write(fakeWavLib);
            }

            ModuleDescriptor descriptor = Scan().Find("dependency-test");
            using (DependencyResolver resolver = new DependencyResolver(_log, _ => false))
            {
                ModuleValidationResult validation = resolver.Validate(descriptor);
                Assert.That(validation.Issues.Any(issue => issue.Code == "dependency.missing"), Is.True);
                Assert.That(validation.Issues.Any(issue => issue.Code == "dependency.bundled"), Is.True);
            }
        }

        [Test]
        public void Dependency_probe_accepts_loaded_library_without_mod_entry()
        {
            using (DependencyResolver resolver = new DependencyResolver(_log))
            {
                string assemblyName = typeof(TestFixture.FixtureMod).Assembly.GetName().Name;
                Assert.That(resolver.TryResolveRequirement(assemblyName, out string detail), Is.True);
                Assert.That(detail, Does.Contain("loaded assembly"));
            }
        }

        [Test]
        public void Independent_session_log_uses_daily_directory_and_utf8()
        {
            string diagnosticRoot = Path.Combine(_root, "DiagnosticRoot");
            string path;
            using (RuntimeLog log = new RuntimeLog(_ => { }, _ => { }, _ => { }, diagnosticRoot))
            {
                path = log.SessionLogPath;
                log.Info("中文 diagnostic marker");
                log.Flush();
                Assert.That(path, Is.Not.Null.And.Not.Empty);
                Assert.That(Path.GetDirectoryName(path), Does.EndWith(DateTime.Now.ToString("yyyy-MM-dd")));
            }
            Assert.That(File.ReadAllText(path), Does.Contain("中文 diagnostic marker"));
        }

        [Test]
        public void External_session_log_keeps_first_stack_and_summarizes_repeats()
        {
            string diagnosticRoot = Path.Combine(_root, "RateLimitedDiagnosticRoot");
            string path;
            using (RuntimeLog log = new RuntimeLog(_ => { }, _ => { }, _ => { }, diagnosticRoot))
            {
                path = log.SessionLogPath;
                for (int index = 0; index < 50; index++)
                    log.CaptureExternal("UNITY-Exception", "repeating failure", "stack-marker");
                log.Flush();
            }

            string[] lines = File.ReadAllLines(path);
            Assert.That(lines.Count(line => line.Contains("[EXTERNAL/UNITY-Exception]")), Is.EqualTo(1));
            Assert.That(lines.Count(line => line.Contains("stack-marker")), Is.EqualTo(1));
            Assert.That(lines.Any(line => line.Contains("Suppressed 49 repeated message(s)")), Is.True);
        }

        [Test]
        public void Internal_keyed_log_keeps_first_stack_and_summarizes_repeats()
        {
            string diagnosticRoot = Path.Combine(_root, "InternalRateLimitRoot");
            string path;
            Exception failure;
            try { throw new InvalidOperationException("internal-stack-marker"); }
            catch (Exception exception) { failure = exception; }

            using (RuntimeLog log = new RuntimeLog(_ => { }, _ => { }, _ => { }, diagnosticRoot))
            {
                path = log.SessionLogPath;
                ModuleLog module = log.ForModule("rate-test");
                for (int index = 0; index < 40; index++)
                    module.ErrorLimited("same-operation", failure, "Repeated module operation");
                module.InfoOnce("activation", "single activation marker");
                module.InfoOnce("activation", "must not be written");
                log.Flush();
            }

            string contents = File.ReadAllText(path);
            Assert.That(Count(contents, "RuntimeTests.Internal_keyed_log_keeps_first_stack"), Is.EqualTo(1));
            Assert.That(contents, Does.Contain("Suppressed 39 repeated internal message(s)"));
            Assert.That(Count(contents, "single activation marker"), Is.EqualTo(1));
            Assert.That(contents, Does.Not.Contain("must not be written"));
        }

        [Test]
        public void Any3_pool_cleanup_helpers_support_generic_dictionaries_through_IDictionary()
        {
            Type guard = typeof(ModuleManifest).Assembly.GetType(
                "ManyRadiances.Runtime.AnyRadianceSharedStateGuard", true);
            MethodInfo contains = guard.GetMethod("ContainsReference",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo remove = guard.GetMethod("RemoveReferenceKey",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo snapshot = guard.GetMethod("SnapshotEntries",
                BindingFlags.Static | BindingFlags.NonPublic);
            object key = new object();
            IDictionary dictionary = new Dictionary<object, object> { [key] = new object() };

            Assert.That((bool)contains.Invoke(null, new[] { dictionary, key }), Is.True);
            Assert.That(((DictionaryEntry[])snapshot.Invoke(null, new object[] { dictionary })).Length, Is.EqualTo(1));
            Assert.DoesNotThrow(() => remove.Invoke(null, new[] { dictionary, key }));
            Assert.That(dictionary.Count, Is.Zero);
        }

        [Test]
        public void Any3_restricted_adapter_rejects_an_unbound_binary_before_loading()
        {
            ModuleManifest manifest = CreateModule("any-radiance-3", "fullReplacement");
            manifest.Adapter = "any3Restricted";
            manifest.EntryType = "AnyRadiance.AnyRadiance";
            manifest.SupportLevelName = "Experimental";
            manifest.LoadPhaseName = "BaseReplacement";
            manifest.Capabilities.MutatesHeroFsm = true;
            manifest.RequiresMods.Add("Vasi");
            manifest.Cleanup.RemoveComponentTypes.AddRange(new[]
            {
                "AnyRadiance.Radiance.Radiance", "AnyRadiance.Radiance.Knight",
                "AnyRadiance.RadianceFinder", "AnyRadiance.SceneLoader"
            });
            manifest.Cleanup.RestoreFsmSnapshots.AddRange(new[]
            {
                "HeroController::Spell Control::Quake1 Down",
                "HeroController::Spell Control::Quake2 Down",
                "HeroController::Spell Control::Q2 Land"
            });
            RewriteManifest(manifest.Id, manifest);

            ModuleDescriptor descriptor = Scan().Find(manifest.Id);
            Assert.That(descriptor.Validation.Issues.Any(issue => issue.Code == "adapter.hash"), Is.True);
            Assert.That(descriptor.State, Is.EqualTo(ModuleRuntimeState.Invalid));
        }

        [Test]
        public void Catalog_upgrades_the_exact_legacy_any3_manifest_in_memory()
        {
            ModuleManifest manifest = CreateModule("any-radiance-3", "fullReplacement");
            manifest.Sha256 = "9860e2ae26450c151e3eb0408dd4044be0b61085b71b9d152997111f74ac3f6c";
            manifest.EntryType = "AnyRadiance.AnyRadiance";
            manifest.Adapter = "legacyShim";
            manifest.SupportLevelName = "RestartRequired";
            manifest.Capabilities.MutatesHeroFsm = false;
            manifest.RequiresMods.Add("Vasi");
            manifest.Cleanup = new ModuleCleanupManifest();
            manifest.Cleanup.RestoreInstanceFields.Add("PlayerData::isInvincible");
            RewriteManifest(manifest.Id, manifest);

            ModuleDescriptor descriptor = Scan().Find(manifest.Id);
            Assert.That(descriptor.Manifest.Adapter, Is.EqualTo("any3Restricted"));
            Assert.That(descriptor.Manifest.SupportLevel, Is.EqualTo(ModuleSupportLevel.Experimental));
            Assert.That(descriptor.Manifest.Capabilities.MutatesHeroFsm, Is.True);
            Assert.That(descriptor.Manifest.Cleanup.RemoveComponentTypes,
                Does.Contain("AnyRadiance.Radiance.Radiance"));
            Assert.That(descriptor.Manifest.Cleanup.RestoreFsmSnapshots,
                Does.Contain("HeroController::Spell Control::Q2 Land"));
            Assert.That(descriptor.Manifest.Cleanup.RestoreInstanceFields,
                Does.Not.Contain("PlayerData::isInvincible"));
            Assert.That(descriptor.Validation.Issues.Any(issue => issue.Code == "sha256.mismatch"), Is.True);
        }

        [Test]
        public void Catalog_upgrades_the_exact_legacy_aura_cleanup_in_memory()
        {
            ModuleManifest manifest = CreateModule("aura-radiance", "fullReplacement");
            manifest.Sha256 = "02336b705293032c627a17fda9f7723595e1e2d34d6e11b7770b021507cd69e1";
            manifest.EntryType = "AuraRadiance";
            manifest.Adapter = "auraRadiance";
            manifest.Capabilities.UsesDdol = true;
            manifest.Cleanup.DestroyDdolSelectors.Add("AuraSceneController");
            manifest.Cleanup.RemoveComponentTypes.AddRange(new[] { "AuraSceneController", "AbsFinder" });
            manifest.Cleanup.RestoreInstanceFields.Add("GameCameras::tk2dCam.ZoomFactor");
            manifest.Cleanup.ResetStaticFields.AddRange(new[]
            {
                "AuraRadiance::Halo0Texture", "AuraRadiance::Halo1Texture", "AuraRadiance::Halo2Texture"
            });
            RewriteManifest(manifest.Id, manifest);

            ModuleDescriptor descriptor = Scan().Find(manifest.Id);
            Assert.That(descriptor.Manifest.Cleanup.RemoveComponentTypes, Does.Contain("AuraInfiniteDash"));
            Assert.That(descriptor.Validation.Issues.Any(issue => issue.Code == "adapter.auraRadianceConfig"), Is.False);
            Assert.That(descriptor.Validation.Issues.Any(issue => issue.Code == "sha256.mismatch"), Is.True);
        }

        [Test]
        public void Strong_named_fixture_is_downgraded_to_restart_required_and_not_normalized()
        {
            ModuleManifest manifest = CreateModule("strong-name", "legacyMutator");
            string source = Path.Combine(_root, "Modules", "strong-name", "Fixture.dll");
            string rewritten = source + ".new";
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                source, new ReaderParameters { InMemory = true }))
            {
                assembly.Name.PublicKey = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
                assembly.Write(rewritten);
            }
            File.Copy(rewritten, source, true);
            File.Delete(rewritten);
            manifest.Sha256 = Sha256(source);
            RewriteManifest("strong-name", manifest);

            ModuleDescriptor descriptor = Scan().Find("strong-name");
            Assert.That(descriptor.Validation.IsValid, Is.True);
            Assert.That(descriptor.State, Is.EqualTo(ModuleRuntimeState.RestartRequired));
            Assert.Throws<AssemblyNormalizationException>(() =>
                new AssemblyNormalizer(Path.Combine(_root, "StrongCache"), _log).Normalize(descriptor));
        }

        [Test]
        public void Normalizer_renames_identity_instruments_owned_resources_and_hits_cache()
        {
            CreateModule("normalize-me", "legacyMutator");
            ModuleDescriptor descriptor = Scan().Find("normalize-me");
            string sourceHashBefore = Sha256(descriptor.SourceAssemblyPath);
            AssemblyNormalizer normalizer = new AssemblyNormalizer(Path.Combine(_root, "Cache"), _log);

            string normalized = normalizer.Normalize(descriptor);
            DateTime firstWrite = File.GetLastWriteTimeUtc(normalized);
            string second = normalizer.Normalize(descriptor);

            Assert.That(second, Is.EqualTo(normalized));
            Assert.That(File.GetLastWriteTimeUtc(second), Is.EqualTo(firstWrite));
            Assert.That(Sha256(descriptor.SourceAssemblyPath), Is.EqualTo(sourceHashBefore));
            string markerPath = Path.Combine(Path.GetDirectoryName(normalized), "cache.json");
            Dictionary<string, object> marker = JsonConvert.DeserializeObject<Dictionary<string, object>>(
                File.ReadAllText(markerPath));
            Assert.That(Convert.ToInt32(marker["NormalizerVersion"]), Is.EqualTo(9));

            marker["NormalizerVersion"] = 8;
            File.WriteAllText(markerPath, JsonConvert.SerializeObject(marker, Formatting.Indented));
            File.WriteAllText(normalized, "stale-v8-cache");
            normalized = normalizer.Normalize(descriptor);
            marker = JsonConvert.DeserializeObject<Dictionary<string, object>>(File.ReadAllText(markerPath));
            Assert.That(Convert.ToInt32(marker["NormalizerVersion"]), Is.EqualTo(9));
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
            {
                Assert.That(assembly.Name.Name, Does.StartWith("ManyRadiances.Module.normalize_me."));
                bool instrumented = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Any(instruction => instruction.Operand is MethodReference method &&
                        method.DeclaringType.FullName == "ManyRadiances.Runtime.DdolTrackerProxy" &&
                        method.Name == "DontDestroyOnLoad");
                Assert.That(instrumented, Is.True);
                bool coroutineInstrumented = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Any(instruction => instruction.Operand is MethodReference method &&
                        method.DeclaringType.FullName == "ManyRadiances.Runtime.CoroutineTrackerProxy" &&
                        method.Name == "StartCoroutine");
                Assert.That(coroutineInstrumented, Is.True);
                bool assetBundleInstrumented = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Any(instruction => instruction.Operand is MethodReference method &&
                        method.DeclaringType.FullName == "ManyRadiances.Runtime.AssetBundleTrackerProxy" &&
                        method.Name == "LoadFromMemory");
                Assert.That(assetBundleInstrumented, Is.True);
                MethodReference[] playerDataProxies = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method?.DeclaringType.FullName ==
                                     "ManyRadiances.Runtime.PlayerDataMutationTrackerProxy")
                    .ToArray();
                Assert.That(playerDataProxies.Any(method => method.Name == "SetInvincibility"), Is.True);
                Assert.That(playerDataProxies.Any(method => method.Name == "SetHazardRespawn"), Is.True);
                MethodReference[] mutationGuards = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method?.DeclaringType.FullName ==
                                     "ManyRadiances.Runtime.ExternalMutationGuardProxy")
                    .ToArray();
                Assert.That(mutationGuards.Any(method => method.Name == "Destroy"), Is.True);
                Assert.That(mutationGuards.Any(method => method.Name == "SendEvent"), Is.True);
                string[] rigidbodyProxies = assembly.MainModule.Types.SelectMany(Flatten)
                    .SelectMany(type => type.Methods).Where(method => method.HasBody)
                    .SelectMany(method => method.Body.Instructions)
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method?.DeclaringType.FullName ==
                                     "ManyRadiances.Runtime.RigidbodyMutationTrackerProxy")
                    .Select(method => method.Name).Distinct().ToArray();
                Assert.That(rigidbodyProxies, Does.Contain("SetGravityScale"));
                Assert.That(rigidbodyProxies, Does.Contain("SetVelocity"));
            }
        }

        [Test]
        public void Normalizer_migrates_isolated_settings_to_new_source_hash()
        {
            ModuleManifest manifest = CreateModule("settings-upgrade", "legacyMutator");
            ModuleDescriptor firstDescriptor = Scan().Find("settings-upgrade");
            AssemblyNormalizer normalizer = new AssemblyNormalizer(Path.Combine(_root, "SettingsCache"), _log);
            string firstAssembly = normalizer.Normalize(firstDescriptor);
            string firstSettings = Path.Combine(Path.GetDirectoryName(firstAssembly), "FixtureMod.GlobalSettings.json");
            File.WriteAllText(firstSettings, "{\"marker\":1}");

            string source = firstDescriptor.SourceAssemblyPath;
            string rewritten = source + ".new";
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                source, new ReaderParameters { InMemory = true }))
            {
                assembly.Name.Version = new Version(1, 2, 3, 5);
                assembly.MainModule.Mvid = Guid.NewGuid();
                assembly.Write(rewritten);
            }
            File.Copy(rewritten, source, true);
            File.Delete(rewritten);
            manifest.Version = "1.2.3.5";
            manifest.Sha256 = Sha256(source);
            RewriteManifest("settings-upgrade", manifest);

            ModuleDescriptor upgradedDescriptor = Scan().Find("settings-upgrade");
            string upgradedAssembly = normalizer.Normalize(upgradedDescriptor);
            string upgradedSettings = Path.Combine(Path.GetDirectoryName(upgradedAssembly), "FixtureMod.GlobalSettings.json");
            Assert.That(upgradedAssembly, Is.Not.EqualTo(firstAssembly));
            Assert.That(File.ReadAllText(upgradedSettings), Is.EqualTo("{\"marker\":1}"));
        }

        [TestCase("MANYRADIANCES_IRON_DLL", "local-iron-head", "IronHeadRadiance.IronHeadRadiance", "1.0.0.0", "legacyMutator", "nativeToggle")]
        [TestCase("MANYRADIANCES_DOUBLE_DLL", "local-double-radiance", "DoubleRadiance.DoubleRadiance", "1.0.0.0", "addon", "doubleRadiance")]
        [Category("LocalIntegration")]
        public void Local_real_binary_validates_and_normalizes(
            string environmentVariable,
            string id,
            string entryType,
            string version,
            string role,
            string adapter)
        {
            string source = Environment.GetEnvironmentVariable(environmentVariable);
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                Assert.Ignore($"Set {environmentVariable} to run this local-only integration test");

            CreateExternalModule(id, source, entryType, version, role, adapter);
            ModuleDescriptor descriptor = Scan().Find(id);
            Assert.That(descriptor.IsUsable, Is.True,
                string.Join("; ", descriptor.Validation.Issues.Select(issue => issue.ToString())));
            string normalized = new AssemblyNormalizer(Path.Combine(_root, "IntegrationCache"), _log).Normalize(descriptor);
            Assert.That(File.Exists(normalized), Is.True);
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
                Assert.That(assembly.Name.Name, Does.StartWith("ManyRadiances.Module."));
        }

        [Test]
        [Category("LocalIntegration")]
        public void Local_Any1_rewrites_the_legacy_BeamSweeperClone_start_method()
        {
            string source = Environment.GetEnvironmentVariable("MANYRADIANCES_ANY1_DLL");
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                Assert.Ignore("Set MANYRADIANCES_ANY1_DLL to run the exact Any1 compatibility test");

            string repository = RepositoryRoot();
            string manifestPath = Path.Combine(repository, "Examples", "LegacyLocal",
                "any-radiance-1", "module.json");
            ModuleManifest manifest = JsonConvert.DeserializeObject<ModuleManifest>(
                File.ReadAllText(manifestPath));
            string directory = Path.Combine(_root, "Modules", manifest.Id);
            Directory.CreateDirectory(directory);
            File.Copy(source, Path.Combine(directory, manifest.AssemblyFile));
            File.Copy(manifestPath, Path.Combine(directory, "module.json"));

            ModuleDescriptor descriptor = Scan().Find(manifest.Id);
            Assert.That(descriptor.IsUsable, Is.True,
                string.Join("; ", descriptor.Validation.Issues.Select(issue => issue.ToString())));
            string normalized = new AssemblyNormalizer(Path.Combine(_root, "Any1Cache"), _log)
                .Normalize(descriptor);
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
            {
                MethodDefinition start = assembly.MainModule.Types.SelectMany(Flatten)
                    .Single(type => type.FullName == "UltimatumRadiance.BeamSweeperClone")
                    .Methods.Single(method => method.Name == "Start");
                MethodReference[] calls = start.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Where(method => method != null).ToArray();
                Assert.That(calls, Has.Length.EqualTo(1));
                Assert.That(calls[0].DeclaringType.FullName,
                    Is.EqualTo("ManyRadiances.Runtime.Any1CompatibilityProxy"));
                Assert.That(calls[0].Name, Is.EqualTo("StartBeamSweeperClone"));
            }
        }

        [Test]
        [Category("LocalCollisionIntegration")]
        public void Local_Any3_Omega_Quasar_receive_distinct_cached_identities()
        {
            string any3 = Environment.GetEnvironmentVariable("MANYRADIANCES_ANY3_DLL");
            string omega = Environment.GetEnvironmentVariable("MANYRADIANCES_OMEGA_DLL");
            string quasar = Environment.GetEnvironmentVariable("MANYRADIANCES_QUASAR_DLL");
            if (new[] { any3, omega, quasar }.Any(path => string.IsNullOrWhiteSpace(path) || !File.Exists(path)))
                Assert.Ignore("Set MANYRADIANCES_ANY3_DLL, MANYRADIANCES_OMEGA_DLL and MANYRADIANCES_QUASAR_DLL");

            string repository = RepositoryRoot();
            Dictionary<string, string> binaries = new Dictionary<string, string>
            {
                ["any-radiance-3"] = any3,
                ["omega-radiance"] = omega,
                ["quasar-radiance"] = quasar
            };
            foreach (KeyValuePair<string, string> pair in binaries)
            {
                string manifestPath = Path.Combine(repository, "Examples", "Modern", pair.Key, "module.json");
                ModuleManifest manifest = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(manifestPath));
                string targetDirectory = Path.Combine(_root, "Modules", manifest.Id);
                Directory.CreateDirectory(targetDirectory);
                File.Copy(pair.Value, Path.Combine(targetDirectory, manifest.AssemblyFile));
                File.Copy(manifestPath, Path.Combine(targetDirectory, "module.json"));
            }
            ModuleCatalog catalog = Scan();
            ModuleDescriptor[] modules =
                { catalog.Find("any-radiance-3"), catalog.Find("omega-radiance"), catalog.Find("quasar-radiance") };
            Assert.That(modules.All(module => module.IsUsable), Is.True,
                string.Join("; ", modules.SelectMany(module => module.Validation.Issues).Select(issue => issue.ToString())));
            Assert.That(modules.Select(module => module.Metadata.OriginalName).Distinct(), Is.EqualTo(new[] { "AnyRadiance" }));

            AssemblyNormalizer normalizer = new AssemblyNormalizer(Path.Combine(_root, "CollisionCache"), _log);
            string[] names = modules.Select(module =>
            {
                string path = normalizer.Normalize(module);
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path))
                {
                    if (module.Id == "any-radiance-3" || module.Id == "quasar-radiance")
                    {
                        string[] proxyMethods = assembly.MainModule.Types.SelectMany(Flatten)
                            .SelectMany(type => type.Methods).Where(method => method.HasBody)
                            .SelectMany(method => method.Body.Instructions)
                            .Select(instruction => instruction.Operand as MethodReference)
                            .Where(method => method?.DeclaringType.FullName ==
                                             "ManyRadiances.Runtime.PlayerDataMutationTrackerProxy")
                            .Select(method => method.Name).Distinct().ToArray();
                        Assert.That(proxyMethods, Does.Contain("SetInvincibility"), module.Id);
                        Assert.That(proxyMethods, Does.Contain("SetHazardRespawn"), module.Id);
                        string[] guardMethods = assembly.MainModule.Types.SelectMany(Flatten)
                            .SelectMany(type => type.Methods).Where(method => method.HasBody)
                            .SelectMany(method => method.Body.Instructions)
                            .Select(instruction => instruction.Operand as MethodReference)
                            .Where(method => method?.DeclaringType.FullName ==
                                             "ManyRadiances.Runtime.ExternalMutationGuardProxy")
                            .Select(method => method.Name).Distinct().ToArray();
                        Assert.That(guardMethods, Does.Contain("Destroy"), module.Id);
                        Assert.That(guardMethods, Does.Contain("SendEvent"), module.Id);
                    }
                    return assembly.Name.Name;
                }
            }).ToArray();
            Assert.That(names.Distinct().Count(), Is.EqualTo(3));
        }

        [Test]
        [Category("LocalLegacyManifests")]
        public void Checked_in_legacy_manifests_match_local_binaries_and_normalize()
        {
            string binaryRoot = Environment.GetEnvironmentVariable("MANYRADIANCES_LEGACY_ROOT");
            if (string.IsNullOrWhiteSpace(binaryRoot) || !Directory.Exists(binaryRoot))
                Assert.Ignore("Set MANYRADIANCES_LEGACY_ROOT to the directory containing legacy binaries");

            string repository = RepositoryRoot();
            string[] exampleRoots =
            {
                Path.Combine(repository, "Examples", "LegacyLocal"),
                Path.Combine(repository, "Examples", "Modules")
            };
            foreach (string manifestPath in exampleRoots.SelectMany(root =>
                         Directory.GetFiles(root, "module.json", SearchOption.AllDirectories)))
            {
                ModuleManifest manifest = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(manifestPath));
                string[] candidates = Directory.GetFiles(binaryRoot, manifest.AssemblyFile, SearchOption.AllDirectories);
                Assert.That(candidates, Is.Not.Empty, $"Local binary missing for {manifest.Id}: {manifest.AssemblyFile}");
                string binary = candidates.FirstOrDefault(path => Sha256(path) == manifest.Sha256) ?? candidates[0];
                string targetDirectory = Path.Combine(_root, "Modules", manifest.Id);
                Directory.CreateDirectory(targetDirectory);
                File.Copy(binary, Path.Combine(targetDirectory, manifest.AssemblyFile));
                File.Copy(manifestPath, Path.Combine(targetDirectory, "module.json"));
            }

            ModuleCatalog catalog = Scan();
            Assert.That(catalog.Modules.All(module => module.IsUsable), Is.True,
                string.Join("; ", catalog.Modules.SelectMany(module => module.Validation.Issues).Select(issue => issue.ToString())));
            AssemblyNormalizer normalizer = new AssemblyNormalizer(Path.Combine(_root, "LegacyCache"), _log);
            Dictionary<string, string> normalizedNames = new Dictionary<string, string>();
            foreach (ModuleDescriptor module in catalog.Modules)
            {
                string normalized = normalizer.Normalize(module);
                Assert.That(File.Exists(normalized), Is.True, module.Id);
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
                    normalizedNames[module.Id] = assembly.Name.Name;
            }
            ModuleDescriptor sin = catalog.Find("laser-hudiance-sin");
            ModuleDescriptor nightclub = catalog.Find("nightclub-radiance");
            Assert.That(sin.Metadata.OriginalName, Is.EqualTo(nightclub.Metadata.OriginalName));
            Assert.That(normalizedNames[sin.Id], Is.Not.EqualTo(normalizedNames[nightclub.Id]));
            ConflictResolution conflict = new ConflictResolver(catalog).Resolve(new LoadoutProfile
            {
                Id = "laser-conflict",
                Name = "laser-conflict",
                MutatorIds = new List<string> { sin.Id, nightclub.Id }
            });
            Assert.That(conflict.IsValid, Is.False);
        }

        [Test]
        [Category("LocalModernManifests")]
        public void Checked_in_modern_manifests_match_downloaded_binaries_and_normalize()
        {
            string binaryRoot = Environment.GetEnvironmentVariable("MANYRADIANCES_MODERN_ROOT");
            if (string.IsNullOrWhiteSpace(binaryRoot) || !Directory.Exists(binaryRoot))
                Assert.Ignore("Set MANYRADIANCES_MODERN_ROOT to the extracted modern module directory");

            string manifestRoot = Path.Combine(RepositoryRoot(), "Examples", "Modern");
            foreach (string manifestPath in Directory.GetFiles(manifestRoot, "module.json", SearchOption.AllDirectories))
            {
                ModuleManifest manifest = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(manifestPath));
                string[] candidates = Directory.GetFiles(binaryRoot, manifest.AssemblyFile, SearchOption.AllDirectories);
                Assert.That(candidates, Is.Not.Empty, $"Downloaded binary missing for {manifest.Id}: {manifest.AssemblyFile}");
                string binary = candidates.FirstOrDefault(path => Sha256(path) == manifest.Sha256) ?? candidates[0];
                string targetDirectory = Path.Combine(_root, "Modules", manifest.Id);
                Directory.CreateDirectory(targetDirectory);
                File.Copy(binary, Path.Combine(targetDirectory, manifest.AssemblyFile));
                File.Copy(manifestPath, Path.Combine(targetDirectory, "module.json"));
            }

            ModuleCatalog catalog = Scan();
            Assert.That(catalog.Modules.All(module => module.IsUsable), Is.True,
                string.Join("; ", catalog.Modules.SelectMany(module => module.Validation.Issues).Select(issue => issue.ToString())));
            AssemblyNormalizer normalizer = new AssemblyNormalizer(Path.Combine(_root, "ModernCache"), _log);
            foreach (ModuleDescriptor module in catalog.Modules.Where(module => module.Metadata?.IsStrongNamed != true))
            {
                string normalized = normalizer.Normalize(module);
                Assert.That(File.Exists(normalized), Is.True, module.Id);
                if (module.Id == "purity-radiance")
                {
                    using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
                    {
                        string[] resources = assembly.MainModule.Resources.Select(value => value.Name).ToArray();
                        Assert.That(resources, Has.Length.EqualTo(13));
                        Assert.That(resources, Does.Contain("PURITY.Resources.Halo0.png"));
                        Assert.That(resources, Does.Contain("PURITY.Resources.Halo1.png"));
                        Assert.That(resources, Does.Contain("PURITY.Resources.bgm1.wav"));
                        Assert.That(resources, Does.Contain("PURITY.Resources.bgm2.wav"));
                        AssertRotaelisArenaRewrite(assembly, "PURITY.PURITY/ChangeColor");
                    }
                }
                if (module.Id == "sunset-radiance")
                {
                    using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
                    {
                        Assert.That(assembly.MainModule.Resources, Is.Empty);
                        AssertRotaelisArenaRewrite(assembly,
                            "SETTINGSUN_RADIANCE.SUNSET_RADIANCE/ChangeColor");
                    }
                }
                if (module.Id != "aura-radiance") continue;
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(normalized))
                {
                    string[] proxyMethods = assembly.MainModule.Types.SelectMany(Flatten)
                        .SelectMany(type => type.Methods).Where(method => method.HasBody)
                        .SelectMany(method => method.Body.Instructions)
                        .Select(instruction => instruction.Operand as MethodReference)
                        .Where(method => method?.DeclaringType.FullName ==
                                         "ManyRadiances.Runtime.RigidbodyMutationTrackerProxy")
                        .Select(method => method.Name).Distinct().ToArray();
                    Assert.That(proxyMethods, Does.Contain("SetGravityScale"), module.Id);
                    Assert.That(proxyMethods, Does.Contain("SetVelocity"), module.Id);
                }
            }
        }

        [Test]
        [Category("LocalModernManifests")]
        public void Exact_legacy_any3_quasar_and_aura_manifests_auto_upgrade_to_usable()
        {
            string binaryRoot = Environment.GetEnvironmentVariable("MANYRADIANCES_MODERN_ROOT");
            if (string.IsNullOrWhiteSpace(binaryRoot) || !Directory.Exists(binaryRoot))
                Assert.Ignore("Set MANYRADIANCES_MODERN_ROOT to the extracted modern module directory");

            string manifestRoot = Path.Combine(RepositoryRoot(), "Examples", "Modern");
            foreach (string id in new[] { "any-radiance-3", "quasar-radiance", "aura-radiance" })
            {
                string manifestPath = Path.Combine(manifestRoot, id, "module.json");
                ModuleManifest manifest = JsonConvert.DeserializeObject<ModuleManifest>(File.ReadAllText(manifestPath));
                string source = Directory.GetFiles(binaryRoot, manifest.AssemblyFile, SearchOption.AllDirectories)
                    .First(path => Sha256(path) == manifest.Sha256);
                string targetDirectory = Path.Combine(_root, "Modules", id);
                Directory.CreateDirectory(targetDirectory);
                File.Copy(source, Path.Combine(targetDirectory, manifest.AssemblyFile));
                if (id == "aura-radiance")
                    manifest.Cleanup.RemoveComponentTypes.Remove("AuraInfiniteDash");
                else
                {
                    manifest.Adapter = "legacyShim";
                    manifest.SupportLevelName = "RestartRequired";
                    manifest.Capabilities.MutatesHeroFsm = false;
                    manifest.Cleanup = new ModuleCleanupManifest();
                }
                RewriteManifest(id, manifest);
            }

            ModuleCatalog catalog = Scan();
            Assert.That(catalog.Modules.All(module => module.IsUsable), Is.True,
                string.Join("; ", catalog.Modules.SelectMany(module => module.Validation.Issues)));
            Assert.That(catalog.Find("any-radiance-3").Manifest.Adapter, Is.EqualTo("any3Restricted"));
            Assert.That(catalog.Find("quasar-radiance").Manifest.Adapter, Is.EqualTo("any3Restricted"));
            Assert.That(catalog.Find("aura-radiance").Manifest.Cleanup.RemoveComponentTypes,
                Does.Contain("AuraInfiniteDash"));
        }

        [Test]
        public void ConflictResolver_enforces_replacement_limit_and_default_incompatibility()
        {
            CreateModule("replacement-a", "fullReplacement");
            CreateModule("replacement-b", "fullReplacement");
            CreateModule("attack-addon", "addon", loadPhase: "AttackAddon");
            ModuleCatalog catalog = Scan();
            ConflictResolver resolver = new ConflictResolver(catalog);

            ConflictResolution twoBases = resolver.Resolve(new LoadoutProfile
            {
                Id = "invalid-two-bases",
                Name = "invalid",
                BaseModuleId = "replacement-a",
                MutatorIds = new List<string> { "replacement-b" }
            });
            Assert.That(twoBases.IsValid, Is.False);

            ConflictResolution implicitStack = resolver.Resolve(new LoadoutProfile
            {
                Id = "implicit-stack",
                Name = "invalid",
                BaseModuleId = "replacement-a",
                AddonIds = new List<string> { "attack-addon" }
            });
            Assert.That(implicitStack.IsValid, Is.False);
            Assert.That(implicitStack.Errors.Any(error => error.Contains("unless compatibility is declared")), Is.True);
        }

        [Test]
        public void ConflictResolver_orders_explicitly_compatible_phases()
        {
            ModuleManifest basis = CreateModule("compatible-base", "fullReplacement");
            basis.CompatibleWith.Add("compatible-addon");
            RewriteManifest("compatible-base", basis);
            CreateModule("compatible-addon", "addon", loadPhase: "VisualAddon");
            ConflictResolver resolver = new ConflictResolver(Scan());

            ConflictResolution resolution = resolver.Resolve(new LoadoutProfile
            {
                Id = "compatible",
                Name = "compatible",
                BaseModuleId = "compatible-base",
                AddonIds = new List<string> { "compatible-addon" }
            });

            Assert.That(resolution.IsValid, Is.True, string.Join("; ", resolution.Errors));
            Assert.That(resolution.OrderedModules.Select(module => module.Id),
                Is.EqualTo(new[] { "compatible-base", "compatible-addon" }));
        }

        [Test]
        public void Restart_required_module_is_skipped_by_hot_switch_resolution()
        {
            ModuleManifest manifest = CreateModule("restart-only", "fullReplacement");
            manifest.SupportLevelName = "RestartRequired";
            RewriteManifest("restart-only", manifest);

            ConflictResolution resolution = new ConflictResolver(Scan()).Resolve(new LoadoutProfile
            {
                Id = "restart-profile",
                Name = "restart-profile",
                BaseModuleId = "restart-only"
            });

            Assert.That(resolution.IsValid, Is.True);
            Assert.That(resolution.OrderedModules, Is.Empty);
            Assert.That(resolution.Warnings.Any(value => value.Contains("requires a game restart")), Is.True);
        }

        [Test]
        public void Catalog_normalization_removes_restart_only_and_routes_addon_slot()
        {
            ModuleManifest restart = CreateModule("restart-only", "fullReplacement");
            restart.SupportLevelName = "RestartRequired";
            RewriteManifest("restart-only", restart);
            CreateModule("misfiled-addon", "addon", loadPhase: "AttackAddon");
            ModuleCatalog catalog = Scan();
            Settings settings = new Settings
            {
                schemaVersion = 2,
                loadouts = new List<LoadoutProfile>
                {
                    new LoadoutProfile
                    {
                        Id = "profile",
                        Name = "profile",
                        MutatorIds = new List<string> { "restart-only", "misfiled-addon" }
                    }
                },
                currentLoadoutId = "profile",
                pendingLoadoutId = "profile"
            };
            LoadoutManager manager = new LoadoutManager(settings, _log);

            manager.NormalizeAgainstCatalog(catalog);

            Assert.That(manager.Pending.Contains("restart-only"), Is.False);
            Assert.That(manager.Pending.AddonIds, Does.Contain("misfiled-addon"));
            Assert.That(manager.Pending.MutatorIds, Does.Not.Contain("misfiled-addon"));
            Assert.That(settings.schemaVersion, Is.EqualTo(4));
        }

        [Test]
        public void Module_modes_persist_per_loadout_and_disable_clears_selection()
        {
            ModuleManifest manifest = CreateModule("mode-base", "fullReplacement");
            manifest.Modes = new List<ModuleMode>
            {
                new ModuleMode { Id = "normal", DisplayName = "Normal", DisplayNameZh = "普通" },
                new ModuleMode { Id = "hard", DisplayName = "Hard", DisplayNameZh = "困难" }
            };
            RewriteManifest(manifest.Id, manifest);
            ModuleCatalog catalog = Scan();
            Settings settings = new Settings
            {
                loadouts = new List<LoadoutProfile> { new LoadoutProfile { Id = "profile", Name = "profile" } },
                currentLoadoutId = "profile",
                pendingLoadoutId = "profile"
            };
            LoadoutManager manager = new LoadoutManager(settings, _log);
            ModuleDescriptor module = catalog.Find("mode-base");

            manager.SetModuleMode(module, "hard");
            LoadoutProfile copy = manager.Pending.Clone();

            Assert.That(manager.Pending.BaseModuleId, Is.EqualTo("mode-base"));
            Assert.That(manager.Pending.GetMode("mode-base"), Is.EqualTo("hard"));
            Assert.That(copy.GetMode("mode-base"), Is.EqualTo("hard"));
            manager.SetModuleEnabled(module, false);
            Assert.That(manager.Pending.GetMode("mode-base"), Is.Null);
        }

        [Test]
        public void Selecting_another_mode_base_removes_the_previous_mode_key()
        {
            ModuleManifest firstManifest = CreateModule("mode-first", "fullReplacement");
            ModuleManifest secondManifest = CreateModule("mode-second", "fullReplacement");
            foreach (ModuleManifest manifest in new[] { firstManifest, secondManifest })
            {
                manifest.Modes = new List<ModuleMode>
                {
                    new ModuleMode { Id = "normal", DisplayName = "Normal" },
                    new ModuleMode { Id = "hard", DisplayName = "Hard" }
                };
                RewriteManifest(manifest.Id, manifest);
            }
            ModuleCatalog catalog = Scan();
            Settings settings = new Settings
            {
                loadouts = new List<LoadoutProfile> { new LoadoutProfile { Id = "profile", Name = "profile" } },
                currentLoadoutId = "profile", pendingLoadoutId = "profile"
            };
            LoadoutManager manager = new LoadoutManager(settings, _log);
            manager.SetModuleMode(catalog.Find("mode-first"), "hard");
            manager.SetModuleMode(catalog.Find("mode-second"), "normal");

            Assert.That(manager.Pending.BaseModuleId, Is.EqualTo("mode-second"));
            Assert.That(manager.Pending.GetMode("mode-first"), Is.Null);
            Assert.That(manager.Pending.GetMode("mode-second"), Is.EqualTo("normal"));
        }

        [Test]
        public void Selecting_full_replacement_removes_implicitly_incompatible_modules()
        {
            CreateModule("replacement", "fullReplacement");
            CreateModule("old-mutator", "legacyMutator");
            ModuleCatalog catalog = Scan();
            Settings settings = new Settings
            {
                loadouts = new List<LoadoutProfile>
                {
                    new LoadoutProfile
                    {
                        Id = "profile", Name = "profile",
                        MutatorIds = new List<string> { "old-mutator" }
                    }
                },
                currentLoadoutId = "profile",
                pendingLoadoutId = "profile"
            };
            LoadoutManager manager = new LoadoutManager(settings, _log);
            ModuleDescriptor replacement = catalog.Find("replacement");
            manager.SetModuleEnabled(replacement, true);

            IReadOnlyList<string> removed = manager.RemoveModulesIncompatibleWithBase(replacement, catalog);

            Assert.That(removed, Does.Contain("old-mutator"));
            Assert.That(manager.Pending.BaseModuleId, Is.EqualTo("replacement"));
            Assert.That(new ConflictResolver(catalog).Resolve(manager.Pending).IsValid, Is.True);
        }

        [Test]
        public void Missing_base_falls_back_to_vanilla_without_invalidating_loadout()
        {
            ConflictResolution resolution = new ConflictResolver(Scan()).Resolve(new LoadoutProfile
            {
                Id = "missing",
                Name = "missing",
                BaseModuleId = "not-installed"
            });
            Assert.That(resolution.IsValid, Is.True);
            Assert.That(resolution.OrderedModules, Is.Empty);
            Assert.That(resolution.Warnings, Is.Not.Empty);
        }

        [Test]
        public void Dirty_state_is_terminal()
        {
            CreateModule("state-module", "legacyMutator");
            ModuleDescriptor descriptor = Scan().Find("state-module");
            ModuleLog moduleLog = _log.ForModule(descriptor.Id);
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Prepared, moduleLog);
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.PendingActivation, moduleLog);
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Active, moduleLog);
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Dirty, moduleLog);

            Assert.Throws<InvalidOperationException>(() =>
                ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.LoadedInactive, moduleLog));
        }

        [Test]
        public void Legacy_settings_migrate_once_to_named_loadout()
        {
            Settings settings = new Settings { any1 = true, IronHead = true, Atomic = 2 };
            SettingsMigrator.MigrateLegacy(settings, _log);
            SettingsMigrator.MigrateLegacy(settings, _log);

            Assert.That(settings.loadouts, Has.Count.EqualTo(1));
            Assert.That(settings.loadouts[0].Name, Is.EqualTo("Migrated Legacy"));
            Assert.That(settings.loadouts[0].MutatorIds, Does.Contain(BuiltInLegacyAdapter.Any1Id));
            Assert.That(settings.loadouts[0].MutatorIds, Does.Contain(BuiltInLegacyAdapter.IronHeadId));
            Assert.That(settings.loadouts[0].MutatorIds, Does.Contain(BuiltInLegacyAdapter.AtomicId));
        }

        private ModuleCatalog Scan()
        {
            ModuleCatalog catalog = new ModuleCatalog(Path.Combine(_root, "Modules"), _log);
            catalog.Scan();
            return catalog;
        }

        private ModuleManifest CreateModule(string id, string role, string loadPhase = null)
        {
            string directory = Path.Combine(_root, "Modules", id);
            Directory.CreateDirectory(directory);
            string target = Path.Combine(directory, "Fixture.dll");
            File.Copy(_fixtureAssembly, target);
            ModuleManifest manifest = new ModuleManifest
            {
                SchemaVersion = 1,
                Id = id,
                DisplayName = id,
                Version = "1.2.3.4",
                AssemblyFile = "Fixture.dll",
                EntryType = "ManyRadiances.TestFixture.FixtureMod",
                Sha256 = Sha256(target),
                RoleName = role,
                Adapter = "nativeToggle",
                Lifecycle = "sceneBoundary",
                ActivationBoundary = SwitchCoordinator.RadianceScene,
                SupportLevelName = "Experimental",
                LoadPhaseName = loadPhase,
                ExclusiveGroups = new List<string>
                {
                    role == "fullReplacement" ? "absrad.fullReplacement" :
                    role == "addon" ? "absrad.addon" : "absrad.legacyMutator"
                },
                Capabilities = new ModuleCapabilities { NativeUnload = true, SupportsStacking = role != "fullReplacement" }
            };
            RewriteManifest(id, manifest);
            return manifest;
        }

        private void RewriteManifest(string id, ModuleManifest manifest)
        {
            string path = Path.Combine(_root, "Modules", id, "module.json");
            File.WriteAllText(path, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private void CreateExternalModule(
            string id,
            string source,
            string entryType,
            string version,
            string role,
            string adapter)
        {
            string directory = Path.Combine(_root, "Modules", id);
            Directory.CreateDirectory(directory);
            string fileName = Path.GetFileName(source);
            string target = Path.Combine(directory, fileName);
            File.Copy(source, target);
            ModuleManifest manifest = new ModuleManifest
            {
                SchemaVersion = 1,
                Id = id,
                DisplayName = id,
                Version = version,
                AssemblyFile = fileName,
                EntryType = entryType,
                Sha256 = Sha256(target),
                RoleName = role,
                Adapter = adapter,
                Lifecycle = "sceneBoundary",
                ActivationBoundary = SwitchCoordinator.RadianceScene,
                SupportLevelName = "Experimental",
                LoadPhaseName = role == "addon" ? "AttackAddon" : "LegacyMutator",
                ExclusiveGroups = new List<string> { role == "addon" ? "absrad.addon" : "absrad.legacyMutator" },
                Capabilities = new ModuleCapabilities { NativeUnload = true, SupportsStacking = true }
            };
            RewriteManifest(id, manifest);
        }

        private static string Sha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static int Count(string text, string value)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        private static void AssertRotaelisArenaRewrite(AssemblyDefinition assembly, string typeName)
        {
            TypeDefinition type = assembly.MainModule.Types.SelectMany(Flatten)
                .Single(value => value.FullName == typeName);
            foreach (string methodName in new[] { "ChangeStart", "FixedUpdate" })
            {
                MethodDefinition method = type.Methods.Single(value => value.Name == methodName);
                MethodReference proxy = method.Body.Instructions
                    .Select(instruction => instruction.Operand as MethodReference)
                    .Single(value => value != null);
                Assert.That(proxy.DeclaringType.FullName,
                    Is.EqualTo("ManyRadiances.Runtime.RotaelisArenaCompatibilityProxy"));
                Assert.That(proxy.Name, Is.EqualTo(methodName));
            }
            TypeDefinition away = assembly.MainModule.Types.SelectMany(Flatten)
                .Single(value => value.FullName == typeName.Replace("/ChangeColor", "/Away"));
            MethodReference zoomProxy = away.Methods.Single(value => value.Name == "FixedUpdate")
                .Body.Instructions.Select(instruction => instruction.Operand as MethodReference)
                .Single(value => value != null);
            Assert.That(zoomProxy.DeclaringType.FullName,
                Is.EqualTo("ManyRadiances.Runtime.RotaelisArenaCompatibilityProxy"));
            Assert.That(zoomProxy.Name, Is.EqualTo("AwayFixedUpdate"));
        }

        private static string RepositoryRoot() => Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory, "..", "..", "..", ".."));

        private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type)
        {
            yield return type;
            foreach (TypeDefinition nested in type.NestedTypes)
            foreach (TypeDefinition descendant in Flatten(nested))
                yield return descendant;
        }
    }
}
