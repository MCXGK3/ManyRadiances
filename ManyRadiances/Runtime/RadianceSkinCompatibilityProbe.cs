using Modding;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class RadianceSkinCompatibilityReport
    {
        private readonly List<string> _issues = new List<string>();

        internal bool IsCompatible => _issues.Count == 0;
        internal IReadOnlyList<string> Issues => _issues;
        internal string Summary => IsCompatible ? "compatible" : string.Join("; ", _issues);
        internal void Add(string issue)
        {
            if (!string.IsNullOrWhiteSpace(issue) && !_issues.Contains(issue)) _issues.Add(issue);
        }
    }

    internal static class RadianceSkinCompatibilityProbe
    {
        private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static |
                                         BindingFlags.Public | BindingFlags.NonPublic;

        internal static RadianceSkinCompatibilityReport InspectType(Type entryType)
        {
            RadianceSkinCompatibilityReport result = new RadianceSkinCompatibilityReport();
            if (entryType == null)
            {
                result.Add("entry type is missing");
                return result;
            }
            if (!typeof(Mod).IsAssignableFrom(entryType)) result.Add("entry is not a Modding.Mod");
            if (!typeof(ITogglableMod).IsAssignableFrom(entryType))
                result.Add("entry does not implement ITogglableMod");

            FieldInfo settings = RequireField(entryType, "set", null, result);
            RequireField(entryType, "skinNames", typeof(IList), result);
            FieldInfo skins = RequireField(entryType, "skins", typeof(IDictionary), result);
            FieldInfo original = RequireField(entryType, "oriSkin", null, result);
            if (settings != null) RequireField(settings.FieldType, "skinID", typeof(int), result);

            Type skinType = DictionaryValueType(skins?.FieldType);
            if (skinType == null) result.Add("skins dictionary value type cannot be determined");
            else InspectSkinType(skinType, result);
            if (original != null) RequireField(original.FieldType, "statue", typeof(Sprite), result);

            RequireHook(entryType, typeof(On.PlayMakerFSM), "OnEnable", "ReplaceSkin", result);
            RequireHook(entryType, typeof(ModHooks), "LanguageGetHook", "Changelanguage", result);
            RequireHook(entryType, typeof(ModHooks), "ObjectPoolSpawnHook", "RemoveOrbLight", result);
            RequireHook(entryType, typeof(On.SpriteFlash), "flashFocusHeal", "FlashLight", result);
            RequireHook(entryType, typeof(UnityEngine.SceneManagement.SceneManager),
                "activeSceneChanged", "FindStatue", result);
            return result;
        }

        internal static RadianceSkinCompatibilityReport InspectRuntime(object entry)
        {
            RadianceSkinCompatibilityReport result = new RadianceSkinCompatibilityReport();
            if (entry == null)
            {
                result.Add("entry instance is missing");
                return result;
            }
            object settings = GetField(entry, "set");
            if (settings == null) result.Add("settings instance is null");
            else
            {
                object skinId = GetField(settings, "skinID");
                if (skinId == null || !TryInt(skinId, out _)) result.Add("settings.skinID is not an integer");
            }
            if (!(GetField(entry, "skinNames") is IList names) || names.Count == 0)
                result.Add("skinNames was not initialized");
            if (!(GetField(entry, "skins") is IDictionary)) result.Add("skins was not initialized");
            return result;
        }

        private static void InspectSkinType(Type skinType, RadianceSkinCompatibilityReport result)
        {
            foreach (string name in new[]
                     { "skin0", "skin1", "skin2", "plats", "feather", "dreamEffect", "halo", "statue" })
                RequireField(skinType, name, typeof(Texture), result);
            FieldInfo local = RequireField(skinType, "local", null, result);
            if (local == null) return;
            foreach (string name in new[] { "blend", "shotCharge", "orblight" })
                RequireField(local.FieldType, name, typeof(bool), result);
            RequireField(local.FieldType, "shotColor", typeof(string), result);
            RequireField(local.FieldType, "hitLight", typeof(float), result);
        }

        private static FieldInfo RequireField(
            Type owner,
            string name,
            Type expected,
            RadianceSkinCompatibilityReport result)
        {
            FieldInfo field = owner?.GetField(name, All);
            if (field == null)
            {
                result.Add($"missing field {owner?.FullName ?? "<null>"}.{name}");
                return null;
            }
            if (expected != null && !expected.IsAssignableFrom(field.FieldType))
                result.Add($"field {owner.FullName}.{name} is {field.FieldType.FullName}, expected {expected.FullName}");
            return field;
        }

        private static void RequireHook(
            Type entryType,
            Type eventOwner,
            string eventName,
            string methodName,
            RadianceSkinCompatibilityReport result)
        {
            EventInfo eventInfo = eventOwner.GetEvent(eventName, All);
            MethodInfo invoke = eventInfo?.EventHandlerType?.GetMethod("Invoke", All);
            if (eventInfo == null || invoke == null)
            {
                result.Add($"host event {eventOwner.FullName}.{eventName} is unavailable");
                return;
            }
            MethodInfo[] methods = entryType.GetMethods(All)
                .Where(method => method.Name == methodName).ToArray();
            if (methods.Length == 0)
            {
                result.Add($"missing hook method {entryType.FullName}.{methodName}");
                return;
            }
            if (methods.Any(method => SignatureMatches(method, invoke))) return;
            result.Add($"hook signature mismatch for {entryType.FullName}.{methodName}");
        }

        private static bool SignatureMatches(MethodInfo method, MethodInfo expectedMethod)
        {
            if (method == null || expectedMethod == null || method.ReturnType != expectedMethod.ReturnType)
                return false;
            ParameterInfo[] expected = expectedMethod.GetParameters();
            ParameterInfo[] actual = method.GetParameters();
            return expected.Length == actual.Length &&
                   !expected.Where((parameter, index) =>
                       parameter.ParameterType != actual[index].ParameterType).Any();
        }

        private static Type DictionaryValueType(Type type)
        {
            if (type == null) return null;
            Type dictionary = type.GetInterfaces().Concat(new[] { type }).FirstOrDefault(candidate =>
                candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IDictionary<,>));
            return dictionary?.GetGenericArguments()[1];
        }

        private static object GetField(object target, string name) => target?.GetType()
            .GetField(name, All)?.GetValue(target);

        private static bool TryInt(object value, out int result)
        {
            try { result = Convert.ToInt32(value); return true; }
            catch (Exception) { result = 0; return false; }
        }
    }
}
