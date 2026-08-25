using Mono.Cecil;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    public sealed class RadianceStatueController : IDisposable
    {
        private const string Workshop = "GG_Workshop";
        private readonly ModuleCatalog _catalog;
        private readonly LoadoutManager _loadouts;
        private readonly SwitchCoordinator _switcher;
        private readonly RadianceAppearanceArbiter _appearance;
        private readonly RuntimeLog _log;
        private StatueSnapshot _snapshot;
        private GameObject _haloRoot;
        private Sprite[] _purityHalos;
        private Texture2D[] _purityTextures;
        private bool _started;
        private string _lastBlockedDreamToggle;
        private string _appliedFingerprint;

        public RadianceStatueController(
            ModuleCatalog catalog,
            LoadoutManager loadouts,
            SwitchCoordinator switcher,
            RadianceAppearanceArbiter appearance,
            RuntimeLog log)
        {
            _catalog = catalog;
            _loadouts = loadouts;
            _switcher = switcher;
            _appearance = appearance;
            _log = log;
        }

        public void Start()
        {
            if (_started) return;
            _started = true;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += SceneLoaded;
            On.BossStatueDreamToggle.OnTriggerEnter2D += BlockManagedDreamToggle;
            RefreshNow();
        }

        public void Dispose()
        {
            if (_started)
            {
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= SceneLoaded;
                On.BossStatueDreamToggle.OnTriggerEnter2D -= BlockManagedDreamToggle;
            }
            _started = false;
            RestorePreview();
            DestroyPurityAssets();
        }

        public bool TryGetSelection(out ModuleDescriptor module, out string mode)
        {
            if (!_loadouts.HostEnabled)
            {
                module = null;
                mode = null;
                return false;
            }
            bool workshop = string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                Workshop, StringComparison.Ordinal);
            ModuleDescriptor selected = workshop ? PendingManagedModule() : ActiveManagedModule();
            module = selected;
            bool active = selected != null && _switcher.ActiveModules.Any(value =>
                string.Equals(value.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
            mode = selected == null ? null : workshop
                ? _loadouts.Pending.GetMode(selected.Id)
                : active ? _switcher.GetAppliedMode(selected.Id) : null;
            return module != null;
        }

        public void RefreshNow()
        {
            Scene scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!string.Equals(scene.name, Workshop, StringComparison.Ordinal)) return;
            GameObject statue = RotaelisArenaCompatibilityProxy.FindInScene(scene, "GG_Statue_Radiance");
            if (statue == null) return;
            EnsureSnapshot(statue);

            if (!_loadouts.HostEnabled)
            {
                string disabledFingerprint = $"{scene.handle}:{statue.GetInstanceID()}:host-disabled";
                if (string.Equals(_appliedFingerprint, disabledFingerprint, StringComparison.Ordinal)) return;
                _snapshot.Restore();
                DestroyHaloPreview();
                _appliedFingerprint = disabledFingerprint;
                _log.InfoOnce("statue.preview." + disabledFingerprint,
                    "ManyRadiances is disabled; restored the workshop statue and released preview ownership");
                return;
            }

            ModuleDescriptor module = PendingManagedModule();
            string mode = module == null ? "vanilla" : _loadouts.Pending.GetMode(module.Id) ?? "normal";
            RadianceAppearanceMode appearanceMode = _appearance.EffectiveMode;
            string fingerprint = $"{scene.handle}:{statue.GetInstanceID()}:{module?.Id ?? "vanilla"}:{mode}:" +
                                 $"{appearanceMode}:{_appearance.SelectionFingerprint}";
            if (string.Equals(_appliedFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)) return;

            _snapshot.Restore();
            DestroyHaloPreview();
            if (appearanceMode == RadianceAppearanceMode.Vanilla ||
                appearanceMode == RadianceAppearanceMode.Module && module == null)
            {
                _appliedFingerprint = fingerprint;
                _log.InfoOnce("statue.preview." + fingerprint, "Restored vanilla Radiance statue preview");
                return;
            }

            if (appearanceMode == RadianceAppearanceMode.Module)
                ApplyManagedVisual(statue, module.Id, mode);
            else
            {
                GameObject mesh = RotaelisArenaCompatibilityProxy.FindInScene(scene, "GG_statues_0006_5 (1)");
                _appearance.ApplyStatue(mesh?.GetComponent<SpriteRenderer>());
            }
            _snapshot.CaptureLastWritten();
            _appliedFingerprint = fingerprint;
            if (!_snapshot.LogicalFieldsUnchanged())
                _log.WarnLimited("statue.logical-mutation." + scene.handle,
                    "Radiance statue logical fields changed during a visual-only preview; no logical value was restored");
            string previewSource = PreviewSourceName(appearanceMode, module?.Id);
            _log.InfoOnce("statue.preview." + fingerprint,
                $"Applied immediate statue preview: source={previewSource}; mode={mode}; fingerprint={fingerprint}");
        }

        internal static string PreviewSourceName(RadianceAppearanceMode appearanceMode, string moduleId) =>
            appearanceMode == RadianceAppearanceMode.RadianceSkin
                ? "radiance-skin"
                : moduleId ?? "vanilla";

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _snapshot = null;
            _haloRoot = null;
            _lastBlockedDreamToggle = null;
            _appliedFingerprint = null;
            if (!string.Equals(scene.name, Workshop, StringComparison.Ordinal)) return;
            RefreshNow();
            if (GameManager.instance != null)
                GameManager.instance.StartCoroutine(RefreshDelayed());
        }

        private IEnumerator RefreshDelayed()
        {
            yield return null;
            yield return null;
            RefreshNow();
        }

        private ModuleDescriptor PendingManagedModule()
        {
            if (!_loadouts.HostEnabled) return null;
            ModuleDescriptor module = _catalog.Find(_loadouts.Pending.BaseModuleId);
            return IsManaged(module) ? module : null;
        }

        private ModuleDescriptor ActiveManagedModule() => _loadouts.HostEnabled
            ? _switcher.ActiveModules.FirstOrDefault(IsManaged)
            : null;

        private static bool IsManaged(ModuleDescriptor module) =>
            string.Equals(module?.Manifest?.Adapter, "rotaelisRadiance", StringComparison.OrdinalIgnoreCase);

        private void BlockManagedDreamToggle(
            On.BossStatueDreamToggle.orig_OnTriggerEnter2D orig,
            BossStatueDreamToggle self,
            Collider2D collision)
        {
            BossStatue statue = ResolveStatue(self);
            ModuleDescriptor selected = PendingManagedModule();
            bool ownsRadianceSelection = string.Equals(
                                              UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Workshop,
                                              StringComparison.Ordinal) &&
                                          selected != null &&
                                          string.Equals(statue?.gameObject?.name, "GG_Statue_Radiance",
                                              StringComparison.Ordinal);
            if (!ownsRadianceSelection)
            {
                if (string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Workshop,
                        StringComparison.Ordinal) &&
                    string.Equals(statue?.gameObject?.name, "GG_Statue_Radiance", StringComparison.Ordinal) &&
                    selected == null && _snapshot != null)
                    RestorePreview();
                orig(self, collision);
                return;
            }

            string mode = _loadouts.Pending.GetMode(selected.Id) ?? "normal";
            string key = selected.Id + ":" + mode;
            if (!string.Equals(_lastBlockedDreamToggle, key, StringComparison.OrdinalIgnoreCase))
            {
                _lastBlockedDreamToggle = key;
                _log.Info($"Blocked native Radiance dream-nail toggle; options own selection " +
                          $"module={selected.Id}; mode={mode}");
            }
            RefreshNow(); // fingerprinted no-op in the common repeated-collider case
        }

        private static BossStatue ResolveStatue(BossStatueDreamToggle toggle)
        {
            if (toggle == null) return null;
            BossStatue parent = toggle.GetComponentInParent<BossStatue>();
            if (parent != null) return parent;
            FieldInfo field = typeof(BossStatueDreamToggle).GetField("bossStatue",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            object value = field?.GetValue(toggle);
            if (value is BossStatue statue) return statue;
            if (value is GameObject gameObject) return gameObject.GetComponent<BossStatue>();
            if (value is Component component) return component.GetComponent<BossStatue>();
            return null;
        }

        private void EnsureSnapshot(GameObject statue)
        {
            if (_snapshot != null && _snapshot.StatueId == statue.GetInstanceID()) return;
            Transform dreamSwitch = statue.transform.Find("dream_version_switch");
            Transform lit = dreamSwitch?.Find("lit_pieces");
            Transform baseGlow = lit?.Find("Base Glow");
            ParticleSystem particles = dreamSwitch?.Find("Statue Pt")?.GetComponent<ParticleSystem>();
            Scene scene = statue.scene;
            GameObject originalMesh = RotaelisArenaCompatibilityProxy.FindInScene(
                scene, "GG_statues_0006_5 (1)");
            _appearance.RestoreStatueBaseline(originalMesh?.GetComponent<SpriteRenderer>());
            GameObject plaque = statue.transform.Find("Base/Plaque")?.gameObject;
            _snapshot = new StatueSnapshot(
                statue, dreamSwitch?.gameObject, lit?.gameObject,
                FindObject(dreamSwitch, "GG_statue_plinth_dream"),
                FindObject(dreamSwitch, "GG_statue_plinth_orb_off"),
                originalMesh, plaque,
                particles,
                new[]
                {
                    originalMesh?.GetComponent<SpriteRenderer>(),
                    FindRenderer(lit, "haze"), FindRenderer(lit, "plinth_glow"),
                    FindRenderer(lit, "dream_glowy_guy")
                },
                new[]
                {
                    lit, dreamSwitch?.Find("GG_statue_plinth_dream"),
                    dreamSwitch?.Find("GG_statue_plinth_orb_off"), baseGlow, particles?.transform
                },
                baseGlow?.GetComponent<tk2dSprite>());
            _appliedFingerprint = null;
        }

        private void ApplyManagedVisual(GameObject statue, string moduleId, string mode)
        {
            Transform dreamSwitch = statue.transform.Find("dream_version_switch");
            Transform lit = dreamSwitch?.Find("lit_pieces");
            if (dreamSwitch == null || lit == null) return;
            bool hard = string.Equals(mode, "hard", StringComparison.OrdinalIgnoreCase);
            dreamSwitch.gameObject.SetActive(true);
            SetActive(dreamSwitch, "GG_statue_plinth_dream", true);
            SetActive(dreamSwitch, "GG_statue_plinth_orb_off", true);
            lit.gameObject.SetActive(true);

            if (string.Equals(moduleId, "purity-radiance", StringComparison.OrdinalIgnoreCase))
            {
                ApplyPurityStatuePlacement(statue, dreamSwitch, lit);
                SetColor(lit, "haze", new Color(1f, 0.26f, 0.20f, 1f));
                SetColor(lit, "plinth_glow", new Color(1f, 0.67f, 0.71f, 1f));
                SetColor(lit, "dream_glowy_guy", Color.white);
                CreatePurityHaloPreview(moduleId, hard, FindRenderer(lit, "dream_glowy_guy"));
            }
            else
            {
                SetColor(lit, "haze", new Color(1f, 0.45f, 0.71f, 1f));
                SetColor(lit, "plinth_glow", new Color(1f, 0.67f, 0.71f, 1f));
                SetColor(lit, "dream_glowy_guy", new Color(1f, 0.87f, 1f, 1f));
            }

            ParticleSystem particles = dreamSwitch.Find("Statue Pt")?.GetComponent<ParticleSystem>();
            if (particles != null)
            {
                ParticleSystem.MainModule main = particles.main;
                main.startColor = string.Equals(moduleId, "purity-radiance", StringComparison.OrdinalIgnoreCase)
                    ? Color.white
                    : new Color(1f, 0.68f, 0.56f, 1f);
            }
        }

        private static void ApplyPurityStatuePlacement(GameObject statue, Transform dreamSwitch, Transform lit)
        {
            SetActive(dreamSwitch, "GG_statue_plinth_dream", false);
            GameObject originalMesh = RotaelisArenaCompatibilityProxy.FindInScene(
                statue.scene, "GG_statues_0006_5 (1)");
            if (originalMesh != null) originalMesh.SetActive(false);
            GameObject plaque = statue.transform.Find("Base/Plaque")?.gameObject;
            if (plaque != null) plaque.SetActive(false);

            Vector3 delta = new Vector3(247.24f, 35.89f, 0.24f) - dreamSwitch.position;
            foreach (Transform visual in new[]
                     {
                         lit, dreamSwitch.Find("GG_statue_plinth_dream"),
                         dreamSwitch.Find("GG_statue_plinth_orb_off")
                     })
                if (visual != null) visual.position += delta;
            Transform baseGlow = lit?.Find("Base Glow");
            if (baseGlow != null)
            {
                baseGlow.position = new Vector3(249.9916f, 36.0137f, 2.51f);
                tk2dSprite sprite = baseGlow.GetComponent<tk2dSprite>();
                if (sprite != null) sprite.color = new Color(0.85f, 0.85f, 1f, 1f);
            }
            Transform particles = dreamSwitch.Find("Statue Pt");
            if (particles == null) return;
            particles.position = new Vector3(249.9916f, 36.0137f, 2.51f);
            particles.localScale = new Vector3(3.7f, 1.1f, 1f);
        }

        private void CreatePurityHaloPreview(string moduleId, bool hard, SpriteRenderer materialSource)
        {
            if (!EnsurePurityAssets(moduleId)) return;
            _haloRoot = new GameObject("ManyRadiances.PurityStatuePreview");
            _haloRoot.transform.position = new Vector3(250.03f, 40.57f, 2.77f);
            for (int index = 0; index < _purityHalos.Length; index++)
            {
                GameObject layer = new GameObject("Halo" + index);
                layer.transform.SetParent(_haloRoot.transform, false);
                SpriteRenderer renderer = layer.AddComponent<SpriteRenderer>();
                renderer.sprite = _purityHalos[index];
                renderer.color = new Color(1f, 1f, 1f, hard ? 1f : index == 0 ? 0.7f : 0.45f);
                if (materialSource != null)
                {
                    renderer.sharedMaterial = materialSource.sharedMaterial;
                    renderer.sortingLayerID = materialSource.sortingLayerID;
                    renderer.sortingOrder = materialSource.sortingOrder + 1 + index;
                }
                StatueHaloSpinner spinner = layer.AddComponent<StatueHaloSpinner>();
                spinner.Speed = (hard ? -28f : -14f) * (index == 0 ? 1f : -0.55f);
            }
        }

        private bool EnsurePurityAssets(string moduleId)
        {
            if (_purityHalos != null) return true;
            ModuleDescriptor descriptor = _catalog.Find(moduleId);
            if (descriptor?.IsUsable != true || !File.Exists(descriptor.SourceAssemblyPath)) return false;
            try
            {
                List<Texture2D> textures = new List<Texture2D>();
                List<Sprite> sprites = new List<Sprite>();
                using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(descriptor.SourceAssemblyPath))
                foreach (string name in new[] { "PURITY.Resources.Halo0.png", "PURITY.Resources.Halo1.png" })
                {
                    EmbeddedResource resource = assembly.MainModule.Resources
                        .OfType<EmbeddedResource>().First(value => value.Name == name);
                    byte[] bytes;
                    using (Stream stream = resource.GetResourceStream())
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        bytes = buffer.ToArray();
                    }
                    Texture2D texture = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                    if (!texture.LoadImage(bytes)) throw new InvalidDataException("Could not decode " + name);
                    texture.name = name;
                    textures.Add(texture);
                    sprites.Add(Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), 64f));
                }
                _purityTextures = textures.ToArray();
                _purityHalos = sprites.ToArray();
                _log.Info("Loaded exact PURITY Halo0/Halo1 resources for host-owned statue preview");
                return true;
            }
            catch (Exception exception)
            {
                _log.Error("Load exact PURITY statue resources: " + exception);
                return false;
            }
        }

        private void RestorePreview()
        {
            _snapshot?.Restore();
            DestroyHaloPreview();
            _snapshot = null;
            _appliedFingerprint = null;
        }

        private void DestroyHaloPreview()
        {
            if (_haloRoot != null) UObject.Destroy(_haloRoot);
            _haloRoot = null;
        }

        private void DestroyPurityAssets()
        {
            foreach (Sprite sprite in _purityHalos ?? Array.Empty<Sprite>()) if (sprite != null) UObject.Destroy(sprite);
            foreach (Texture2D texture in _purityTextures ?? Array.Empty<Texture2D>()) if (texture != null) UObject.Destroy(texture);
            _purityHalos = null;
            _purityTextures = null;
        }

        private static GameObject FindObject(Transform root, string path) => root?.Find(path)?.gameObject;
        private static SpriteRenderer FindRenderer(Transform root, string path) => root?.Find(path)?.GetComponent<SpriteRenderer>();
        private static void SetActive(Transform root, string path, bool value) { GameObject target = FindObject(root, path); if (target != null) target.SetActive(value); }
        private static void SetColor(Transform root, string path, Color value) { SpriteRenderer renderer = FindRenderer(root, path); if (renderer != null) renderer.color = value; }

        private sealed class StatueSnapshot
        {
            private readonly ActiveSnapshot[] _objects;
            private readonly RendererSnapshot[] _renderers;
            private readonly TransformSnapshot[] _transforms;
            private readonly Tk2dColorSnapshot _baseGlow;
            private readonly ParticleColorSnapshot _particles;
            private readonly StatueLogicalFingerprint _logicalBaseline;

            public StatueSnapshot(GameObject statue, GameObject dreamSwitch, GameObject lit, GameObject plinth,
                GameObject orb, GameObject originalMesh, GameObject plaque, ParticleSystem particles,
                SpriteRenderer[] renderers,
                Transform[] transforms, tk2dSprite baseGlow)
            {
                StatueId = statue.GetInstanceID();
                _objects = new[] { dreamSwitch, lit, plinth, orb, originalMesh, plaque }
                    .Where(value => value != null).Select(value => new ActiveSnapshot(value)).ToArray();
                _renderers = renderers.Where(value => value != null)
                    .Select(value => new RendererSnapshot(value)).ToArray();
                _transforms = transforms.Where(value => value != null)
                    .Select(value => new TransformSnapshot(value)).ToArray();
                _baseGlow = baseGlow == null ? null : new Tk2dColorSnapshot(baseGlow);
                _particles = particles == null ? null : new ParticleColorSnapshot(particles);
                _logicalBaseline = new StatueLogicalFingerprint(statue);
            }

            public int StatueId { get; }

            public void CaptureLastWritten()
            {
                foreach (ActiveSnapshot value in _objects) value.CaptureLast();
                foreach (RendererSnapshot value in _renderers) value.CaptureLast();
                foreach (TransformSnapshot value in _transforms) value.CaptureLast();
                _baseGlow?.CaptureLast();
                _particles?.CaptureLast();
            }

            public void Restore()
            {
                foreach (ActiveSnapshot value in _objects) value.RestoreIfOwned();
                foreach (RendererSnapshot value in _renderers) value.RestoreIfOwned();
                foreach (TransformSnapshot value in _transforms) value.RestoreIfOwned();
                _baseGlow?.RestoreIfOwned();
                _particles?.RestoreIfOwned();
            }

            public bool LogicalFieldsUnchanged() => _logicalBaseline.EqualsCurrent();
        }

        private sealed class TransformSnapshot
        {
            private readonly Transform _transform;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly Vector3 _localScale;
            private Vector3 _lastPosition;
            private Quaternion _lastRotation;
            private Vector3 _lastScale;

            public TransformSnapshot(Transform transform)
            {
                _transform = transform;
                _position = transform.position;
                _rotation = transform.rotation;
                _localScale = transform.localScale;
                CaptureLast();
            }

            public void CaptureLast()
            {
                if (_transform == null) return;
                _lastPosition = _transform.position;
                _lastRotation = _transform.rotation;
                _lastScale = _transform.localScale;
            }

            public void RestoreIfOwned()
            {
                if (_transform == null || !Approximately(_transform.position, _lastPosition) ||
                    Quaternion.Angle(_transform.rotation, _lastRotation) > 0.01f ||
                    !Approximately(_transform.localScale, _lastScale)) return;
                _transform.position = _position;
                _transform.rotation = _rotation;
                _transform.localScale = _localScale;
            }
        }

        private sealed class ActiveSnapshot
        {
            private readonly GameObject _target;
            private readonly bool _original;
            private bool _last;
            public ActiveSnapshot(GameObject target) { _target = target; _original = target.activeSelf; CaptureLast(); }
            public void CaptureLast() { if (_target != null) _last = _target.activeSelf; }
            public void RestoreIfOwned() { if (_target != null && _target.activeSelf == _last) _target.SetActive(_original); }
        }

        private sealed class RendererSnapshot
        {
            private readonly SpriteRenderer _target;
            private readonly Color _original;
            private readonly Sprite _originalSprite;
            private Color _last;
            private Sprite _lastSprite;
            public RendererSnapshot(SpriteRenderer target)
            {
                _target = target;
                _original = target.color;
                _originalSprite = target.sprite;
                CaptureLast();
            }
            public void CaptureLast()
            {
                if (_target == null) return;
                _last = _target.color;
                _lastSprite = _target.sprite;
            }
            public void RestoreIfOwned()
            {
                if (_target == null) return;
                if (Approximately(_target.color, _last)) _target.color = _original;
                if (_target.sprite == _lastSprite) _target.sprite = _originalSprite;
            }
        }

        private sealed class Tk2dColorSnapshot
        {
            private readonly tk2dSprite _target;
            private readonly Color _original;
            private Color _last;
            public Tk2dColorSnapshot(tk2dSprite target) { _target = target; _original = target.color; CaptureLast(); }
            public void CaptureLast() { if (_target != null) _last = _target.color; }
            public void RestoreIfOwned() { if (_target != null && Approximately(_target.color, _last)) _target.color = _original; }
        }

        private sealed class ParticleColorSnapshot
        {
            private readonly ParticleSystem _target;
            private readonly ParticleSystem.MinMaxGradient _original;
            private ParticleSystem.MinMaxGradient _last;
            public ParticleColorSnapshot(ParticleSystem target) { _target = target; _original = target.main.startColor; CaptureLast(); }
            public void CaptureLast() { if (_target != null) _last = _target.main.startColor; }
            public void RestoreIfOwned()
            {
                if (_target == null || !Approximately(_target.main.startColor.color, _last.color)) return;
                ParticleSystem.MainModule main = _target.main;
                main.startColor = _original;
            }
        }

        private sealed class StatueLogicalFingerprint
        {
            private static readonly string[] BossFields =
                { "dreamBossScene", "dreamStatueStatePD", "dreamBossDetails" };
            private static readonly string[] ToggleFields = { "bossStatue", "colorFaders" };
            private readonly GameObject _statue;
            private readonly string _value;

            public StatueLogicalFingerprint(GameObject statue)
            {
                _statue = statue;
                _value = Capture(statue);
            }

            public bool EqualsCurrent() => string.Equals(_value, Capture(_statue), StringComparison.Ordinal);

            private static string Capture(GameObject statue)
            {
                if (statue == null) return "missing";
                BossStatue boss = statue.GetComponent<BossStatue>();
                BossStatueDreamToggle toggle = statue.GetComponentInChildren<BossStatueDreamToggle>(true);
                List<string> values = new List<string>
                {
                    "usingDream=" + (boss != null && boss.UsingDreamVersion)
                };
                foreach (string name in BossFields) values.Add("boss." + name + "=" + Identity(ReadField(boss, name)));
                foreach (string name in ToggleFields) values.Add("toggle." + name + "=" + Identity(ReadField(toggle, name)));
                return string.Join("|", values);
            }

            private static object ReadField(object target, string name) => target?.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(target);

            private static string Identity(object value)
            {
                if (value == null) return "null";
                if (value is string text) return "string:" + text;
                if (value is UObject unityObject) return unityObject == null ? "destroyed" :
                    "unity:" + unityObject.GetInstanceID();
                Type type = value.GetType();
                return type.IsValueType ? type.FullName + ":" + value :
                    type.FullName + ":ref" + RuntimeHelpers.GetHashCode(value);
            }
        }

        private static bool Approximately(Color left, Color right) =>
            Mathf.Abs(left.r - right.r) < 0.001f && Mathf.Abs(left.g - right.g) < 0.001f &&
            Mathf.Abs(left.b - right.b) < 0.001f && Mathf.Abs(left.a - right.a) < 0.001f;
        private static bool Approximately(Vector3 left, Vector3 right) => (left - right).sqrMagnitude < 0.0001f;
    }

    internal sealed class StatueHaloSpinner : MonoBehaviour
    {
        public float Speed { get; set; }
        private void Update() => transform.Rotate(0f, 0f, Speed * Time.deltaTime);
    }
}
