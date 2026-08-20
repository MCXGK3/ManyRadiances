using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public sealed class PreloadBroker : IDisposable
    {
        private readonly ModuleCatalog _catalog;
        private readonly RuntimeLog _log;
        private readonly Dictionary<string, Dictionary<string, GameObject>> _baseline =
            new Dictionary<string, Dictionary<string, GameObject>>(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, Dictionary<string, GameObject>>> _moduleClones =
            new Dictionary<string, Dictionary<string, Dictionary<string, GameObject>>>(StringComparer.OrdinalIgnoreCase);
        private bool _captured;

        public PreloadBroker(ModuleCatalog catalog, RuntimeLog log)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public List<(string, string)> GetRequestedPreloads()
        {
            return _catalog.Modules
                .Where(module => module.IsUsable)
                .SelectMany(module => module.Manifest.Preloads ?? new List<ModulePreload>())
                .Select(preload => (preload.Scene, preload.ObjectName))
                .Distinct()
                .OrderBy(preload => preload.Scene, StringComparer.Ordinal)
                .ThenBy(preload => preload.ObjectName, StringComparer.Ordinal)
                .ToList();
        }

        public void Capture(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            if (_captured)
            {
                _log.Warn("Preload baseline was already captured; ignoring duplicate Initialize payload");
                return;
            }
            _captured = true;
            if (preloadedObjects != null)
            {
                foreach (KeyValuePair<string, Dictionary<string, GameObject>> scene in preloadedObjects)
                    _baseline[scene.Key] = new Dictionary<string, GameObject>(scene.Value, StringComparer.Ordinal);
            }

            foreach ((string scene, string objectName) in GetRequestedPreloads())
                if (!_baseline.TryGetValue(scene, out Dictionary<string, GameObject> objects) ||
                    !objects.TryGetValue(objectName, out GameObject value) || value == null)
                    _log.Error($"Preload missing from Modding API payload: {scene}/{objectName}");
            _log.Info($"Captured {_baseline.Sum(scene => scene.Value.Count)} clean preload baseline object(s)");
        }

        public Dictionary<string, Dictionary<string, GameObject>> Assign(ModuleContext context)
        {
            if (!_captured)
                throw new InvalidOperationException("PreloadBroker has not captured the startup preload payload");
            if (_moduleClones.TryGetValue(context.Descriptor.Id, out Dictionary<string, Dictionary<string, GameObject>> existing))
            {
                context.Preloads = existing;
                TrackAsSharedPreloads(context, existing);
                return existing;
            }

            Dictionary<string, Dictionary<string, GameObject>> result =
                new Dictionary<string, Dictionary<string, GameObject>>(StringComparer.Ordinal);
            foreach (ModulePreload preload in context.Manifest.Preloads ?? new List<ModulePreload>())
            {
                if (!_baseline.TryGetValue(preload.Scene, out Dictionary<string, GameObject> sourceScene) ||
                    !sourceScene.TryGetValue(preload.ObjectName, out GameObject source) || source == null)
                    continue;
                if (!result.TryGetValue(preload.Scene, out Dictionary<string, GameObject> targetScene))
                {
                    targetScene = new Dictionary<string, GameObject>(StringComparer.Ordinal);
                    result[preload.Scene] = targetScene;
                }
                if (targetScene.ContainsKey(preload.ObjectName)) continue;

                GameObject clone = UObject.Instantiate(source);
                clone.name = source.name;
                UObject.DontDestroyOnLoad(clone);
                clone.SetActive(false);
                targetScene[preload.ObjectName] = clone;
            }

            _moduleClones[context.Descriptor.Id] = result;
            context.Preloads = result;
            TrackAsSharedPreloads(context, result);
            context.Log.Info($"Prepared {result.Sum(scene => scene.Value.Count)} private preload clone(s)");
            return result;
        }

        public void Quiesce(ModuleContext context)
        {
            if (context?.Preloads == null) return;
            foreach (GameObject clone in context.Preloads.Values.SelectMany(scene => scene.Values))
                if (clone != null)
                    clone.SetActive(false);
        }

        public void Dispose()
        {
            foreach (GameObject clone in _moduleClones.Values
                         .SelectMany(module => module.Values)
                         .SelectMany(scene => scene.Values))
                if (clone != null) UObject.Destroy(clone);
            foreach (GameObject baseline in _baseline.Values.SelectMany(scene => scene.Values))
                if (baseline != null) UObject.Destroy(baseline);
            _moduleClones.Clear();
            _baseline.Clear();
        }

        private static void TrackAsSharedPreloads(
            ModuleContext context,
            Dictionary<string, Dictionary<string, GameObject>> preloads)
        {
            foreach (GameObject clone in preloads.Values.SelectMany(scene => scene.Values))
                if (clone != null)
                    context.Lifetime.TrackDdol(clone, DdolOwnership.SharedPreload, "private preload clone");
        }
    }
}
