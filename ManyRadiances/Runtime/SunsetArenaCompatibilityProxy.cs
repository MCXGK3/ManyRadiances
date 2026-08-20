using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public static class SunsetArenaCompatibilityProxy
    {
        private static readonly HashSet<string> ReportedScenes =
            new HashSet<string>(StringComparer.Ordinal);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ChangeStart(MonoBehaviour source)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (source == null) return;
            Type type = source.GetType();
            SetStatic(type, "Started1", true);
            SetStatic(type, "Started2", false);
            SetStatic(type, "Started3", false);
            SetStatic(type, "UnDone", 0);
            if (!string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                    "GG_Radiance", StringComparison.Ordinal)) return;

            GameObject arena = GameObject.Find("GG_Arena_Prefab");
            Transform background = arena?.transform.Find("BG");
            Transform throne = background?.Find("throne");
            GameObject pillarTop = GameObject.Find("GG_pillar_top");
            GameObject crowd = FindSceneObject("Godseeker Crowd");
            if (background == null || throne == null || pillarTop == null || crowd == null) return;

            bool firstApplication = crowd.activeSelf;
            if (firstApplication)
            {
                throne.position += new Vector3(3f, 0f, 0f);
                throne.eulerAngles += new Vector3(0f, 0f, -15f);
                pillarTop.transform.position += new Vector3(1f, 0f, 0f);
                pillarTop.transform.eulerAngles += new Vector3(0f, 0f, -15f);
                crowd.SetActive(false);
            }

            IList clouds = GetStatic(type, "CLOUDS") as IList;
            IList pillars = GetStatic(type, "PILLARS") as IList;
            Color hazeColor = ReadColor(type, "Haze1color1", new Color(0.74f, 0.66f, 0.56f, 1f));
            Color pillarColor = ReadColor(type, "Pillarcolor1", new Color(1f, 0.77f, 0.67f, 1f));
            float bgR = ReadFloat(type, "BGcolorR", 0.1f);
            float bgG = ReadFloat(type, "BGcolorG", 0.03f);
            float bgB = ReadFloat(type, "BGcolorB", 0.14f);
            float cloudR = ReadFloat(type, "CLcolorR", 0.45f);
            float cloudG = ReadFloat(type, "CLcolorG", 0.28f);
            float cloudB = ReadFloat(type, "CLcolorB", 0.2f);
            Color rayColor = new Color(ReadFloat(type, "STcolorR", 1f),
                ReadFloat(type, "STcolorG", 0.78f), ReadFloat(type, "STcolorB", 0.82f),
                ReadFloat(type, "STcolorA", 0.42f));

            foreach (Transform child in background)
            {
                GameObject gameObject = child.gameObject;
                if (gameObject.name.Contains("haze"))
                {
                    SpriteRenderer renderer = gameObject.GetComponent<SpriteRenderer>();
                    if (renderer != null)
                    {
                        renderer.color = new Color(bgR, bgG, bgB, renderer.color.a);
                        if (gameObject.name.Contains("haze2 (1)"))
                        {
                            renderer.color = hazeColor;
                            SetStatic(type, "Haze1", gameObject);
                        }
                        if (gameObject.name.Contains("haze2 (5)")) renderer.color = new Color(0.5f, 0.8f, 1f, 1f);
                    }
                }
                if (gameObject.name.Contains("GG_scenery_0004_17"))
                {
                    SpriteRenderer renderer = gameObject.GetComponent<SpriteRenderer>();
                    if (renderer != null)
                    {
                        renderer.color = new Color(cloudR, cloudG, cloudB, renderer.color.a);
                        AddUnique(clouds, gameObject);
                    }
                }
                if (gameObject.name.Contains("ray"))
                    SetChildRendererColors(child, rayColor, null);
                if (gameObject.name.Contains("pillar"))
                    SetChildRendererColors(child, pillarColor, pillars);
            }

            string key = caller.FullName + ":" +
                         UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (ReportedScenes.Add(key))
                Log(caller, $"Applied null-safe Sunset arena initialization; moved={firstApplication}");
        }

        private static void SetChildRendererColors(Transform root, Color color, IList tracked)
        {
            foreach (Transform child in root)
            {
                SpriteRenderer renderer = child.GetComponent<SpriteRenderer>();
                if (renderer == null) continue;
                renderer.color = color;
                AddUnique(tracked, child.gameObject);
            }
        }

        private static void AddUnique(IList list, object value)
        {
            if (list == null || value == null || list.Contains(value)) return;
            list.Add(value);
        }

        private static GameObject FindSceneObject(string name) =>
            Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(candidate =>
                candidate != null && candidate.scene.IsValid() && candidate.scene.isLoaded &&
                string.Equals(candidate.name, name, StringComparison.Ordinal));

        private static object GetStatic(Type type, string name) =>
            type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);

        private static void SetStatic(Type type, string name, object value) =>
            type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, value);

        private static float ReadFloat(Type type, string name, float fallback) =>
            GetStatic(type, name) is float value ? value : fallback;

        private static Color ReadColor(Type type, string name, Color fallback) =>
            GetStatic(type, name) is Color value ? value : fallback;

        private static void Log(Assembly assembly, string message)
        {
            if (ModuleLifetimeRegistry.TryGetScope(assembly, out ModuleLifetimeScope scope))
                scope.Log.Info(message);
            else Modding.Logger.Log("[ManyRadiances] " + message);
        }
    }
}
