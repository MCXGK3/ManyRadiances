using Mono.Cecil;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace ManyRadiances.Runtime
{
    public sealed class ModuleCatalog
    {
        private const int CurrentSchemaVersion = 1;
        private const long MaxManifestBytes = 1024 * 1024;
        private static readonly Regex IdPattern =
            new Regex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);
        private static readonly Regex ShaPattern =
            new Regex("^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant);

        private readonly RuntimeLog _log;
        private readonly string _modulesRoot;
        private readonly List<ModuleDescriptor> _modules = new List<ModuleDescriptor>();

        public ModuleCatalog(string modulesRoot, RuntimeLog log)
        {
            _modulesRoot = Path.GetFullPath(modulesRoot ?? throw new ArgumentNullException(nameof(modulesRoot)));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public string ModulesRoot => _modulesRoot;
        public IReadOnlyList<ModuleDescriptor> Modules => _modules;

        public void Scan(IEnumerable<ModuleDescriptor> builtInModules = null)
        {
            _modules.Clear();
            Directory.CreateDirectory(_modulesRoot);
            _log.Info($"Scanning module manifests in {_modulesRoot}");

            foreach (string directory in Directory.GetDirectories(_modulesRoot).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                string manifestPath = Path.Combine(directory, "module.json");
                if (!File.Exists(manifestPath))
                {
                    _log.Warn($"Ignoring module directory without module.json: {directory}");
                    continue;
                }

                _modules.Add(ReadDescriptor(directory, manifestPath));
            }

            HashSet<string> externalIds = new HashSet<string>(
                _modules.Where(module => module.Manifest != null).Select(module => module.Id),
                StringComparer.OrdinalIgnoreCase);

            if (builtInModules != null)
            {
                foreach (ModuleDescriptor builtIn in builtInModules)
                {
                    if (!externalIds.Contains(builtIn.Id))
                    {
                        _modules.Add(builtIn);
                    }
                }
            }

            RejectDuplicateIds();
            int valid = _modules.Count(module => module.IsUsable);
            _log.Info($"Catalog ready: {_modules.Count} discovered, {valid} usable, {_modules.Count - valid} invalid");
        }

        public ModuleDescriptor Find(string id) =>
            _modules.FirstOrDefault(module => string.Equals(module.Id, id, StringComparison.OrdinalIgnoreCase));

        public void ValidateRuntimeDependencies(DependencyResolver resolver)
        {
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            foreach (ModuleDescriptor descriptor in _modules.Where(module => module.IsUsable).ToArray())
            {
                ModuleValidationResult runtimeValidation = resolver.Validate(descriptor);
                descriptor.Validation.Merge(runtimeValidation);
                if (runtimeValidation.IsValid)
                {
                    _log.ForModule(descriptor.Id).Info(
                        $"Runtime dependency validation passed; requires=[{string.Join(",", descriptor.Manifest.RequiresMods)}]");
                    continue;
                }
                descriptor.State = ModuleRuntimeState.Invalid;
                foreach (ValidationIssue issue in runtimeValidation.Issues)
                    if (issue.Severity == ValidationSeverity.Error)
                        _log.ForModule(descriptor.Id).Error(issue.ToString());
                    else
                        _log.ForModule(descriptor.Id).Warn(issue.ToString());
            }
        }

        private ModuleDescriptor ReadDescriptor(string directory, string manifestPath)
        {
            ModuleDescriptor descriptor = new ModuleDescriptor
            {
                ModuleDirectory = directory,
                ManifestPath = manifestPath
            };

            try
            {
                FileInfo info = new FileInfo(manifestPath);
                if (info.Length > MaxManifestBytes)
                {
                    throw new InvalidDataException($"Manifest exceeds {MaxManifestBytes} bytes");
                }

                JsonSerializerSettings jsonSettings = new JsonSerializerSettings
                {
                    MissingMemberHandling = MissingMemberHandling.Error,
                    TypeNameHandling = TypeNameHandling.None,
                    MaxDepth = 64
                };
                using (StringReader stringReader = new StringReader(File.ReadAllText(manifestPath)))
                using (JsonTextReader jsonReader = new JsonTextReader(stringReader)
                {
                    MaxDepth = 64,
                    DateParseHandling = DateParseHandling.None
                })
                {
                    JObject json = JObject.Load(jsonReader, new JsonLoadSettings
                    {
                        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                        CommentHandling = CommentHandling.Ignore,
                        LineInfoHandling = LineInfoHandling.Load
                    });
                    descriptor.Manifest = json.ToObject<ModuleManifest>(JsonSerializer.Create(jsonSettings));
                }
                KnownManifestUpgrade.Apply(descriptor.Manifest,
                    _log.ForModule(descriptor.Manifest?.Id ?? Path.GetFileName(directory)));
                ValidateManifest(descriptor);
                if (descriptor.Validation.IsValid)
                {
                    ReadAssemblyMetadata(descriptor);
                }
            }
            catch (Exception exception)
            {
                descriptor.Validation.AddError("manifest.read", exception.Message);
                descriptor.LastError = exception.ToString();
            }

            descriptor.State = !descriptor.Validation.IsValid
                ? ModuleRuntimeState.Invalid
                : descriptor.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired
                    ? ModuleRuntimeState.RestartRequired
                    : ModuleRuntimeState.Discovered;
            LogDescriptor(descriptor);
            return descriptor;
        }

        private static void ValidateManifest(ModuleDescriptor descriptor)
        {
            ModuleManifest manifest = descriptor.Manifest;
            if (manifest == null)
            {
                descriptor.Validation.AddError("manifest.null", "module.json deserialized to null");
                return;
            }
            NormalizeContainers(manifest, descriptor.Validation);

            if (manifest.SchemaVersion != CurrentSchemaVersion)
                descriptor.Validation.AddError("schema.unsupported", $"Expected schemaVersion {CurrentSchemaVersion}, got {manifest.SchemaVersion}");
            if (!IdPattern.IsMatch(manifest.Id ?? string.Empty))
                descriptor.Validation.AddError("id.invalid", "id must match ^[a-z0-9][a-z0-9._-]{0,63}$");
            if (string.IsNullOrWhiteSpace(manifest.DisplayName))
                descriptor.Validation.AddError("displayName.missing", "displayName is required");
            else if (manifest.DisplayName.Length > 128)
                descriptor.Validation.AddError("displayName.long", "displayName cannot exceed 128 characters");
            if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Version.Length > 64)
                descriptor.Validation.AddError("version.invalid", "version must be a non-empty string of at most 64 characters");
            if (!ShaPattern.IsMatch(manifest.Sha256 ?? string.Empty))
                descriptor.Validation.AddError("sha256.invalid", "sha256 must contain exactly 64 hexadecimal characters");
            if (!PathPolicy.IsDirectFileName(manifest.AssemblyFile) ||
                !string.Equals(Path.GetExtension(manifest.AssemblyFile), ".dll", StringComparison.OrdinalIgnoreCase))
                descriptor.Validation.AddError("assemblyFile.invalid", "assemblyFile must be a direct DLL file name");
            if (string.IsNullOrWhiteSpace(manifest.EntryType))
                descriptor.Validation.AddError("entryType.missing", "entryType is required");
            else if (manifest.EntryType.Contains(",") || manifest.EntryType.Contains("/") || manifest.EntryType.Contains("\\"))
                descriptor.Validation.AddError("entryType.invalid", "entryType must be a full CLR type name without assembly qualification");
            if (!ModuleManifest.TryParseRole(manifest.RoleName, out _))
                descriptor.Validation.AddError("role.invalid", $"Unknown role '{manifest.RoleName}'");
            if (!ModuleManifest.TryParseSupportLevel(manifest.SupportLevelName, out _))
                descriptor.Validation.AddError("support.invalid", $"Unknown supportLevel '{manifest.SupportLevelName}'");
            if (!ModuleManifest.TryParseLoadPhase(manifest.LoadPhaseName, manifest.Role, out _))
                descriptor.Validation.AddError("loadPhase.invalid", $"Unknown loadPhase '{manifest.LoadPhaseName}'");
            if (!AdapterRegistry.IsKnownId(manifest.Adapter))
                descriptor.Validation.AddError("adapter.untrusted", $"Adapter '{manifest.Adapter}' is not built into ManyRadiances");
            if (!string.Equals(manifest.Lifecycle, "sceneBoundary", StringComparison.OrdinalIgnoreCase))
                descriptor.Validation.AddError("lifecycle.unsupported", "Only sceneBoundary lifecycle is supported in schema v1");
            if (!string.Equals(manifest.ActivationBoundary, SwitchCoordinator.RadianceScene, StringComparison.Ordinal))
                descriptor.Validation.AddError("boundary.unsupported", "Only GG_Radiance activationBoundary is supported in v1");
            if (!string.IsNullOrWhiteSpace(manifest.SettingsFile) &&
                (!PathPolicy.IsDirectFileName(manifest.SettingsFile) ||
                 !string.Equals(Path.GetExtension(manifest.SettingsFile), ".json", StringComparison.OrdinalIgnoreCase)))
                descriptor.Validation.AddError("settingsFile.invalid", "settingsFile must be a direct JSON file name");
            if (manifest.Capabilities?.HasPreloadSceneHooks == true &&
                string.Equals(manifest.Adapter, "nativeToggle", StringComparison.OrdinalIgnoreCase))
                descriptor.Validation.AddError("preloadSceneHooks.adapter", "PreloadSceneHooks require a dedicated adapter");
            if (string.Equals(manifest.Adapter, "uradiance", StringComparison.OrdinalIgnoreCase))
            {
                bool hasSlash = manifest.Preloads?.Any(preload => preload.Scene == "GG_Hollow_Knight" &&
                                                                     preload.ObjectName == "Battle Scene/HK Prime/Slashes") == true;
                bool resetsSlash = manifest.Cleanup?.ResetStaticFields?.Contains("Uradiance.Uradiance::slash_go") == true;
                if (!hasSlash || manifest.Capabilities?.NeedsCachedPreloadsOnReactivate != true ||
                    manifest.Capabilities?.UsesDdol != true || !resetsSlash)
                    descriptor.Validation.AddError("adapter.uradianceConfig",
                        "uradiance needs slash preload reuse, DDOL tracking and slash_go restoration");
            }
            if (string.Equals(manifest.Adapter, "auraRadiance", StringComparison.OrdinalIgnoreCase))
            {
                bool ownsController = manifest.Cleanup?.DestroyDdolSelectors?.Contains("AuraSceneController") == true;
                bool removesInfiniteDash = manifest.Cleanup?.RemoveComponentTypes?.Contains("AuraInfiniteDash") == true;
                bool restoresCamera = manifest.Cleanup?.RestoreInstanceFields?
                    .Contains("GameCameras::tk2dCam.ZoomFactor") == true;
                string[] textureFields =
                {
                    "AuraRadiance::Halo0Texture", "AuraRadiance::Halo1Texture", "AuraRadiance::Halo2Texture"
                };
                bool restoresTextures = textureFields.All(field =>
                    manifest.Cleanup?.ResetStaticFields?.Contains(field) == true);
                if (manifest.Capabilities?.UsesDdol != true || !ownsController || !removesInfiniteDash ||
                    !restoresCamera || !restoresTextures)
                    descriptor.Validation.AddError("adapter.auraRadianceConfig",
                        "auraRadiance needs controller ownership, AuraInfiniteDash cleanup, camera snapshot and all halo texture resets");
            }
            if (string.Equals(manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase))
                descriptor.Validation.Merge(AnyRadiance3Adapter.ValidateManifestBinding(manifest));

            ValidateCollections(descriptor);
            ResolveAssemblyPath(descriptor);
        }

        private static void ValidateCollections(ModuleDescriptor descriptor)
        {
            ModuleManifest manifest = descriptor.Manifest;
            IEnumerable<string> ids = (manifest.ConflictsWith ?? new List<string>())
                .Concat(manifest.CompatibleWith ?? new List<string>())
                .Concat(manifest.LoadAfter ?? new List<string>());
            foreach (string id in ids.Where(id => !IdPattern.IsMatch(id ?? string.Empty)))
                descriptor.Validation.AddError("reference.invalid", $"Invalid referenced module id '{id}'");
            if (ids.Any(id => string.Equals(id, manifest.Id, StringComparison.OrdinalIgnoreCase)))
                descriptor.Validation.AddError("reference.self", "A module cannot conflict, load after, or declare compatibility with itself");
            foreach (string group in manifest.ExclusiveGroups.Where(string.IsNullOrWhiteSpace))
                descriptor.Validation.AddError("group.invalid", "exclusiveGroups cannot contain empty names");
            foreach (string dependency in manifest.RequiresMods.Where(string.IsNullOrWhiteSpace))
                descriptor.Validation.AddError("dependency.invalid", "requiresMods cannot contain empty names");
            foreach (ModulePreload preload in manifest.Preloads ?? new List<ModulePreload>())
                if (preload == null || string.IsNullOrWhiteSpace(preload.Scene) || string.IsNullOrWhiteSpace(preload.ObjectName))
                    descriptor.Validation.AddError("preload.invalid", "Each preload needs non-empty scene and object values");
            HashSet<string> modeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModuleMode mode in manifest.Modes ?? new List<ModuleMode>())
            {
                if (mode == null || !IdPattern.IsMatch(mode.Id ?? string.Empty))
                    descriptor.Validation.AddError("mode.invalid", "Each mode needs a valid id");
                else if (!modeIds.Add(mode.Id))
                    descriptor.Validation.AddError("mode.duplicate", $"Duplicate mode id '{mode.Id}'");
                if (mode == null || string.IsNullOrWhiteSpace(mode.DisplayName) || mode.DisplayName.Length > 64)
                    descriptor.Validation.AddError("mode.displayName", "Each mode needs a displayName of at most 64 characters");
                if ((mode?.DisplayNameZh?.Length ?? 0) > 64)
                    descriptor.Validation.AddError("mode.displayNameZh", "Mode displayNameZh cannot exceed 64 characters");
            }
        }

        private static void NormalizeContainers(ModuleManifest manifest, ModuleValidationResult validation)
        {
            List<T> EnsureList<T>(List<T> value, string name)
            {
                if (value != null) return value;
                validation.AddError("manifest.null", $"{name} cannot be null");
                return new List<T>();
            }

            manifest.ExclusiveGroups = EnsureList(manifest.ExclusiveGroups, "exclusiveGroups");
            manifest.ConflictsWith = EnsureList(manifest.ConflictsWith, "conflictsWith");
            manifest.CompatibleWith = EnsureList(manifest.CompatibleWith, "compatibleWith");
            manifest.RequiresMods = EnsureList(manifest.RequiresMods, "requiresMods");
            manifest.LoadAfter = EnsureList(manifest.LoadAfter, "loadAfter");
            manifest.Preloads = EnsureList(manifest.Preloads, "preloads");
            manifest.Authors = EnsureList(manifest.Authors, "authors");
            manifest.Modes = EnsureList(manifest.Modes, "modes");
            if (manifest.Capabilities == null)
            {
                validation.AddError("manifest.null", "capabilities cannot be null");
                manifest.Capabilities = new ModuleCapabilities();
            }
            if (manifest.Cleanup == null)
            {
                validation.AddError("manifest.null", "cleanup cannot be null");
                manifest.Cleanup = new ModuleCleanupManifest();
            }
            manifest.Cleanup.DestroyDdolSelectors = EnsureList(manifest.Cleanup.DestroyDdolSelectors, "cleanup.destroyDdolSelectors");
            manifest.Cleanup.RemoveComponentTypes = EnsureList(manifest.Cleanup.RemoveComponentTypes, "cleanup.removeComponentTypes");
            manifest.Cleanup.RestoreFsmSnapshots = EnsureList(manifest.Cleanup.RestoreFsmSnapshots, "cleanup.restoreFsmSnapshots");
            manifest.Cleanup.RestoreInstanceFields = EnsureList(manifest.Cleanup.RestoreInstanceFields, "cleanup.restoreInstanceFields");
            manifest.Cleanup.ResetStaticFields = EnsureList(manifest.Cleanup.ResetStaticFields, "cleanup.resetStaticFields");
            manifest.Cleanup.AllowedPersistentTypes = EnsureList(manifest.Cleanup.AllowedPersistentTypes, "cleanup.allowedPersistentTypes");
        }

        private static void ResolveAssemblyPath(ModuleDescriptor descriptor)
        {
            if (!descriptor.Validation.IsValid)
                return;
            if (!PathPolicy.TryResolveChild(descriptor.ModuleDirectory, descriptor.Manifest.AssemblyFile, out string path))
            {
                descriptor.Validation.AddError("assembly.path", "assemblyFile escapes the module directory");
                return;
            }
            descriptor.SourceAssemblyPath = path;
            if (!File.Exists(path))
                descriptor.Validation.AddError("assembly.missing", $"Assembly not found: {descriptor.Manifest.AssemblyFile}");
        }

        private static void ReadAssemblyMetadata(ModuleDescriptor descriptor)
        {
            descriptor.SourceSha256 = ComputeSha256(descriptor.SourceAssemblyPath);
            if (!string.Equals(descriptor.SourceSha256, descriptor.Manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                descriptor.Validation.AddError("sha256.mismatch", $"Expected {descriptor.Manifest.Sha256}, got {descriptor.SourceSha256}");
                return;
            }

            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(descriptor.SourceAssemblyPath))
            {
                TypeDefinition entryType = assembly.MainModule.Types
                    .SelectMany(FlattenTypes)
                    .FirstOrDefault(type => type.FullName == descriptor.Manifest.EntryType);
                ModuleAssemblyMetadata metadata = new ModuleAssemblyMetadata
                {
                    OriginalName = assembly.Name.Name,
                    AssemblyVersion = assembly.Name.Version,
                    IsStrongNamed = assembly.Name.HasPublicKey,
                    HasEntryType = entryType != null,
                    IsEntryAbstract = entryType?.IsAbstract == true,
                    HasPublicDefaultConstructor = entryType?.Methods.Any(method =>
                        method.IsConstructor && method.IsPublic && !method.IsStatic && method.Parameters.Count == 0) == true,
                    HasUnloadMethod = entryType?.Methods.Any(method =>
                        method.Name == "Unload" && !method.IsStatic && method.Parameters.Count == 0) == true,
                    OverridesGetPreloadNames = entryType?.Methods.Any(method => method.Name == "GetPreloadNames") == true,
                    OverridesPreloadSceneHooks = entryType?.Methods.Any(method => method.Name == "PreloadSceneHooks") == true,
                    EntryBaseType = entryType?.BaseType?.FullName
                };
                if (entryType != null)
                {
                    metadata.EntryInterfaces.AddRange(entryType.Interfaces.Select(item => item.InterfaceType.FullName));
                    metadata.EntryMethods.AddRange(entryType.Methods.Select(method => method.Name));
                }
                metadata.References.AddRange(assembly.MainModule.AssemblyReferences.Select(reference => reference.Name));
                descriptor.Metadata = metadata;
                if (!metadata.HasEntryType)
                    descriptor.Validation.AddError("entryType.missing", $"Type '{descriptor.Manifest.EntryType}' was not found in assembly metadata");
                else
                {
                    if (metadata.IsEntryAbstract || !metadata.HasPublicDefaultConstructor)
                        descriptor.Validation.AddError("entryType.constructor", "Entry type must be concrete with a public parameterless constructor");
                    if (metadata.EntryBaseType != "Modding.Mod")
                        descriptor.Validation.AddError("entryType.base", $"Entry type must directly derive from Modding.Mod, got {metadata.EntryBaseType}");
                    ValidateAdapterMetadata(descriptor, metadata);
                }
                if (!string.Equals(metadata.AssemblyVersion?.ToString(), descriptor.Manifest.Version, StringComparison.OrdinalIgnoreCase))
                    descriptor.Validation.AddInformation("version.metadata",
                        $"Mod version {descriptor.Manifest.Version}; CLR assembly version {metadata.AssemblyVersion}");
                if (metadata.IsStrongNamed)
                {
                    descriptor.Validation.AddWarning("strongName.restart", "Strong-named assembly cannot be normalized and requires restart-only support");
                    descriptor.Manifest.SupportLevelName = ModuleSupportLevel.RestartRequired.ToString();
                }
            }
        }

        private static void ValidateAdapterMetadata(ModuleDescriptor descriptor, ModuleAssemblyMetadata metadata)
        {
            if (string.Equals(descriptor.Manifest.Adapter, "nativeToggle", StringComparison.OrdinalIgnoreCase) &&
                !metadata.EntryInterfaces.Contains("Modding.ITogglableMod"))
                descriptor.Validation.AddError("adapter.interface", "nativeToggle Entry metadata lacks Modding.ITogglableMod");
            if (string.Equals(descriptor.Manifest.Adapter, "reflectiveUnload", StringComparison.OrdinalIgnoreCase) &&
                !metadata.HasUnloadMethod)
                descriptor.Validation.AddError("adapter.unload", "reflectiveUnload Entry metadata lacks Unload()");
            if (string.Equals(descriptor.Manifest.Adapter, "doubleRadiance", StringComparison.OrdinalIgnoreCase) &&
                (!metadata.EntryInterfaces.Contains("Modding.ITogglableMod") || !metadata.EntryMethods.Contains("AddFinder")))
                descriptor.Validation.AddError("adapter.doubleRadiance",
                    "doubleRadiance adapter requires ITogglableMod and the known AddFinder method");
            if (string.Equals(descriptor.Manifest.Adapter, "deferredFinder", StringComparison.OrdinalIgnoreCase) &&
                !metadata.EntryInterfaces.Contains("Modding.ITogglableMod"))
                descriptor.Validation.AddError("adapter.deferredFinder",
                    "deferredFinder adapter requires ITogglableMod; exact Finder binding is checked after loading");
            if (string.Equals(descriptor.Manifest.Adapter, "omegaRadiance", StringComparison.OrdinalIgnoreCase) &&
                (!metadata.EntryInterfaces.Contains("Modding.ITogglableMod") || !metadata.EntryMethods.Contains("AddComponent")))
                descriptor.Validation.AddError("adapter.omegaRadiance",
                    "omegaRadiance adapter requires ITogglableMod and the known static AddComponent method");
            if (string.Equals(descriptor.Manifest.Adapter, "uradiance", StringComparison.OrdinalIgnoreCase) &&
                !metadata.EntryInterfaces.Contains("Modding.ITogglableMod"))
                descriptor.Validation.AddError("adapter.uradiance", "uradiance adapter requires ITogglableMod");
            if (string.Equals(descriptor.Manifest.Adapter, "auraRadiance", StringComparison.OrdinalIgnoreCase) &&
                !metadata.EntryInterfaces.Contains("Modding.ITogglableMod"))
                descriptor.Validation.AddError("adapter.auraRadiance", "auraRadiance adapter requires ITogglableMod");
            if (string.Equals(descriptor.Manifest.Adapter, "rngRadiance", StringComparison.OrdinalIgnoreCase) &&
                (!metadata.HasUnloadMethod || !metadata.EntryMethods.Contains("SelfUpdate") ||
                 !metadata.EntryMethods.Contains("RadFSM")))
                descriptor.Validation.AddError("adapter.rngRadiance",
                    "rngRadiance requires the audited Unload, SelfUpdate and RadFSM methods");
            if (string.Equals(descriptor.Manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase) &&
                !metadata.HasUnloadMethod)
                descriptor.Validation.AddError("adapter.any3Restricted", "any3Restricted requires the exact Entry Unload method");
            if (metadata.OverridesPreloadSceneHooks)
                descriptor.Validation.AddError("preloadSceneHooks.unsupported",
                    "PreloadSceneHooks needs a module-specific trusted adapter; generic adapters cannot execute it");
            if (metadata.OverridesGetPreloadNames && descriptor.Manifest.Preloads.Count == 0)
                descriptor.Validation.AddWarning("preloads.review",
                    "Entry overrides GetPreloadNames; verify that module.json explicitly mirrors every non-empty request");
        }

        private static IEnumerable<TypeDefinition> FlattenTypes(TypeDefinition type)
        {
            yield return type;
            foreach (TypeDefinition nested in type.NestedTypes)
            foreach (TypeDefinition descendant in FlattenTypes(nested))
                yield return descendant;
        }

        internal static string ComputeSha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private void RejectDuplicateIds()
        {
            foreach (IGrouping<string, ModuleDescriptor> group in _modules.GroupBy(module => module.Id, StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() < 2) continue;
                foreach (ModuleDescriptor duplicate in group)
                {
                    duplicate.Validation.AddError("id.duplicate", $"Duplicate module id '{group.Key}'");
                    duplicate.State = ModuleRuntimeState.Invalid;
                }
            }
        }

        private void LogDescriptor(ModuleDescriptor descriptor)
        {
            ModuleLog log = _log.ForModule(descriptor.Id);
            if (descriptor.Validation.IsValid)
                log.Info($"Discovered {descriptor.Manifest.DisplayName} {descriptor.Manifest.Version} ({descriptor.Manifest.SupportLevel})");
            else
                foreach (ValidationIssue issue in descriptor.Validation.Issues)
                    if (issue.Severity == ValidationSeverity.Error) log.Error(issue.ToString()); else log.Warn(issue.ToString());
        }
    }
}
