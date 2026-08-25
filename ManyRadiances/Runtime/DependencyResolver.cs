using Modding;
using Mono.Cecil;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    public sealed class DependencyResolver : IDisposable
    {
        private static readonly HashSet<string> PublicModAssemblies = new HashSet<string>(
            new[] { "Satchel", "Vasi", "SFCore", "WavLib", "ModCommon", "HKMirror" },
            StringComparer.OrdinalIgnoreCase);

        private readonly RuntimeLog _log;
        private readonly Func<string, bool> _isModEnabled;
        private readonly bool _usesInjectedAvailability;
        private readonly Dictionary<string, string> _reportedAvailability =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Assembly, ModuleContext> _contexts = new Dictionary<Assembly, ModuleContext>();
        private bool _disposed;

        public DependencyResolver(RuntimeLog log, Func<string, bool> isModEnabled = null)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _usesInjectedAvailability = isModEnabled != null;
            _isModEnabled = isModEnabled;
            AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
        }

        public ModuleValidationResult Validate(ModuleDescriptor descriptor)
        {
            ModuleValidationResult result = new ModuleValidationResult();
            if (descriptor?.Manifest == null)
            {
                result.AddError("dependency.context", "Module descriptor is missing its manifest");
                return result;
            }

            foreach (string requiredMod in descriptor.Manifest.RequiresMods ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(requiredMod))
                    result.AddError("dependency.invalid", "requiresMods contains an empty name");
                else if (!TryResolveRequirement(requiredMod, out string detail))
                {
                    ReportAvailability(requiredMod, false, detail);
                    result.AddError("dependency.missing",
                        $"Required dependency '{requiredMod}' was not found among enabled mods or loaded assemblies");
                }
                else
                {
                    ReportAvailability(requiredMod, true, detail);
                }
            }

            if (!descriptor.IsBuiltIn)
            {
                RejectBundledPublicDependencies(descriptor, result);
                ValidateDeclaredPublicReferences(descriptor, result);
            }
            return result;
        }

        public bool TryResolveRequirement(string requirement, out string detail)
        {
            detail = "not found";
            if (string.IsNullOrWhiteSpace(requirement)) return false;

            if (_usesInjectedAvailability)
            {
                bool available = _isModEnabled(requirement);
                detail = available ? "injected availability probe" : "injected probe reported missing";
                return available;
            }

            try
            {
                IMod direct = ModHooks.GetMod(requirement, onlyEnabled: true);
                if (direct != null)
                {
                    detail = $"enabled mod {direct.GetName()} ({direct.GetType().Assembly.GetName().Name})";
                    return true;
                }
            }
            catch (Exception exception)
            {
                detail = "GetMod probe failed: " + exception.GetType().Name;
            }

            try
            {
                IMod matchingMod = ModHooks.GetAllMods(onlyEnabled: true).FirstOrDefault(mod =>
                    NameMatches(requirement, mod.GetName()) ||
                    NameMatches(requirement, mod.GetType().Name) ||
                    NameMatches(requirement, mod.GetType().Assembly.GetName().Name));
                if (matchingMod != null)
                {
                    detail = $"enabled mod {matchingMod.GetName()} ({matchingMod.GetType().Assembly.GetName().Name})";
                    return true;
                }
            }
            catch (Exception exception)
            {
                detail = "GetAllMods probe failed: " + exception.GetType().Name;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies()
                .Where(assembly => NameMatches(requirement, assembly.GetName().Name))
                .ToArray();
            if (assemblies.Length == 0) return false;
            detail = string.Join("; ", assemblies.Select(DescribeAssembly));
            return true;
        }

        public void Register(ModuleContext context)
        {
            if (context?.Assembly == null) return;
            foreach (Assembly assembly in context.OwnedAssemblies)
            {
                _contexts[assembly] = context;
                ModuleLifetimeRegistry.Register(assembly, context.Lifetime);
            }
        }

        public void Unregister(ModuleContext context)
        {
            if (context == null) return;
            foreach (Assembly assembly in context.OwnedAssemblies)
            {
                _contexts.Remove(assembly);
                ModuleLifetimeRegistry.Unregister(assembly);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveAssembly;
            foreach (Assembly assembly in _contexts.Keys.ToArray())
                ModuleLifetimeRegistry.Unregister(assembly);
            _contexts.Clear();
            _reportedAvailability.Clear();
        }

        private void ReportAvailability(string requirement, bool available, string detail)
        {
            string status = (available ? "available: " : "missing: ") + detail;
            if (_reportedAvailability.TryGetValue(requirement, out string previous) && previous == status) return;
            _reportedAvailability[requirement] = status;
            if (available)
                _log.Info($"Dependency '{requirement}' resolved via {detail}");
            else
                _log.Warn($"Dependency '{requirement}' is unavailable ({detail})");
        }

        private static bool NameMatches(string expected, string actual)
        {
            if (string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)) return true;
            return string.Equals(expected + "Mod", actual, StringComparison.OrdinalIgnoreCase);
        }

        private static string DescribeAssembly(Assembly assembly)
        {
            string location;
            try { location = string.IsNullOrWhiteSpace(assembly.Location) ? "<no location>" : assembly.Location; }
            catch (Exception) { location = "<location unavailable>"; }
            return $"loaded assembly {assembly.GetName().Name} {assembly.GetName().Version} at {location}";
        }

        private static void RejectBundledPublicDependencies(
            ModuleDescriptor descriptor,
            ModuleValidationResult result)
        {
            foreach (string dllPath in Directory.GetFiles(descriptor.ModuleDirectory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(dllPath, descriptor.SourceAssemblyPath, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(dllPath))
                        if (IsForbiddenBundledAssembly(assembly.Name.Name))
                            result.AddError("dependency.bundled",
                                $"Remove duplicate shared dependency '{Path.GetFileName(dllPath)}' from the module directory");
                }
                catch (BadImageFormatException)
                {
                    result.AddWarning("dependency.nonmanaged", $"Ignoring non-managed DLL '{Path.GetFileName(dllPath)}'");
                }
                catch (Exception exception)
                {
                    result.AddError("dependency.inspect", $"Cannot inspect '{Path.GetFileName(dllPath)}': {exception.Message}");
                }
            }
        }

        private static void ValidateDeclaredPublicReferences(
            ModuleDescriptor descriptor,
            ModuleValidationResult result)
        {
            HashSet<string> declared = new HashSet<string>(
                descriptor.Manifest.RequiresMods ?? new List<string>(),
                StringComparer.OrdinalIgnoreCase);
            foreach (string reference in descriptor.Metadata?.References ?? new List<string>())
            {
                if (string.Equals(reference, "ModCommon", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(descriptor.Id, "ultimatum-radiance", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(descriptor.SourceSha256, AssemblyNormalizer.Ultimatum15Sha256,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                if (PublicModAssemblies.Contains(reference) && !declared.Contains(reference))
                    result.AddError("dependency.undeclared",
                        $"Assembly references public mod '{reference}', but requiresMods does not declare it");
            }
        }

        private Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                AssemblyName requested = new AssemblyName(args.Name);
                Assembly loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                    string.Equals(assembly.FullName, requested.FullName, StringComparison.OrdinalIgnoreCase));
                if (loaded != null) return loaded;

                loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                    string.Equals(assembly.GetName().Name, requested.Name, StringComparison.OrdinalIgnoreCase));
                if (loaded != null && PublicModAssemblies.Contains(requested.Name)) return loaded;
                if (PublicModAssemblies.Contains(requested.Name))
                {
                    _log.Error($"Public dependency '{requested.Name}' was requested before Modding API loaded it");
                    return null;
                }

                ModuleContext context = null;
                if (args.RequestingAssembly != null)
                {
                    _contexts.TryGetValue(args.RequestingAssembly, out context);
                    if (context == null && !string.IsNullOrWhiteSpace(args.RequestingAssembly.Location))
                    {
                        string requestingDirectory = Path.GetDirectoryName(args.RequestingAssembly.Location);
                        context = _contexts.Values.Distinct().FirstOrDefault(candidate =>
                            string.Equals(candidate.Descriptor.ModuleDirectory, requestingDirectory,
                                StringComparison.OrdinalIgnoreCase));
                    }
                }
                if (context == null) return null;
                string candidate = Directory.GetFiles(context.Descriptor.ModuleDirectory, "*.dll", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(path => HasAssemblyName(path, requested.Name));
                if (candidate == null || string.Equals(candidate, context.OriginalAssemblyPath, StringComparison.OrdinalIgnoreCase))
                    return null;

                Assembly dependency = Assembly.LoadFrom(candidate);
                context.OwnAssembly(dependency);
                _contexts[dependency] = context;
                ModuleLifetimeRegistry.Register(dependency, context.Lifetime);
                context.Log.Info($"Loaded private dependency {dependency.GetName().Name} from {candidate}");
                return dependency;
            }
            catch (Exception exception)
            {
                _log.Error($"Assembly resolution failed for '{args.Name}': {exception}");
                return null;
            }
        }

        private static bool HasAssemblyName(string path, string requestedName)
        {
            try
            {
                return string.Equals(AssemblyName.GetAssemblyName(path).Name, requestedName,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsForbiddenBundledAssembly(string assemblyName)
        {
            if (PublicModAssemblies.Contains(assemblyName)) return true;
            string[] exact = { "Assembly-CSharp", "Assembly-CSharp-firstpass", "PlayMaker", "Mono.Cecil", "Newtonsoft.Json" };
            if (exact.Contains(assemblyName, StringComparer.OrdinalIgnoreCase)) return true;
            string[] prefixes = { "UnityEngine", "MMHOOK_", "MonoMod.", "System", "mscorlib", "netstandard" };
            return prefixes.Any(prefix => assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
    }
}
