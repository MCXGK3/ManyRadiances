using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public enum ModuleRuntimeState
    {
        Discovered,
        Invalid,
        LoadedInactive,
        Prepared,
        PendingActivation,
        Active,
        PendingDeactivation,
        Dirty,
        RestartRequired
    }

    public enum ModuleSupportLevel
    {
        StableHotSwitch,
        Experimental,
        RestartRequired
    }

    public enum ModuleRole
    {
        FullReplacement,
        LegacyMutator,
        Addon,
        BuiltInLegacy
    }

    public enum ModuleLoadPhase
    {
        BaseReplacement = 0,
        LegacyMutator = 100,
        AttackAddon = 200,
        VisualAddon = 300
    }

    public enum RadianceAppearanceMode
    {
        Module,
        RadianceSkin,
        Vanilla
    }

    public enum ValidationSeverity
    {
        Information,
        Warning,
        Error
    }

    public sealed class ValidationIssue
    {
        public ValidationIssue(string code, string message, ValidationSeverity severity = ValidationSeverity.Error)
        {
            Code = code ?? "unknown";
            Message = message ?? string.Empty;
            Severity = severity;
        }

        public string Code { get; }
        public string Message { get; }
        public ValidationSeverity Severity { get; }
        public override string ToString() => $"[{Code}] {Message}";
    }

    public sealed class ModuleValidationResult
    {
        private readonly List<ValidationIssue> _issues = new List<ValidationIssue>();

        public IReadOnlyList<ValidationIssue> Issues => _issues;
        public bool IsValid => _issues.TrueForAll(issue => issue.Severity != ValidationSeverity.Error);

        public void AddError(string code, string message) =>
            _issues.Add(new ValidationIssue(code, message, ValidationSeverity.Error));

        public void AddWarning(string code, string message) =>
            _issues.Add(new ValidationIssue(code, message, ValidationSeverity.Warning));

        public void AddInformation(string code, string message) =>
            _issues.Add(new ValidationIssue(code, message, ValidationSeverity.Information));

        public void Merge(ModuleValidationResult other)
        {
            if (other != null)
            {
                _issues.AddRange(other._issues);
            }
        }

        public static ModuleValidationResult Success() => new ModuleValidationResult();
    }

    public sealed class ModuleAuditResult
    {
        private readonly List<string> _findings = new List<string>();

        public bool IsClean => _findings.Count == 0;
        public IReadOnlyList<string> Findings => _findings;
        public int RemainingBehaviours { get; set; }
        public int RemainingOwnedObjects { get; set; }

        public void Add(string finding)
        {
            if (!string.IsNullOrWhiteSpace(finding))
            {
                _findings.Add(finding);
            }
        }

        public static ModuleAuditResult Clean() => new ModuleAuditResult();
    }

    public sealed class ModuleAssemblyMetadata
    {
        public string OriginalName { get; set; }
        public Version AssemblyVersion { get; set; }
        public bool IsStrongNamed { get; set; }
        public bool HasEntryType { get; set; }
        public bool IsEntryAbstract { get; set; }
        public bool HasPublicDefaultConstructor { get; set; }
        public bool HasUnloadMethod { get; set; }
        public bool OverridesGetPreloadNames { get; set; }
        public bool OverridesPreloadSceneHooks { get; set; }
        public string EntryBaseType { get; set; }
        public List<string> EntryInterfaces { get; } = new List<string>();
        public List<string> EntryMethods { get; } = new List<string>();
        public List<string> References { get; } = new List<string>();
    }

    public sealed class ModuleDescriptor
    {
        public ModuleManifest Manifest { get; set; }
        public string ModuleDirectory { get; set; }
        public string ManifestPath { get; set; }
        public string SourceAssemblyPath { get; set; }
        public string SourceSha256 { get; set; }
        public string NormalizedAssemblyPath { get; set; }
        public ModuleAssemblyMetadata Metadata { get; set; }
        public ModuleValidationResult Validation { get; set; } = new ModuleValidationResult();
        public ModuleRuntimeState State { get; set; } = ModuleRuntimeState.Discovered;
        public string LastError { get; set; }
        public ModuleAuditResult LastAudit { get; set; }
        public bool IsBuiltIn { get; set; }

        public string Id => Manifest?.Id ?? "invalid";
        public bool IsUsable => Validation.IsValid && State != ModuleRuntimeState.Invalid;
    }

    public interface IRadianceModuleAdapter
    {
        string Id { get; }
        ModuleValidationResult Validate(ModuleContext context);
        IEnumerator Prepare(ModuleContext context);
        IEnumerator Activate(ModuleContext context);
        IEnumerator Deactivate(ModuleContext context);
        ModuleAuditResult Audit(ModuleContext context);
    }

    public sealed class ModuleContext
    {
        private Assembly _assembly;
        private readonly HashSet<Assembly> _ownedAssemblies = new HashSet<Assembly>();
        public ModuleContext(ModuleDescriptor descriptor, ModuleLog log)
        {
            Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            Log = log ?? throw new ArgumentNullException(nameof(log));
            Lifetime = new ModuleLifetimeScope(descriptor.Id, log);
        }

        public ModuleDescriptor Descriptor { get; }
        public ModuleManifest Manifest => Descriptor.Manifest;
        public ModuleLog Log { get; }
        public ModuleLifetimeScope Lifetime { get; }
        public string OriginalAssemblyPath => Descriptor.SourceAssemblyPath;
        public string CachedAssemblyPath => Descriptor.NormalizedAssemblyPath;
        public Assembly Assembly
        {
            get => _assembly;
            internal set
            {
                _assembly = value;
                if (value != null) _ownedAssemblies.Add(value);
            }
        }
        public IReadOnlyCollection<Assembly> OwnedAssemblies => _ownedAssemblies;
        public Mod Entry { get; internal set; }
        public LoadoutProfile CurrentLoadout { get; internal set; }
        public Dictionary<string, Dictionary<string, GameObject>> Preloads { get; internal set; }
        public bool HasInitialized { get; internal set; }
        public bool IsStartupActivation { get; internal set; }
        public bool IsBossSequenceActivation { get; internal set; }
        public bool IsCallbacksBlocked { get; internal set; }

        internal void OwnAssembly(Assembly assembly)
        {
            if (assembly != null) _ownedAssemblies.Add(assembly);
        }

        public bool OwnsAssembly(Assembly assembly) => assembly != null && _ownedAssemblies.Contains(assembly);
    }

    public sealed class ConflictResolution
    {
        private readonly List<string> _errors = new List<string>();
        private readonly List<string> _warnings = new List<string>();
        private readonly List<ModuleDescriptor> _ordered = new List<ModuleDescriptor>();

        public IReadOnlyList<string> Errors => _errors;
        public IReadOnlyList<string> Warnings => _warnings;
        public IReadOnlyList<ModuleDescriptor> OrderedModules => _ordered;
        public bool IsValid => _errors.Count == 0;
        internal List<string> MutableErrors => _errors;
        internal List<string> MutableWarnings => _warnings;
        internal List<ModuleDescriptor> MutableOrder => _ordered;
    }
}
