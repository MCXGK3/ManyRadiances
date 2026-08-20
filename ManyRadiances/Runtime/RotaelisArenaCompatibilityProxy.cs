using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Exact-binary target for PURITY/Sunset ChangeColor methods. Calls are routed to
    /// the active module session so stale/preload scene objects can never be selected.
    /// </summary>
    public static class RotaelisArenaCompatibilityProxy
    {
        private static readonly Dictionary<Assembly, RotaelisArenaSession> Sessions =
            new Dictionary<Assembly, RotaelisArenaSession>();

        internal static void Register(Assembly assembly, RotaelisArenaSession session)
        {
            if (assembly != null && session != null) Sessions[assembly] = session;
        }

        internal static void Unregister(Assembly assembly, RotaelisArenaSession session)
        {
            if (assembly != null && Sessions.TryGetValue(assembly, out RotaelisArenaSession current) &&
                ReferenceEquals(current, session))
                Sessions.Remove(assembly);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ChangeStart(MonoBehaviour source)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (Sessions.TryGetValue(caller, out RotaelisArenaSession session))
                session.ApplyFromModule(source);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void FixedUpdate(MonoBehaviour source)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (Sessions.TryGetValue(caller, out RotaelisArenaSession session))
                session.TickFromModule(source);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void AwayFixedUpdate(MonoBehaviour source)
        {
            Assembly caller = Assembly.GetCallingAssembly();
            if (Sessions.TryGetValue(caller, out RotaelisArenaSession session))
                session.TickCameraZoom(source);
        }

        internal static bool SceneIsReady(Scene scene) =>
            IsBattleScene(scene) && FindInScene(scene, "GG_Arena_Prefab")?.transform.Find("BG/throne") != null &&
            FindInScene(scene, "GG_pillar_top") != null && FindInScene(scene, "Godseeker Crowd") != null;

        internal static GameObject FindInScene(Scene scene, string name)
        {
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(name)) return null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                GameObject match = FindRecursive(root, name);
                if (match != null) return match;
            }
            return null;
        }

        private static GameObject FindRecursive(GameObject candidate, string name)
        {
            if (candidate == null) return null;
            if (string.Equals(candidate.name, name, StringComparison.Ordinal)) return candidate;
            Transform transform = candidate.transform;
            for (int index = 0; index < transform.childCount; index++)
            {
                GameObject match = FindRecursive(transform.GetChild(index).gameObject, name);
                if (match != null) return match;
            }
            return null;
        }

        internal static bool IsBattleScene(Scene scene) =>
            scene.IsValid() && scene.isLoaded && string.Equals(scene.name, "GG_Radiance", StringComparison.Ordinal);
    }

    internal sealed class RotaelisArenaSession
    {
        private readonly ModuleContext _context;
        private readonly Type _changeColorType;
        private readonly bool _purity;
        private readonly List<RendererState> _renderers = new List<RendererState>();
        private readonly List<TransformState> _transforms = new List<TransformState>();
        private readonly List<ActiveState> _activeObjects = new List<ActiveState>();
        private readonly List<GameObject> _gates = new List<GameObject>();
        private int _sceneHandle = -1;
        private bool _applied;
        private tk2dCamera _zoomCamera;
        private float _zoomBaseline;
        private float _zoomLastWritten;
        private float _zoomTimer;
        private bool _zoomCaptured;
        private bool _zoomHasWrite;

        internal RotaelisArenaSession(ModuleContext context, Type changeColorType)
        {
            _context = context;
            _changeColorType = changeColorType;
            _purity = string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase);
        }

        internal int SceneHandle => _sceneHandle;
        internal bool IsAppliedTo(Scene scene) => _applied && scene.IsValid() && scene.handle == _sceneHandle;

        internal void BeginScene(Scene scene)
        {
            if (_sceneHandle == scene.handle) return;
            EndScene();
            _sceneHandle = scene.handle;
        }

        internal bool TryApply(Scene scene, MonoBehaviour source)
        {
            if (!RotaelisArenaCompatibilityProxy.SceneIsReady(scene)) return false;
            BeginScene(scene);
            if (_applied) return true;

            GameObject arena = RotaelisArenaCompatibilityProxy.FindInScene(scene, "GG_Arena_Prefab");
            Transform background = arena?.transform.Find("BG");
            Transform throne = background?.Find("throne");
            GameObject pillar = RotaelisArenaCompatibilityProxy.FindInScene(scene, "GG_pillar_top");
            GameObject crowd = RotaelisArenaCompatibilityProxy.FindInScene(scene, "Godseeker Crowd");
            if (background == null || throne == null || pillar == null || crowd == null) return false;

            ResetModuleLists();
            SetStatic("Started1", true);
            SetStatic("Started2", false);
            SetStatic("Started3", false);
            SetStatic("Timer", 0f);
            SetStatic("UnDone", 0);

            CaptureAndMove(throne, new Vector3(3f, 0f, 0f), new Vector3(0f, 0f, -15f));
            CaptureAndMove(pillar.transform, new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, -15f));
            _activeObjects.Add(new ActiveState(crowd));
            crowd.SetActive(false);
            _activeObjects[_activeObjects.Count - 1].LastValue = false;

            Color haze = ReadColor("Haze1color1", new Color(0.74f, 0.66f, 0.56f, 1f));
            Color pillarColor = ReadColor("Pillarcolor1", new Color(1f, 0.77f, 0.67f, 1f));
            Color ray = new Color(ReadFloat("STcolorR", 1f), ReadFloat("STcolorG", 0.78f),
                ReadFloat("STcolorB", 0.82f), ReadFloat("STcolorA", 0.42f));
            IList clouds = GetStatic("CLOUDS") as IList;
            IList pillars = GetStatic("PILLARS") as IList;

            for (int index = 0; index < background.childCount; index++)
            {
                Transform child = background.GetChild(index);
                GameObject gameObject = child.gameObject;
                if (gameObject.name.Contains("haze") && gameObject.GetComponent<SpriteRenderer>() is SpriteRenderer hazeRenderer)
                {
                    Color target = new Color(ReadFloat("BGcolorR", 0.1f), ReadFloat("BGcolorG", 0.03f),
                        ReadFloat("BGcolorB", 0.14f), hazeRenderer.color.a);
                    if (gameObject.name.Contains("haze2 (1)"))
                    {
                        target = haze;
                        SetStatic("Haze1", gameObject);
                    }
                    if (gameObject.name.Contains("haze2 (5)")) target = new Color(0.5f, 0.8f, 1f, 1f);
                    SetColor(hazeRenderer, target);
                }
                if (gameObject.name.Contains("GG_scenery_0004_17") &&
                    gameObject.GetComponent<SpriteRenderer>() is SpriteRenderer cloudRenderer)
                {
                    SetColor(cloudRenderer, new Color(ReadFloat("CLcolorR", 0.45f),
                        ReadFloat("CLcolorG", 0.28f), ReadFloat("CLcolorB", 0.2f), cloudRenderer.color.a));
                    AddUnique(clouds, gameObject);
                }
                if (gameObject.name.Contains("ray")) SetChildColors(child, ray, null);
                if (gameObject.name.Contains("pillar")) SetChildColors(child, pillarColor, pillars);
            }

            if (_purity) CreatePurityGates(scene);
            _applied = true;
            _context.Log.InfoOnce($"rotaelis.arena.{scene.handle}",
                $"Arena session applied module={_context.Descriptor.Id}, mode={CurrentMode()}, scene={scene.name}/{scene.handle}, " +
                $"source={source?.GetType().FullName ?? "host"}, renderers={_renderers.Count}, gates={_gates.Count}");
            return true;
        }

        internal void ApplyFromModule(MonoBehaviour source)
        {
            Scene scene = USceneManager.GetActiveScene();
            if (RotaelisArenaCompatibilityProxy.IsBattleScene(scene)) TryApply(scene, source);
        }

        internal void TickFromModule(MonoBehaviour source)
        {
            Scene scene = USceneManager.GetActiveScene();
            if (!IsAppliedTo(scene) || source == null || !source.enabled) return;
            bool phase2 = ReadBool("Started2");
            bool phase3 = ReadBool("Started3");
            if (!phase2 && !phase3) return;
            float timer = ReadFloat("Timer", 0f);
            float limit = phase3 ? 6f : 5f;
            if (timer > limit) return;
            timer += Time.deltaTime;
            SetStatic("Timer", timer);
            Color hazeTarget = ReadColor(phase3 ? "Haze1color3" : "Haze1color2", Color.white);
            Color pillarTarget = ReadColor(phase3 ? "Pillarcolor3" : "Pillarcolor2", Color.white);
            float hazeDivisor = phase3 ? 30f : 25f;
            UpdateTrackedColor(GetStatic("Haze1") as GameObject, hazeTarget, hazeDivisor);
            foreach (object value in GetStatic("PILLARS") as IList ?? Array.Empty<object>())
                UpdateTrackedColor(value as GameObject, pillarTarget, 25f);
        }

        internal void TickCameraZoom(MonoBehaviour source)
        {
            Scene scene = USceneManager.GetActiveScene();
            if (source == null || !source.enabled || scene.handle != _sceneHandle ||
                !RotaelisArenaCompatibilityProxy.IsBattleScene(scene)) return;
            tk2dCamera camera = source.GetComponent<tk2dCamera>();
            if (camera == null) return;
            if (!_zoomCaptured || _zoomCamera != camera)
            {
                _zoomCamera = camera;
                _zoomBaseline = camera.ZoomFactor;
                _zoomLastWritten = camera.ZoomFactor;
                _zoomTimer = 0f;
                _zoomCaptured = true;
                _zoomHasWrite = false;
            }
            else if (_zoomHasWrite && !Mathf.Approximately(camera.ZoomFactor, _zoomLastWritten))
            {
                source.enabled = false;
                _context.Log.InfoOnce($"rotaelis.zoom.external.{scene.handle}",
                    $"Stopped arena zoom after an external camera write; preserved ZoomFactor={camera.ZoomFactor}");
                return;
            }

            if (_zoomTimer > 4f)
            {
                source.enabled = false;
                return;
            }
            _zoomTimer += Time.deltaTime;
            float target = _purity ? 0.65f : 0.75f;
            float speed = (camera.ZoomFactor - target) / 20f * Time.deltaTime / 0.02f;
            camera.ZoomFactor -= speed;
            _zoomLastWritten = camera.ZoomFactor;
            _zoomHasWrite = true;
        }

        internal void EndScene()
        {
            RestoreCameraZoom();
            foreach (RendererState state in _renderers) state.RestoreIfOwned();
            foreach (TransformState state in _transforms) state.RestoreIfOwned();
            foreach (ActiveState state in _activeObjects) state.RestoreIfOwned();
            foreach (GameObject gate in _gates)
                if (gate != null) UnityEngine.Object.Destroy(gate);
            _renderers.Clear();
            _transforms.Clear();
            _activeObjects.Clear();
            _gates.Clear();
            ResetModuleLists();
            SetStatic("Haze1", null);
            SetStatic("Started1", false);
            SetStatic("Started2", false);
            SetStatic("Started3", false);
            SetStatic("Timer", 0f);
            _sceneHandle = -1;
            _applied = false;
        }

        private void RestoreCameraZoom()
        {
            if (_zoomCaptured && _zoomCamera != null && _zoomHasWrite &&
                Mathf.Approximately(_zoomCamera.ZoomFactor, _zoomLastWritten))
                _zoomCamera.ZoomFactor = _zoomBaseline;
            _zoomCamera = null;
            _zoomCaptured = false;
            _zoomHasWrite = false;
            _zoomTimer = 0f;
        }

        private void CreatePurityGates(Scene scene)
        {
            Type entryType = _context.Assembly.GetType(_context.Manifest.EntryType, false);
            GameObject prefab = entryType?.GetField("GATE_Prefab",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as GameObject;
            if (prefab == null) return;
            CreateGate(prefab, scene, new Vector3(75.234f, 16.8705f, 0.1591f), 0f, "PurityGate.Left");
            CreateGate(prefab, scene, new Vector3(45.5522f, 16.8705f, 0.1591f), 180f, "PurityGate.Right");
        }

        private void CreateGate(GameObject prefab, Scene scene, Vector3 position, float angle, string name)
        {
            GameObject gate = UnityEngine.Object.Instantiate(prefab, position, Quaternion.Euler(0f, 0f, angle));
            gate.name = "ManyRadiances." + name;
            USceneManager.MoveGameObjectToScene(gate, scene);
            gate.SetActive(true);
            _gates.Add(_context.Lifetime.TrackOwnedObject(gate));
        }

        private void CaptureAndMove(Transform target, Vector3 positionDelta, Vector3 rotationDelta)
        {
            TransformState state = new TransformState(target);
            _transforms.Add(state);
            target.position = state.OriginalPosition + positionDelta;
            target.eulerAngles = state.OriginalEuler + rotationDelta;
            state.CaptureLast();
        }

        private void SetChildColors(Transform root, Color color, IList tracked)
        {
            for (int index = 0; index < root.childCount; index++)
            {
                GameObject child = root.GetChild(index).gameObject;
                if (!(child.GetComponent<SpriteRenderer>() is SpriteRenderer renderer)) continue;
                SetColor(renderer, color);
                AddUnique(tracked, child);
            }
        }

        private void SetColor(SpriteRenderer renderer, Color color)
        {
            RendererState state = new RendererState(renderer);
            _renderers.Add(state);
            renderer.color = color;
            state.LastValue = color;
        }

        private void UpdateTrackedColor(GameObject gameObject, Color target, float divisor)
        {
            if (gameObject == null || gameObject.scene.handle != _sceneHandle ||
                !(gameObject.GetComponent<SpriteRenderer>() is SpriteRenderer renderer)) return;
            renderer.color += (target - renderer.color) / divisor * Time.deltaTime / 0.02f;
            RendererState state = _renderers.Find(value => value.Renderer == renderer);
            if (state != null) state.LastValue = renderer.color;
        }

        private void ResetModuleLists()
        {
            ClearList(GetStatic("CLOUDS") as IList);
            ClearList(GetStatic("PILLARS") as IList);
        }

        private static void ClearList(IList list)
        {
            if (list != null && !list.IsFixedSize && !list.IsReadOnly) list.Clear();
        }

        private static void AddUnique(IList list, object value)
        {
            if (list != null && value != null && !list.Contains(value)) list.Add(value);
        }

        private object GetStatic(string name) => _changeColorType?.GetField(name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
        private void SetStatic(string name, object value) => _changeColorType?.GetField(name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, value);
        private float ReadFloat(string name, float fallback) => GetStatic(name) is float value ? value : fallback;
        private bool ReadBool(string name) => GetStatic(name) is bool value && value;
        private Color ReadColor(string name, Color fallback) => GetStatic(name) is Color value ? value : fallback;
        private string CurrentMode() => _context.CurrentLoadout?.GetMode(_context.Descriptor.Id) ?? "normal";

        private sealed class RendererState
        {
            internal RendererState(SpriteRenderer renderer) { Renderer = renderer; OriginalValue = renderer.color; LastValue = renderer.color; }
            internal SpriteRenderer Renderer { get; }
            internal Color OriginalValue { get; }
            internal Color LastValue { get; set; }
            internal void RestoreIfOwned() { if (Renderer != null && Approximately(Renderer.color, LastValue)) Renderer.color = OriginalValue; }
        }

        private sealed class TransformState
        {
            internal TransformState(Transform transform) { Transform = transform; OriginalPosition = transform.position; OriginalEuler = transform.eulerAngles; }
            internal Transform Transform { get; }
            internal Vector3 OriginalPosition { get; }
            internal Vector3 OriginalEuler { get; }
            private Vector3 LastPosition { get; set; }
            private Vector3 LastEuler { get; set; }
            internal void CaptureLast() { LastPosition = Transform.position; LastEuler = Transform.eulerAngles; }
            internal void RestoreIfOwned() { if (Transform != null && Approximately(Transform.position, LastPosition) && Approximately(Transform.eulerAngles, LastEuler)) { Transform.position = OriginalPosition; Transform.eulerAngles = OriginalEuler; } }
        }

        private sealed class ActiveState
        {
            internal ActiveState(GameObject gameObject) { GameObject = gameObject; OriginalValue = gameObject.activeSelf; LastValue = gameObject.activeSelf; }
            internal GameObject GameObject { get; }
            internal bool OriginalValue { get; }
            internal bool LastValue { get; set; }
            internal void RestoreIfOwned() { if (GameObject != null && GameObject.activeSelf == LastValue) GameObject.SetActive(OriginalValue); }
        }

        private static bool Approximately(Color left, Color right) =>
            Mathf.Abs(left.r - right.r) < 0.001f && Mathf.Abs(left.g - right.g) < 0.001f &&
            Mathf.Abs(left.b - right.b) < 0.001f && Mathf.Abs(left.a - right.a) < 0.001f;
        private static bool Approximately(Vector3 left, Vector3 right) => (left - right).sqrMagnitude < 0.0001f;
    }
}
