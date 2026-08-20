using Mono.Cecil;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
        private readonly RuntimeLog _log;
        private StatueSnapshot _snapshot;
        private GameObject _haloRoot;
        private Sprite[] _purityHalos;
        private Texture2D[] _purityTextures;
        private bool _started;
        private string _lastBlockedDreamToggle;

        public RadianceStatueController(
            ModuleCatalog catalog,
            LoadoutManager loadouts,
            SwitchCoordinator switcher,
            RuntimeLog log)
        {
            _catalog = catalog;
            _loadouts = loadouts;
            _switcher = switcher;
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
            if (!string.Equals(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                    Workshop, StringComparison.Ordinal)) return;
            GameObject statue = GameObject.Find("GG_Statue_Radiance");
            if (statue == null) return;
            EnsureSnapshot(statue);
            _snapshot.Restore();
            DestroyHaloPreview();

            ModuleDescriptor module = PendingManagedModule();
            if (module == null)
            {
                _log.Info("Restored vanilla Radiance statue preview");
                return;
            }

            string mode = _loadouts.Pending.GetMode(module.Id) ?? "normal";
            ApplyManagedVisual(statue, module.Id, mode);
            _log.Info($"Applied immediate statue preview: module={module.Id}; mode={mode}");
        }

        private void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _snapshot = null;
            _haloRoot = null;
            _lastBlockedDreamToggle = null;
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
            ModuleDescriptor module = _catalog.Find(_loadouts.Pending.BaseModuleId);
            return IsManaged(module) ? module : null;
        }

        private ModuleDescriptor ActiveManagedModule() =>
            _switcher.ActiveModules.FirstOrDefault(IsManaged);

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
            RefreshNow();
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
            _snapshot = new StatueSnapshot(
                statue.GetInstanceID(), dreamSwitch?.gameObject, lit?.gameObject,
                FindObject(dreamSwitch, "GG_statue_plinth_dream"),
                FindObject(dreamSwitch, "GG_statue_plinth_orb_off"),
                particles,
                new[]
                {
                    FindRenderer(lit, "haze"), FindRenderer(lit, "plinth_glow"),
                    FindRenderer(lit, "dream_glowy_guy")
                },
                new[] { dreamSwitch, baseGlow, particles?.transform },
                baseGlow?.GetComponent<tk2dSprite>());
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
            lit.gameObject.SetActive(hard);

            if (string.Equals(moduleId, "purity-radiance", StringComparison.OrdinalIgnoreCase))
            {
                ApplyPurityStatuePlacement(dreamSwitch, lit);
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

        private static void ApplyPurityStatuePlacement(Transform dreamSwitch, Transform lit)
        {
            SetActive(dreamSwitch, "GG_statue_plinth_dream", false);
            dreamSwitch.position = new Vector3(247.24f, 35.89f, 0.24f);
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
            private readonly GameObject[] _objects;
            private readonly bool[] _active;
            private readonly SpriteRenderer[] _renderers;
            private readonly Color[] _colors;
            private readonly TransformSnapshot[] _transforms;
            private readonly tk2dSprite _baseGlow;
            private readonly Color _baseGlowColor;
            private readonly ParticleSystem _particles;
            private readonly ParticleSystem.MinMaxGradient _particleColor;
            public StatueSnapshot(int statueId, GameObject dreamSwitch, GameObject lit, GameObject plinth,
                GameObject orb, ParticleSystem particles, SpriteRenderer[] renderers,
                Transform[] transforms, tk2dSprite baseGlow)
            {
                StatueId = statueId;
                _objects = new[] { dreamSwitch, lit, plinth, orb };
                _active = _objects.Select(value => value != null && value.activeSelf).ToArray();
                _renderers = renderers;
                _colors = renderers.Select(value => value == null ? Color.white : value.color).ToArray();
                _transforms = transforms.Where(value => value != null)
                    .Select(value => new TransformSnapshot(value)).ToArray();
                _baseGlow = baseGlow;
                _baseGlowColor = baseGlow == null ? Color.white : baseGlow.color;
                _particles = particles;
                _particleColor = particles == null
                    ? new ParticleSystem.MinMaxGradient(Color.white)
                    : particles.main.startColor;
            }
            public int StatueId { get; }
            public void Restore()
            {
                for (int index = 0; index < _objects.Length; index++) if (_objects[index] != null) _objects[index].SetActive(_active[index]);
                for (int index = 0; index < _renderers.Length; index++) if (_renderers[index] != null) _renderers[index].color = _colors[index];
                foreach (TransformSnapshot transform in _transforms) transform.Restore();
                if (_baseGlow != null) _baseGlow.color = _baseGlowColor;
                if (_particles != null)
                {
                    ParticleSystem.MainModule main = _particles.main;
                    main.startColor = _particleColor;
                }
            }
        }

        private sealed class TransformSnapshot
        {
            private readonly Transform _transform;
            private readonly Vector3 _position;
            private readonly Quaternion _rotation;
            private readonly Vector3 _localScale;

            public TransformSnapshot(Transform transform)
            {
                _transform = transform;
                _position = transform.position;
                _rotation = transform.rotation;
                _localScale = transform.localScale;
            }

            public void Restore()
            {
                if (_transform == null) return;
                _transform.position = _position;
                _transform.rotation = _rotation;
                _transform.localScale = _localScale;
            }
        }
    }

    internal sealed class StatueHaloSpinner : MonoBehaviour
    {
        public float Speed { get; set; }
        private void Update() => transform.Rotate(0f, 0f, Speed * Time.deltaTime);
    }
}
