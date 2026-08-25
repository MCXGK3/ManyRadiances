using Mono.Cecil;
using Mono.Cecil.Cil;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    public sealed class AssemblyNormalizer
    {
        public const int NormalizerVersion = 12;
        public const string Ultimatum15Sha256 =
            "8fff51640eae3e81239d8067c1728d4cc0db1136ce6fd02e981f16b3dbefa5f4";
        private readonly string _cacheRoot;
        private readonly RuntimeLog _log;

        public AssemblyNormalizer(string cacheRoot, RuntimeLog log)
        {
            _cacheRoot = Path.GetFullPath(cacheRoot ?? throw new ArgumentNullException(nameof(cacheRoot)));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public string CacheRoot => _cacheRoot;

        public string Normalize(ModuleDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            if (!descriptor.Validation.IsValid) throw new InvalidOperationException("Cannot normalize an invalid module");
            if (descriptor.Metadata?.IsStrongNamed == true)
                throw new AssemblyNormalizationException("Strong-named assemblies cannot be safely renamed in schema v1");

            string actualSha = ModuleCatalog.ComputeSha256(descriptor.SourceAssemblyPath);
            if (!string.Equals(actualSha, descriptor.Manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new AssemblyNormalizationException("Source DLL changed after catalog validation");

            string hash8 = actualSha.Substring(0, 8);
            string assemblyName = $"ManyRadiances.Module.{SanitizeName(descriptor.Id)}.{hash8}";
            string relativeDirectory = Path.Combine(descriptor.Id, actualSha);
            if (!PathPolicy.TryResolveChild(_cacheRoot, relativeDirectory, out string cacheDirectory))
                throw new AssemblyNormalizationException("Cache path escaped cache root");

            Directory.CreateDirectory(cacheDirectory);
            string outputPath = Path.Combine(cacheDirectory, assemblyName + ".dll");
            string markerPath = Path.Combine(cacheDirectory, "cache.json");
            if (IsValidCache(outputPath, markerPath, actualSha, assemblyName))
            {
                descriptor.NormalizedAssemblyPath = outputPath;
                _log.ForModule(descriptor.Id).Info($"Using normalized cache {outputPath}");
                EnsureSettingsOverride(descriptor, outputPath);
                return outputPath;
            }

            string temporaryPath = outputPath + ".tmp";
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            try
            {
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                    descriptor.SourceAssemblyPath,
                    new ReaderParameters { InMemory = true, ReadSymbols = false }))
                {
                    string originalName = assembly.Name.Name;
                    assembly.Name.Name = assemblyName;
                    assembly.MainModule.Name = assemblyName + ".dll";
                    RewriteSelfReferences(assembly, originalName, assemblyName);
                    int rewrittenDdolCalls = RewriteDdolCalls(assembly);
                    int rewrittenCoroutineCalls = RewriteCoroutineCalls(assembly);
                    int rewrittenAssetBundleCalls = RewriteAssetBundleCalls(assembly);
                    int rewrittenPlayerDataWrites = RewritePlayerDataMutations(assembly);
                    int rewrittenRigidbodyWrites = RewriteRigidbodyMutations(assembly);
                    int rewrittenDestroyCalls = RewriteDestroyCalls(assembly);
                    int rewrittenFsmEvents = RewriteFsmEvents(assembly);
                    int rewrittenCompatibility = RewriteKnownCompatibility(assembly, descriptor);
                    assembly.Write(temporaryPath, new WriterParameters { WriteSymbols = false });
                    _log.ForModule(descriptor.Id).Info(
                        $"Normalized assembly identity to {assemblyName}; instrumented {rewrittenDdolCalls} DDOL, " +
                        $"{rewrittenCoroutineCalls} coroutine, {rewrittenAssetBundleCalls} AssetBundle and " +
                        $"{rewrittenPlayerDataWrites} PlayerData mutation, {rewrittenDestroyCalls} Destroy and " +
                        $"{rewrittenFsmEvents} FSM event call(s); tracked {rewrittenRigidbodyWrites} Rigidbody2D " +
                        $"write(s); applied {rewrittenCompatibility} exact compatibility rewrite(s)");
                }

                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(temporaryPath, outputPath);
                NormalizerMarker marker = new NormalizerMarker
                {
                    NormalizerVersion = NormalizerVersion,
                    SourceSha256 = actualSha,
                    OutputSha256 = ModuleCatalog.ComputeSha256(outputPath),
                    AssemblyName = assemblyName
                };
                File.WriteAllText(markerPath, JsonConvert.SerializeObject(marker, Formatting.Indented));
            }
            catch
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                throw;
            }

            descriptor.NormalizedAssemblyPath = outputPath;
            EnsureSettingsOverride(descriptor, outputPath);
            return outputPath;
        }

        public void EnsureSettingsOverride(ModuleDescriptor descriptor, string normalizedAssemblyPath)
        {
            string entryName = descriptor.Manifest.EntryType.Split('.').Last().Split('+').Last();
            string target = Path.Combine(Path.GetDirectoryName(normalizedAssemblyPath), entryName + ".GlobalSettings.json");
            if (File.Exists(target)) return;

            string source = FindDeclaredSettings(descriptor, entryName) ?? FindPreviousSettings(descriptor, target, entryName);
            if (source != null)
            {
                File.Copy(source, target, false);
                _log.ForModule(descriptor.Id).Info($"Migrated settings from {source}");
            }
            else
            {
                File.WriteAllText(target, "{}");
                _log.ForModule(descriptor.Id).Info("Created isolated Global Settings override");
            }
        }

        private string FindDeclaredSettings(ModuleDescriptor descriptor, string entryName)
        {
            string settingsDirectory = Path.Combine(descriptor.ModuleDirectory, "Settings");
            string fileName = string.IsNullOrWhiteSpace(descriptor.Manifest.SettingsFile)
                ? entryName + ".GlobalSettings.json"
                : descriptor.Manifest.SettingsFile;
            if (!PathPolicy.IsDirectFileName(fileName)) return null;
            string candidate = Path.Combine(settingsDirectory, fileName);
            return File.Exists(candidate) ? candidate : null;
        }

        private string FindPreviousSettings(ModuleDescriptor descriptor, string target, string entryName)
        {
            string moduleCache = Path.Combine(_cacheRoot, descriptor.Id);
            if (!Directory.Exists(moduleCache)) return null;
            return Directory.GetFiles(moduleCache, entryName + ".GlobalSettings.json", SearchOption.AllDirectories)
                .Where(path => !string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }

        private static void RewriteSelfReferences(AssemblyDefinition assembly, string originalName, string normalizedName)
        {
            foreach (AssemblyNameReference reference in assembly.MainModule.AssemblyReferences)
                if (string.Equals(reference.Name, originalName, StringComparison.OrdinalIgnoreCase))
                    reference.Name = normalizedName;
        }

        private static int RewriteDdolCalls(AssemblyDefinition assembly)
        {
            MethodInfo proxyInfo = typeof(DdolTrackerProxy).GetMethod(nameof(DdolTrackerProxy.DontDestroyOnLoad));
            MethodReference proxy = assembly.MainModule.ImportReference(proxyInfo);
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if ((instruction.OpCode.Code == Code.Call || instruction.OpCode.Code == Code.Callvirt) &&
                    instruction.Operand is MethodReference called &&
                    called.Name == "DontDestroyOnLoad" &&
                    called.DeclaringType.FullName == "UnityEngine.Object" &&
                    called.Parameters.Count == 1)
                {
                    instruction.OpCode = OpCodes.Call;
                    instruction.Operand = proxy;
                    count++;
                }
            }
            return count;
        }

        private static int RewriteCoroutineCalls(AssemblyDefinition assembly)
        {
            MethodInfo proxyInfo = typeof(CoroutineTrackerProxy).GetMethod(nameof(CoroutineTrackerProxy.StartCoroutine));
            MethodReference proxy = assembly.MainModule.ImportReference(proxyInfo);
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if ((instruction.OpCode.Code == Code.Call || instruction.OpCode.Code == Code.Callvirt) &&
                    instruction.Operand is MethodReference called &&
                    called.Name == "StartCoroutine" && called.DeclaringType.FullName == "UnityEngine.MonoBehaviour" &&
                    called.Parameters.Count == 1 && called.Parameters[0].ParameterType.FullName == "System.Collections.IEnumerator")
                {
                    instruction.OpCode = OpCodes.Call;
                    instruction.Operand = proxy;
                    count++;
                }
            }
            return count;
        }

        private static int RewriteAssetBundleCalls(AssemblyDefinition assembly)
        {
            MethodInfo[] proxies = typeof(AssetBundleTrackerProxy).GetMethods(BindingFlags.Public | BindingFlags.Static);
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (instruction.OpCode.Code != Code.Call || !(instruction.Operand is MethodReference called) ||
                    called.DeclaringType.FullName != "UnityEngine.AssetBundle" ||
                    called.ReturnType.FullName != "UnityEngine.AssetBundle")
                    continue;
                string[] parameterTypes = called.Parameters.Select(parameter => parameter.ParameterType.FullName).ToArray();
                MethodInfo proxyInfo = proxies.FirstOrDefault(candidate => candidate.Name == called.Name &&
                    candidate.GetParameters().Select(parameter => parameter.ParameterType.FullName)
                        .SequenceEqual(parameterTypes));
                if (proxyInfo == null) continue;
                instruction.Operand = assembly.MainModule.ImportReference(proxyInfo);
                count++;
            }
            return count;
        }

        private static int RewritePlayerDataMutations(AssemblyDefinition assembly)
        {
            MethodInfo setInvincibilityInfo = typeof(PlayerDataMutationTrackerProxy).GetMethod(
                nameof(PlayerDataMutationTrackerProxy.SetInvincibility),
                new[] { typeof(PlayerData), typeof(bool) });
            MethodInfo[] hazardProxies = typeof(PlayerDataMutationTrackerProxy).GetMethods(
                    BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == nameof(PlayerDataMutationTrackerProxy.SetHazardRespawn))
                .ToArray();
            MethodReference setInvincibility = assembly.MainModule.ImportReference(setInvincibilityInfo);
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if (instruction.OpCode.Code == Code.Stfld && instruction.Operand is FieldReference field &&
                    field.DeclaringType.FullName == "PlayerData" && field.Name == "isInvincible" &&
                    field.FieldType.FullName == "System.Boolean")
                {
                    instruction.OpCode = OpCodes.Call;
                    instruction.Operand = setInvincibility;
                    count++;
                    continue;
                }

                if ((instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                    !(instruction.Operand is MethodReference called) || called.DeclaringType.FullName != "PlayerData" ||
                    called.Name != "SetHazardRespawn") continue;
                string[] parameterTypes = called.Parameters.Select(parameter => parameter.ParameterType.FullName).ToArray();
                MethodInfo proxyInfo = hazardProxies.FirstOrDefault(candidate =>
                    candidate.GetParameters().Skip(1).Select(parameter => parameter.ParameterType.FullName)
                        .SequenceEqual(parameterTypes));
                if (proxyInfo == null) continue;
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = assembly.MainModule.ImportReference(proxyInfo);
                count++;
            }
            return count;
        }

        private static int RewriteDestroyCalls(AssemblyDefinition assembly)
        {
            MethodInfo[] proxies = typeof(ExternalMutationGuardProxy).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == nameof(ExternalMutationGuardProxy.Destroy) ||
                                 method.Name == nameof(ExternalMutationGuardProxy.DestroyImmediate))
                .ToArray();
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if ((instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                    !(instruction.Operand is MethodReference called) ||
                    called.DeclaringType.FullName != "UnityEngine.Object" ||
                    (called.Name != "Destroy" && called.Name != "DestroyImmediate")) continue;
                string[] parameterTypes = called.Parameters.Select(parameter => parameter.ParameterType.FullName).ToArray();
                MethodInfo proxyInfo = proxies.FirstOrDefault(candidate => candidate.Name == called.Name &&
                    candidate.GetParameters().Select(parameter => parameter.ParameterType.FullName)
                        .SequenceEqual(parameterTypes));
                if (proxyInfo == null) continue;
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = assembly.MainModule.ImportReference(proxyInfo);
                count++;
            }
            return count;
        }

        private static int RewriteRigidbodyMutations(AssemblyDefinition assembly)
        {
            MethodReference gravityProxy = assembly.MainModule.ImportReference(
                typeof(RigidbodyMutationTrackerProxy).GetMethod(
                    nameof(RigidbodyMutationTrackerProxy.SetGravityScale),
                    new[] { typeof(Rigidbody2D), typeof(float) }));
            MethodReference velocityProxy = assembly.MainModule.ImportReference(
                typeof(RigidbodyMutationTrackerProxy).GetMethod(
                    nameof(RigidbodyMutationTrackerProxy.SetVelocity),
                    new[] { typeof(Rigidbody2D), typeof(UnityEngine.Vector2) }));
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if ((instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                    !(instruction.Operand is MethodReference called) ||
                    called.DeclaringType.FullName != "UnityEngine.Rigidbody2D" || called.Parameters.Count != 1)
                    continue;
                if (called.Name == "set_gravityScale" &&
                    called.Parameters[0].ParameterType.FullName == "System.Single")
                    instruction.Operand = gravityProxy;
                else if (called.Name == "set_velocity" &&
                         called.Parameters[0].ParameterType.FullName == "UnityEngine.Vector2")
                    instruction.Operand = velocityProxy;
                else continue;
                instruction.OpCode = OpCodes.Call;
                count++;
            }
            return count;
        }

        private static int RewriteFsmEvents(AssemblyDefinition assembly)
        {
            MethodInfo proxyInfo = typeof(ExternalMutationGuardProxy).GetMethod(
                nameof(ExternalMutationGuardProxy.SendEvent),
                new[] { typeof(PlayMakerFSM), typeof(string) });
            MethodReference proxy = assembly.MainModule.ImportReference(proxyInfo);
            int count = 0;
            foreach (TypeDefinition type in assembly.MainModule.Types.SelectMany(FlattenTypes))
            foreach (MethodDefinition method in type.Methods.Where(candidate => candidate.HasBody))
            foreach (Instruction instruction in method.Body.Instructions)
            {
                if ((instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                    !(instruction.Operand is MethodReference called) || called.DeclaringType.FullName != "PlayMakerFSM" ||
                    called.Name != "SendEvent" || called.Parameters.Count != 1 ||
                    called.Parameters[0].ParameterType.FullName != "System.String") continue;
                instruction.OpCode = OpCodes.Call;
                instruction.Operand = proxy;
                count++;
            }
            return count;
        }

        private static int RewriteKnownCompatibility(
            AssemblyDefinition assembly, ModuleDescriptor descriptor)
        {
            const string any1Hash =
                "1b80125a42ed1ea0c50c27553de0336e8acc71cf8d8404d876b9dbb4d1f78f5f";
            const string sunsetHash =
                "e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9";
            const string purityHash =
                "d6bf6dfd0af1b648542363b5d05be9cfccb1abab65d0dcfd4e1e4f71e8149dc7";
            int count = 0;
            if (string.Equals(descriptor.Id, "any-radiance-1", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(descriptor.SourceSha256, any1Hash, StringComparison.OrdinalIgnoreCase))
                count += RewriteInstanceMethod(assembly, "UltimatumRadiance.BeamSweeperClone", "Start",
                    typeof(Any1CompatibilityProxy).GetMethod(
                        nameof(Any1CompatibilityProxy.StartBeamSweeperClone),
                        new[] { typeof(UnityEngine.MonoBehaviour) }));
            if (string.Equals(descriptor.Id, "ultimatum-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(descriptor.SourceSha256, Ultimatum15Sha256, StringComparison.OrdinalIgnoreCase))
                count += RewriteUltimatumModCommonCalls(assembly);
            if (string.Equals(descriptor.Id, "rng-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(descriptor.SourceSha256, RngRadianceAdapter.ExactSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                int rngOrbRewrite = RewriteInstanceMethod(assembly, "any1", "ModifyOrb",
                    typeof(RngOrbCompatibilityProxy).GetMethod(
                        nameof(RngOrbCompatibilityProxy.Install),
                        new[] { typeof(UnityEngine.MonoBehaviour) }));
                if (rngOrbRewrite != 1)
                    throw new AssemblyNormalizationException(
                        $"Expected one audited RNGRadiance any1.ModifyOrb method, found {rngOrbRewrite}");
                count += rngOrbRewrite;
            }
            string rotaelisType = null;
            string rotaelisAwayType = null;
            if (string.Equals(descriptor.Id, "sunset-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(descriptor.SourceSha256, sunsetHash, StringComparison.OrdinalIgnoreCase))
            {
                rotaelisType = "SETTINGSUN_RADIANCE.SUNSET_RADIANCE/ChangeColor";
                rotaelisAwayType = "SETTINGSUN_RADIANCE.SUNSET_RADIANCE/Away";
            }
            if (string.Equals(descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(descriptor.SourceSha256, purityHash, StringComparison.OrdinalIgnoreCase))
            {
                rotaelisType = "PURITY.PURITY/ChangeColor";
                rotaelisAwayType = "PURITY.PURITY/Away";
            }
            if (rotaelisType != null)
            {
                count += RewriteInstanceMethod(assembly, rotaelisType, "ChangeStart",
                    typeof(RotaelisArenaCompatibilityProxy).GetMethod(
                        nameof(RotaelisArenaCompatibilityProxy.ChangeStart),
                        new[] { typeof(UnityEngine.MonoBehaviour) }));
                count += RewriteInstanceMethod(assembly, rotaelisType, "FixedUpdate",
                    typeof(RotaelisArenaCompatibilityProxy).GetMethod(
                        nameof(RotaelisArenaCompatibilityProxy.FixedUpdate),
                        new[] { typeof(UnityEngine.MonoBehaviour) }));
                count += RewriteInstanceMethod(assembly, rotaelisAwayType, "FixedUpdate",
                    typeof(RotaelisArenaCompatibilityProxy).GetMethod(
                        nameof(RotaelisArenaCompatibilityProxy.AwayFixedUpdate),
                        new[] { typeof(UnityEngine.MonoBehaviour) }));
            }
            return count;
        }

        private static int RewriteUltimatumModCommonCalls(AssemblyDefinition assembly)
        {
            AssemblyNameReference sfCore = assembly.MainModule.AssemblyReferences.FirstOrDefault(reference =>
                string.Equals(reference.Name, "SFCore", StringComparison.OrdinalIgnoreCase));
            if (sfCore == null)
                throw new AssemblyNormalizationException(
                    "The audited Ultimatum 1.5 DLL no longer references SFCore");

            TypeReference replacementType = new TypeReference(
                "SFCore.Utils", "FsmUtil", assembly.MainModule, sfCore, false);
            Instruction[] calls = assembly.MainModule.Types.SelectMany(FlattenTypes)
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions)
                .Where(instruction =>
                {
                    if ((instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                        !(instruction.Operand is MethodReference called)) return false;
                    return string.Equals(called.GetElementMethod().DeclaringType.FullName,
                        "ModCommon.Util.FsmutilExt", StringComparison.Ordinal);
                }).ToArray();

            if (calls.Length != 9)
                throw new AssemblyNormalizationException(
                    $"Expected 9 audited Ultimatum ModCommon calls, found {calls.Length}");
            foreach (Instruction instruction in calls)
            {
                MethodReference called = (MethodReference)instruction.Operand;
                called.GetElementMethod().DeclaringType = replacementType;
                instruction.OpCode = OpCodes.Call;
            }
            bool remainingCall = assembly.MainModule.Types.SelectMany(FlattenTypes)
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method => method.Body.Instructions)
                .Select(instruction => instruction.Operand as MethodReference)
                .Where(reference => reference != null)
                .Any(reference => string.Equals(reference.GetElementMethod().DeclaringType.Scope?.Name,
                    "ModCommon", StringComparison.OrdinalIgnoreCase));
            if (remainingCall)
                throw new AssemblyNormalizationException(
                    "Ultimatum still contains a callable ModCommon reference after compatibility rewriting");
            foreach (AssemblyNameReference reference in assembly.MainModule.AssemblyReferences
                         .Where(reference => string.Equals(reference.Name, "ModCommon",
                             StringComparison.OrdinalIgnoreCase)).ToArray())
                assembly.MainModule.AssemblyReferences.Remove(reference);
            return calls.Length;
        }

        private static int RewriteInstanceMethod(
            AssemblyDefinition assembly, string typeName, string methodName, MethodInfo proxyInfo)
        {
            MethodDefinition method = assembly.MainModule.Types.SelectMany(FlattenTypes)
                .FirstOrDefault(type => string.Equals(type.FullName, typeName, StringComparison.Ordinal))?
                .Methods.FirstOrDefault(candidate => string.Equals(candidate.Name, methodName, StringComparison.Ordinal) &&
                                                     !candidate.IsStatic && candidate.Parameters.Count == 0);
            if (method == null || proxyInfo == null) return 0;
            MethodReference proxy = assembly.MainModule.ImportReference(proxyInfo);
            method.Body = new Mono.Cecil.Cil.MethodBody(method);
            ILProcessor processor = method.Body.GetILProcessor();
            processor.Append(processor.Create(OpCodes.Ldarg_0));
            processor.Append(processor.Create(OpCodes.Call, proxy));
            processor.Append(processor.Create(OpCodes.Ret));
            return 1;
        }

        private static System.Collections.Generic.IEnumerable<TypeDefinition> FlattenTypes(TypeDefinition type)
        {
            yield return type;
            foreach (TypeDefinition nested in type.NestedTypes)
            foreach (TypeDefinition descendant in FlattenTypes(nested))
                yield return descendant;
        }

        private static string SanitizeName(string id) =>
            new string(id.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());

        private static bool IsValidCache(string outputPath, string markerPath, string sourceSha, string assemblyName)
        {
            try
            {
                if (!File.Exists(outputPath) || !File.Exists(markerPath)) return false;
                NormalizerMarker marker = JsonConvert.DeserializeObject<NormalizerMarker>(File.ReadAllText(markerPath));
                if (marker == null || marker.NormalizerVersion != NormalizerVersion ||
                    !string.Equals(marker.SourceSha256, sourceSha, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(marker.AssemblyName, assemblyName, StringComparison.Ordinal) ||
                    !string.Equals(marker.OutputSha256, ModuleCatalog.ComputeSha256(outputPath), StringComparison.OrdinalIgnoreCase))
                    return false;
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(outputPath))
                    return string.Equals(assembly.Name.Name, assemblyName, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private sealed class NormalizerMarker
        {
            public int NormalizerVersion { get; set; }
            public string SourceSha256 { get; set; }
            public string OutputSha256 { get; set; }
            public string AssemblyName { get; set; }
        }
    }

    public sealed class AssemblyNormalizationException : Exception
    {
        public AssemblyNormalizationException(string message) : base(message) { }
    }
}
