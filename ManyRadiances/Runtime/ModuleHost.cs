using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    public sealed class ModuleHost : IDisposable
    {
        private readonly AssemblyNormalizer _normalizer;
        private readonly DependencyResolver _dependencies;
        private readonly PreloadBroker _preloads;
        private readonly AdapterRegistry _adapters;
        private readonly RuntimeLog _log;
        private readonly Dictionary<string, HostedModule> _hosted =
            new Dictionary<string, HostedModule>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Action> _settingsMirrors = new List<Action>();

        public ModuleHost(
            AssemblyNormalizer normalizer,
            DependencyResolver dependencies,
            PreloadBroker preloads,
            AdapterRegistry adapters,
            RuntimeLog log)
        {
            _normalizer = normalizer ?? throw new ArgumentNullException(nameof(normalizer));
            _dependencies = dependencies ?? throw new ArgumentNullException(nameof(dependencies));
            _preloads = preloads ?? throw new ArgumentNullException(nameof(preloads));
            _adapters = adapters ?? throw new ArgumentNullException(nameof(adapters));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public IReadOnlyCollection<ModuleContext> Contexts => _hosted.Values.Select(module => module.Context).ToArray();
        public IEnumerable<ModuleContext> ActiveContexts => Contexts.Where(context => context.Descriptor.State == ModuleRuntimeState.Active);

        public ModuleContext GetContext(string id) =>
            _hosted.TryGetValue(id, out HostedModule hosted) ? hosted.Context : null;

        public void PrepareSynchronously(
            ModuleDescriptor descriptor,
            LoadoutProfile loadout,
            bool startupActivation,
            bool bossSequenceActivation = false)
        {
            HostedModule hosted = GetOrCreate(descriptor);
            ModuleContext context = hosted.Context;
            context.CurrentLoadout = loadout;
            context.IsStartupActivation = startupActivation;
            context.IsBossSequenceActivation = bossSequenceActivation;
            if (descriptor.State == ModuleRuntimeState.Active) return;
            bool alreadyPrepared = descriptor.State == ModuleRuntimeState.Prepared ||
                                   descriptor.State == ModuleRuntimeState.LoadedInactive;
            if (descriptor.State == ModuleRuntimeState.Dirty)
                throw new ModuleDirtyException(descriptor.Id, "Module is locked Dirty");
            if (descriptor.State == ModuleRuntimeState.Invalid || !descriptor.Validation.IsValid)
                throw new ModulePreparationException(descriptor.Id, descriptor.LastError ?? "Module validation failed");
            if (descriptor.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired ||
                descriptor.Metadata?.IsStrongNamed == true)
            {
                if (descriptor.State != ModuleRuntimeState.RestartRequired)
                    ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.RestartRequired, context.Log);
                throw new RestartRequiredTransitionException(descriptor.Id,
                    "Schema v1 will not execute this nested module in-process; keep it disabled or load it normally after a game restart");
            }

            ModuleValidationResult dependencyValidation = _dependencies.Validate(descriptor);
            if (!dependencyValidation.IsValid)
            {
                descriptor.Validation.Merge(dependencyValidation);
                if (descriptor.State == ModuleRuntimeState.Discovered || descriptor.State == ModuleRuntimeState.LoadedInactive ||
                    descriptor.State == ModuleRuntimeState.Prepared)
                    ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Invalid, context.Log);
                FailValidation(descriptor, dependencyValidation);
            }
            if (alreadyPrepared) return;

            try
            {
                if (!descriptor.IsBuiltIn)
                    EnsureEntryLoaded(context);
                _preloads.Assign(context);
                ModuleValidationResult adapterValidation = hosted.Adapter.Validate(context);
                if (!adapterValidation.IsValid)
                    FailValidation(descriptor, adapterValidation);
                CoroutineExecution.RunSynchronously(hosted.Adapter.Prepare(context), $"Prepare {descriptor.Id}");
                if (descriptor.State == ModuleRuntimeState.Discovered)
                    ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Prepared, context.Log);
                else if (descriptor.State == ModuleRuntimeState.LoadedInactive)
                    ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Prepared, context.Log);
            }
            catch (Exception exception)
            {
                descriptor.LastError = exception.ToString();
                if (descriptor.State == ModuleRuntimeState.Discovered || descriptor.State == ModuleRuntimeState.LoadedInactive)
                    ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Invalid, context.Log);
                context.Log.Error(exception, "Prepare");
                throw;
            }
        }

        public ModuleContext ActivateSynchronously(
            ModuleDescriptor descriptor,
            LoadoutProfile loadout,
            bool startupActivation,
            bool bossSequenceActivation = false)
        {
            PrepareSynchronously(descriptor, loadout, startupActivation, bossSequenceActivation);
            HostedModule hosted = _hosted[descriptor.Id];
            ModuleContext context = hosted.Context;
            if (descriptor.State == ModuleRuntimeState.Active) return context;
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.PendingActivation, context.Log);
            try
            {
                CoroutineExecution.RunSynchronously(hosted.Adapter.Activate(context), $"Activate {descriptor.Id}");
                ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Active, context.Log);
                return context;
            }
            catch (Exception exception)
            {
                descriptor.LastError = exception.ToString();
                context.Log.Error(exception, "Activate");
                TryRollbackActivation(hosted);
                throw;
            }
        }

        public IEnumerator Deactivate(ModuleDescriptor descriptor)
        {
            if (!_hosted.TryGetValue(descriptor.Id, out HostedModule hosted) ||
                descriptor.State != ModuleRuntimeState.Active)
                yield break;
            ModuleContext context = hosted.Context;
            if (descriptor.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired ||
                hosted.Adapter is RestartRequiredAdapter)
                throw new RestartRequiredTransitionException(descriptor.Id, "Active module cannot be unloaded in-process");

            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.PendingDeactivation, context.Log);
            IEnumerator routine = hosted.Adapter.Deactivate(context);
            while (routine.MoveNext()) yield return routine.Current;

            context.Lifetime.FinalizeDeferredDestruction(context);
            ModuleAuditResult audit = hosted.Adapter.Audit(context);
            if (!audit.IsClean)
            {
                ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.Dirty, context.Log);
                throw new ModuleDirtyException(descriptor.Id, string.Join("; ", audit.Findings));
            }
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.LoadedInactive, context.Log);
        }

        public void EmergencyUnloadAll()
        {
            foreach (HostedModule hosted in _hosted.Values
                         .Where(value => value.Context.Descriptor.State == ModuleRuntimeState.Active)
                         .Reverse())
            {
                try
                {
                    if (!(hosted.Adapter is RestartRequiredAdapter))
                    {
                        CoroutineExecution.RunWithoutWaiting(hosted.Adapter.Deactivate(hosted.Context));
                        hosted.Context.Lifetime.FinalizeDeferredDestruction(hosted.Context);
                        hosted.Context.Descriptor.State = ModuleRuntimeState.LoadedInactive;
                    }
                    else
                    {
                        hosted.Context.Descriptor.State = ModuleRuntimeState.RestartRequired;
                    }
                }
                catch (Exception exception)
                {
                    hosted.Context.Log.Error(exception, "Emergency unload");
                }
            }
            BuiltInLegacyAdapter.ClearAll();
        }

        public void Dispose()
        {
            EmergencyUnloadAll();
            foreach (ModuleContext context in Contexts) _dependencies.Unregister(context);
            _preloads.Dispose();
            foreach (Action mirror in _settingsMirrors) ModHooks.ApplicationQuitHook -= mirror;
            _settingsMirrors.Clear();
            _dependencies.Dispose();
            _hosted.Clear();
        }

        private HostedModule GetOrCreate(ModuleDescriptor descriptor)
        {
            if (_hosted.TryGetValue(descriptor.Id, out HostedModule existing)) return existing;
            ModuleContext context = new ModuleContext(descriptor, _log.ForModule(descriptor.Id));
            HostedModule hosted = new HostedModule(context, _adapters.Create(descriptor.Manifest.Adapter));
            _hosted.Add(descriptor.Id, hosted);
            return hosted;
        }

        private void EnsureEntryLoaded(ModuleContext context)
        {
            if (context.Entry != null) return;
            ModuleDescriptor descriptor = context.Descriptor;
            string loadPath = descriptor.Metadata?.IsStrongNamed == true
                ? PrepareUnmodifiedCache(descriptor)
                : _normalizer.Normalize(descriptor);
            descriptor.NormalizedAssemblyPath = loadPath;

            Assembly assembly = Assembly.LoadFrom(loadPath);
            context.Assembly = assembly;
            _dependencies.Register(context);
            if (!string.Equals(Path.GetFullPath(assembly.Location), Path.GetFullPath(loadPath), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Assembly identity collision: requested {loadPath}, CLR returned {assembly.Location}");

            Type entryType = assembly.GetType(descriptor.Manifest.EntryType, true, false);
            if (!typeof(Mod).IsAssignableFrom(entryType) || entryType.IsAbstract)
                throw new InvalidOperationException($"Entry type '{entryType.FullName}' must be a concrete Modding.Mod");
            if (entryType.GetConstructor(Type.EmptyTypes) == null)
                throw new InvalidOperationException($"Entry type '{entryType.FullName}' needs a public parameterless constructor");

            context.Entry = (Mod)Activator.CreateInstance(entryType);
            RegisterSettingsMirror(context, loadPath);
            ModuleStateMachine.Transition(descriptor, ModuleRuntimeState.LoadedInactive, context.Log);
            context.Log.Info($"Created the only Entry instance from {assembly.FullName}");
        }

        private string PrepareUnmodifiedCache(ModuleDescriptor descriptor)
        {
            string relative = Path.Combine(descriptor.Id, descriptor.SourceSha256, descriptor.Manifest.AssemblyFile);
            if (!PathPolicy.TryResolveChild(_normalizer.CacheRoot, relative, out string target))
                throw new InvalidOperationException("Restart-only cache path escaped cache root");
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            if (!File.Exists(target) ||
                !string.Equals(ModuleCatalog.ComputeSha256(target), descriptor.SourceSha256, StringComparison.OrdinalIgnoreCase))
                File.Copy(descriptor.SourceAssemblyPath, target, true);
            _normalizer.EnsureSettingsOverride(descriptor, target);
            return target;
        }

        private void RegisterSettingsMirror(ModuleContext context, string assemblyPath)
        {
            string entryName = context.Manifest.EntryType.Split('.').Last().Split('+').Last();
            string source = Path.Combine(Path.GetDirectoryName(assemblyPath), entryName + ".GlobalSettings.json");
            string fileName = string.IsNullOrWhiteSpace(context.Manifest.SettingsFile)
                ? entryName + ".GlobalSettings.json"
                : context.Manifest.SettingsFile;
            if (!PathPolicy.IsDirectFileName(fileName)) return;
            string target = Path.Combine(context.Descriptor.ModuleDirectory, "Settings", fileName);
            Action mirror = () =>
            {
                try
                {
                    if (!File.Exists(source)) return;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(source, target, true);
                    context.Log.Info($"Mirrored Global Settings to {target}");
                }
                catch (Exception exception)
                {
                    context.Log.Error(exception, "Mirror Global Settings");
                }
            };
            _settingsMirrors.Add(mirror);
            ModHooks.ApplicationQuitHook += mirror;
        }

        private static void FailValidation(ModuleDescriptor descriptor, ModuleValidationResult validation)
        {
            string message = string.Join("; ", validation.Issues
                .Where(issue => issue.Severity == ValidationSeverity.Error).Select(issue => issue.ToString()));
            descriptor.LastError = message;
            throw new ModulePreparationException(descriptor.Id, message);
        }

        private static void TryRollbackActivation(HostedModule hosted)
        {
            try
            {
                CoroutineExecution.RunWithoutWaiting(hosted.Adapter.Deactivate(hosted.Context));
                hosted.Context.Lifetime.FinalizeDeferredDestruction(hosted.Context);
                ModuleAuditResult audit = hosted.Adapter.Audit(hosted.Context);
                if (!audit.IsClean)
                    throw new ModuleDirtyException(hosted.Context.Descriptor.Id,
                        "Activation rollback audit failed: " + string.Join("; ", audit.Findings));
                ModuleStateMachine.Transition(hosted.Context.Descriptor, ModuleRuntimeState.LoadedInactive, hosted.Context.Log);
            }
            catch (Exception rollbackError)
            {
                hosted.Context.Descriptor.State = ModuleRuntimeState.Dirty;
                hosted.Context.Log.Error(rollbackError, "Activation rollback");
            }
        }

        private sealed class HostedModule
        {
            public HostedModule(ModuleContext context, IRadianceModuleAdapter adapter)
            {
                Context = context;
                Adapter = adapter;
            }
            public ModuleContext Context { get; }
            public IRadianceModuleAdapter Adapter { get; }
        }
    }

    public class ModulePreparationException : Exception
    {
        public ModulePreparationException(string moduleId, string message) : base($"{moduleId}: {message}") { }
    }

    public sealed class ModuleDirtyException : Exception
    {
        public ModuleDirtyException(string moduleId, string message) : base($"{moduleId}: {message}") { }
    }

    public sealed class RestartRequiredTransitionException : Exception
    {
        public RestartRequiredTransitionException(string moduleId, string message) : base($"{moduleId}: {message}") { }
    }
}
