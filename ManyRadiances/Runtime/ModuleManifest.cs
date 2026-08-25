using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace ManyRadiances.Runtime
{
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ModuleManifest
    {
        [JsonProperty("schemaVersion", Required = Required.Always)]
        public int SchemaVersion { get; set; }

        [JsonProperty("id", Required = Required.Always)]
        public string Id { get; set; }

        [JsonProperty("displayName", Required = Required.Always)]
        public string DisplayName { get; set; }

        [JsonProperty("version", Required = Required.Always)]
        public string Version { get; set; }

        [JsonProperty("assemblyFile", Required = Required.Always)]
        public string AssemblyFile { get; set; }

        [JsonProperty("entryType", Required = Required.Always)]
        public string EntryType { get; set; }

        [JsonProperty("sha256", Required = Required.Always)]
        public string Sha256 { get; set; }

        [JsonProperty("role", Required = Required.Always)]
        public string RoleName { get; set; }

        [JsonProperty("adapter", Required = Required.Always)]
        public string Adapter { get; set; }

        [JsonProperty("lifecycle", Required = Required.Always)]
        public string Lifecycle { get; set; }

        [JsonProperty("activationBoundary", Required = Required.Always)]
        public string ActivationBoundary { get; set; }

        [JsonProperty("supportLevel")]
        public string SupportLevelName { get; set; } = "Experimental";

        [JsonProperty("loadPhase")]
        public string LoadPhaseName { get; set; }

        [JsonProperty("exclusiveGroups")]
        public List<string> ExclusiveGroups { get; set; } = new List<string>();

        [JsonProperty("conflictsWith")]
        public List<string> ConflictsWith { get; set; } = new List<string>();

        [JsonProperty("compatibleWith")]
        public List<string> CompatibleWith { get; set; } = new List<string>();

        [JsonProperty("requiresMods")]
        public List<string> RequiresMods { get; set; } = new List<string>();

        [JsonProperty("loadAfter")]
        public List<string> LoadAfter { get; set; } = new List<string>();

        [JsonProperty("preloads")]
        public List<ModulePreload> Preloads { get; set; } = new List<ModulePreload>();

        [JsonProperty("capabilities")]
        public ModuleCapabilities Capabilities { get; set; } = new ModuleCapabilities();

        [JsonProperty("cleanup")]
        public ModuleCleanupManifest Cleanup { get; set; } = new ModuleCleanupManifest();

        [JsonProperty("settingsFile")]
        public string SettingsFile { get; set; }

        [JsonProperty("sourceUrl")]
        public string SourceUrl { get; set; }

        [JsonProperty("authors")]
        public List<string> Authors { get; set; } = new List<string>();

        [JsonProperty("warning")]
        public string Warning { get; set; }

        [JsonProperty("warningZh")]
        public string WarningZh { get; set; }

        [JsonProperty("modes")]
        public List<ModuleMode> Modes { get; set; } = new List<ModuleMode>();

        [JsonIgnore]
        public ModuleRole Role => ParseRole(RoleName);

        [JsonIgnore]
        public ModuleSupportLevel SupportLevel => ParseSupportLevel(SupportLevelName);

        [JsonIgnore]
        public ModuleLoadPhase LoadPhase => ParseLoadPhase(LoadPhaseName, Role);

        public static bool TryParseRole(string value, out ModuleRole role)
        {
            switch ((value ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "fullreplacement": role = ModuleRole.FullReplacement; return true;
                case "legacymutator": role = ModuleRole.LegacyMutator; return true;
                case "addon": role = ModuleRole.Addon; return true;
                case "builtinlegacy": role = ModuleRole.BuiltInLegacy; return true;
                default: role = default; return false;
            }
        }

        public static bool TryParseSupportLevel(string value, out ModuleSupportLevel supportLevel)
        {
            return Enum.TryParse(value, true, out supportLevel);
        }

        public static bool TryParseLoadPhase(string value, ModuleRole role, out ModuleLoadPhase phase)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                phase = DefaultPhase(role);
                return true;
            }

            return Enum.TryParse(value, true, out phase);
        }

        private static ModuleRole ParseRole(string value) =>
            TryParseRole(value, out ModuleRole role) ? role : default;

        private static ModuleSupportLevel ParseSupportLevel(string value) =>
            TryParseSupportLevel(value, out ModuleSupportLevel level) ? level : ModuleSupportLevel.Experimental;

        private static ModuleLoadPhase ParseLoadPhase(string value, ModuleRole role) =>
            TryParseLoadPhase(value, role, out ModuleLoadPhase phase) ? phase : DefaultPhase(role);

        private static ModuleLoadPhase DefaultPhase(ModuleRole role)
        {
            switch (role)
            {
                case ModuleRole.FullReplacement: return ModuleLoadPhase.BaseReplacement;
                case ModuleRole.Addon: return ModuleLoadPhase.AttackAddon;
                default: return ModuleLoadPhase.LegacyMutator;
            }
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ModuleMode
    {
        [JsonProperty("id", Required = Required.Always)]
        public string Id { get; set; }

        [JsonProperty("displayName", Required = Required.Always)]
        public string DisplayName { get; set; }

        [JsonProperty("displayNameZh")]
        public string DisplayNameZh { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ModulePreload
    {
        [JsonProperty("scene", Required = Required.Always)]
        public string Scene { get; set; }

        [JsonProperty("object", Required = Required.Always)]
        public string ObjectName { get; set; }

        public override string ToString() => $"{Scene}/{ObjectName}";
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ModuleCapabilities
    {
        [JsonProperty("nativeUnload")]
        public bool NativeUnload { get; set; }

        [JsonProperty("usesDdol")]
        public bool UsesDdol { get; set; }

        [JsonProperty("mutatesHeroFsm")]
        public bool MutatesHeroFsm { get; set; }

        [JsonProperty("supportsStacking")]
        public bool SupportsStacking { get; set; }

        [JsonProperty("needsCachedPreloadsOnReactivate")]
        public bool NeedsCachedPreloadsOnReactivate { get; set; }

        [JsonProperty("hasPreloadSceneHooks")]
        public bool HasPreloadSceneHooks { get; set; }

        [JsonProperty("supportsBossSequence")]
        public bool SupportsBossSequence { get; set; }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ModuleCleanupManifest
    {
        [JsonProperty("destroyDdolSelectors")]
        public List<string> DestroyDdolSelectors { get; set; } = new List<string>();

        [JsonProperty("removeComponentTypes")]
        public List<string> RemoveComponentTypes { get; set; } = new List<string>();

        [JsonProperty("restoreFsmSnapshots")]
        public List<string> RestoreFsmSnapshots { get; set; } = new List<string>();

        [JsonProperty("restoreInstanceFields")]
        public List<string> RestoreInstanceFields { get; set; } = new List<string>();

        [JsonProperty("resetStaticFields")]
        public List<string> ResetStaticFields { get; set; } = new List<string>();

        [JsonProperty("allowedPersistentTypes")]
        public List<string> AllowedPersistentTypes { get; set; } = new List<string>();
    }
}
