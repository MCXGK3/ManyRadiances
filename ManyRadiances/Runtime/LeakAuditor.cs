using Modding;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public sealed class LeakAuditor
    {
        private static readonly string[] HookAssemblyPrefixes =
        {
            "Assembly-CSharp", "MMHOOK_", "PlayMaker", "UnityEngine"
        };

        private readonly RuntimeLog _log;

        public LeakAuditor(RuntimeLog log)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public ModuleAuditResult Audit(ModuleContext context)
        {
            ModuleAuditResult result = new ModuleAuditResult();
            if (context?.Assembly == null)
            {
                result.Add("Module assembly was not available for audit");
                return result;
            }

            HashSet<string> allowedTypes = new HashSet<string>(
                context.Manifest.Cleanup?.AllowedPersistentTypes ?? new List<string>(),
                StringComparer.Ordinal);
            AuditBehaviours(context, allowedTypes, result);
            AuditOtherUnityObjects(context, allowedTypes, result);
            AuditDdol(context, result);
            AuditExternalDelegates(context, result);
            AuditStaticUnityReferences(context, allowedTypes, result);
            foreach (string failure in context.Lifetime.CleanupFailures)
                result.Add(failure);

            context.Descriptor.LastAudit = result;
            ModuleLog log = _log.ForModule(context.Descriptor.Id);
            if (result.IsClean)
                log.Info("Leak audit passed");
            else
                foreach (string finding in result.Findings)
                    log.Error("Leak audit: " + finding);
            return result;
        }

        public int RemoveExternalCallbacks(ModuleContext context)
        {
            if (context?.Assembly == null) return 0;
            int removed = 0;
            foreach (Assembly hostAssembly in AppDomain.CurrentDomain.GetAssemblies().Where(IsHookHostAssembly))
            {
                if (context.OwnsAssembly(hostAssembly)) continue;
                foreach (Type type in GetLoadableTypes(hostAssembly))
                foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                    Delegate value;
                    try { value = field.GetValue(null) as Delegate; }
                    catch (Exception) { continue; }
                    if (value == null) continue;

                    Delegate cleaned = value;
                    foreach (Delegate callback in value.GetInvocationList())
                    {
                        if (!TargetsModule(context, callback)) continue;
                        cleaned = Delegate.Remove(cleaned, callback);
                        removed++;
                    }
                    if (ReferenceEquals(cleaned, value)) continue;
                    try { field.SetValue(null, cleaned); }
                    catch (Exception exception)
                    {
                        _log.ForModule(context.Descriptor.Id).Warn(
                            $"Could not rewrite callback field {type.FullName}.{field.Name}: {exception.Message}");
                    }
                }
            }
            return removed;
        }

        public IReadOnlyList<string> FindCallbacksForTypes(IEnumerable<Type> ownedTypes)
        {
            HashSet<Type> types = new HashSet<Type>(ownedTypes ?? Enumerable.Empty<Type>());
            List<string> findings = new List<string>();
            if (types.Count == 0) return findings;
            foreach (Assembly hostAssembly in AppDomain.CurrentDomain.GetAssemblies().Where(IsHookHostAssembly))
            foreach (Type hostType in GetLoadableTypes(hostAssembly))
            foreach (FieldInfo field in hostType.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                Delegate value;
                try { value = field.GetValue(null) as Delegate; }
                catch (Exception) { continue; }
                if (value == null) continue;
                foreach (Delegate callback in value.GetInvocationList())
                    if (types.Contains(callback.Method.DeclaringType) ||
                        (callback.Target != null && types.Contains(callback.Target.GetType())))
                        findings.Add($"{hostType.FullName}.{field.Name} -> {callback.Method.DeclaringType?.FullName}.{callback.Method.Name}");
            }
            return findings;
        }

        private static void AuditBehaviours(ModuleContext context, HashSet<string> allowedTypes, ModuleAuditResult result)
        {
            MonoBehaviour[] remaining = Resources.FindObjectsOfTypeAll<MonoBehaviour>()
                .Where(behaviour => behaviour != null && context.OwnsAssembly(behaviour.GetType().Assembly) &&
                                    !allowedTypes.Contains(behaviour.GetType().FullName))
                .ToArray();
            result.RemainingBehaviours = remaining.Length;
            if (remaining.Length > 0)
            {
                string sample = string.Join(", ", remaining.Take(5).Select(behaviour =>
                    $"{behaviour.GetType().FullName}@{behaviour.gameObject.name}"));
                result.Add($"{remaining.Length} module Behaviour(s) remain: {sample}");
            }
        }

        private static void AuditDdol(ModuleContext context, ModuleAuditResult result)
        {
            int remainingOwned = context.Lifetime.DdolObjects.Count(record =>
                record.GameObject != null && record.Ownership == DdolOwnership.Owned);
            int remainingUnknown = context.Lifetime.DdolObjects.Count(record =>
                record.GameObject != null && record.Ownership == DdolOwnership.Unknown);
            result.RemainingOwnedObjects = remainingOwned;
            if (remainingOwned > 0)
                result.Add($"{remainingOwned} owned DDOL root object(s) remain");
            if (remainingUnknown > 0)
                result.Add($"{remainingUnknown} DDOL root object(s) have unknown ownership");
        }

        private static void AuditOtherUnityObjects(
            ModuleContext context,
            HashSet<string> allowedTypes,
            ModuleAuditResult result)
        {
            UnityEngine.Object[] remaining = Resources.FindObjectsOfTypeAll<UnityEngine.Object>()
                .Where(value => value != null && !(value is MonoBehaviour) &&
                                context.OwnsAssembly(value.GetType().Assembly) &&
                                !allowedTypes.Contains(value.GetType().FullName))
                .ToArray();
            if (remaining.Length > 0)
                result.Add($"{remaining.Length} non-Behaviour Unity object(s) from the module assembly remain: " +
                           string.Join(", ", remaining.Take(5).Select(value => $"{value.GetType().FullName}({value.name})")));
        }

        private static void AuditExternalDelegates(ModuleContext context, ModuleAuditResult result)
        {
            List<string> leaks = new List<string>();
            foreach (Assembly hostAssembly in AppDomain.CurrentDomain.GetAssemblies().Where(IsHookHostAssembly))
            {
                if (context.OwnsAssembly(hostAssembly)) continue;
                foreach (Type type in GetLoadableTypes(hostAssembly))
                {
                    foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                        Delegate value;
                        try { value = field.GetValue(null) as Delegate; }
                        catch (Exception) { continue; }
                        if (value == null) continue;

                        foreach (Delegate callback in value.GetInvocationList())
                        {
                            if (TargetsModule(context, callback))
                                leaks.Add($"{type.FullName}.{field.Name} -> {callback.Method.DeclaringType?.FullName}.{callback.Method.Name}");
                        }
                    }
                }
            }

            if (leaks.Count > 0)
                result.Add($"{leaks.Count} external delegate(s) still target the module: {string.Join(", ", leaks.Take(5))}");
        }

        private static void AuditStaticUnityReferences(
            ModuleContext context,
            HashSet<string> allowedTypes,
            ModuleAuditResult result)
        {
            List<string> references = new List<string>();
            foreach (Assembly ownedAssembly in context.OwnedAssemblies)
            foreach (Type type in GetLoadableTypes(ownedAssembly))
            {
                if (allowedTypes.Contains(type.FullName)) continue;
                foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (!typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType)) continue;
                    try
                    {
                        if (field.GetValue(null) is UnityEngine.Object value && value != null)
                            references.Add($"{type.FullName}::{field.Name} ({value.name})");
                    }
                    catch (Exception exception)
                    {
                        references.Add($"{type.FullName}::{field.Name} (audit error: {exception.GetType().Name})");
                    }
                }
            }

            if (references.Count > 0)
                result.Add($"{references.Count} static Unity object reference(s) remain: {string.Join(", ", references.Take(5))}");
        }

        private static bool IsHookHostAssembly(Assembly assembly)
        {
            string name = assembly.GetName().Name ?? string.Empty;
            return HookAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private static bool TargetsModule(ModuleContext context, Delegate callback)
        {
            Assembly methodAssembly = callback.Method.DeclaringType?.Assembly;
            Assembly targetAssembly = callback.Target?.GetType().Assembly;
            bool controlledModBaseCallback = ReferenceEquals(callback.Target, context.Entry) &&
                                             !context.OwnsAssembly(methodAssembly);
            return !controlledModBaseCallback &&
                   (context.OwnsAssembly(methodAssembly) || context.OwnsAssembly(targetAssembly));
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException exception) { return exception.Types.Where(type => type != null); }
            catch (Exception) { return Enumerable.Empty<Type>(); }
        }
    }
}
