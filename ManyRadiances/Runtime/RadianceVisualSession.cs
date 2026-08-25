using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    internal sealed class RadianceVisualSession : IDisposable
    {
        private static readonly string[] PoolVisualNames =
            { "Radiant Orb", "Radiance", "Sword", "Beam", "Laser", "Shot", "Spike", "Nail" };

        private readonly RadianceAppearanceArbiter _arbiter;
        private readonly RadianceVanillaVisualBaseline _vanilla;
        private readonly RuntimeLog _log;
        private readonly Dictionary<int, MaterialSlot> _materials = new Dictionary<int, MaterialSlot>();
        private readonly Dictionary<int, RendererSlot> _renderers = new Dictionary<int, RendererSlot>();
        private readonly Dictionary<int, ParticleSlot> _particles = new Dictionary<int, ParticleSlot>();
        private readonly Dictionary<int, PoolVisualState> _pool = new Dictionary<int, PoolVisualState>();
        private readonly Dictionary<string, Sprite> _generatedSprites = new Dictionary<string, Sprite>();
        private readonly MaterialSlot[] _body = new MaterialSlot[3];
        private readonly List<RendererSlot> _halos = new List<RendererSlot>();
        private RendererSlot _bossHalo;
        private RendererSlot _roarHalo;
        private MaterialSlot _platform;
        private MaterialSlot _feather;
        private MaterialSlot _dreamEffect;
        private ParticleSlot _shotCharge;
        private bool _loggedApply;

        internal RadianceVisualSession(
            RadianceAppearanceArbiter arbiter,
            RadianceVanillaVisualBaseline vanilla,
            RuntimeLog log)
        {
            _arbiter = arbiter;
            _vanilla = vanilla;
            _log = log;
        }

        internal void Capture(PlayMakerFSM fsm)
        {
            if (fsm == null || fsm.gameObject == null || fsm.FsmName != "Control") return;
            if (fsm.gameObject.name == "Boss Control") CaptureBossControl(fsm);
            if (fsm.gameObject.name == "Absolute Radiance") CaptureBoss(fsm.gameObject);
        }

        internal void CapturePool(GameObject value)
        {
            if (value == null || !PoolVisualNames.Any(token =>
                    value.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)) return;
            int id = value.GetInstanceID();
            if (!_pool.ContainsKey(id)) _pool[id] = new PoolVisualState(value, CaptureRenderer, CaptureMaterial);
        }

        internal void ApplyPool(GameObject value, RadianceAppearanceMode mode)
        {
            if (value == null || !_pool.TryGetValue(value.GetInstanceID(), out PoolVisualState state)) return;
            if (mode != RadianceAppearanceMode.Module) state.WriteVanilla(_vanilla.OrbFaderEnabled);
            if (mode != RadianceAppearanceMode.RadianceSkin ||
                value.name.IndexOf("Radiant Orb", StringComparison.OrdinalIgnoreCase) < 0 ||
                !_arbiter.TryGetCurrentSkin(out _, out object local)) return;
            bool enabled = Convert.ToBoolean(RadianceAppearanceArbiter.GetField(local, "orblight") ?? true);
            state.WriteFader(enabled);
        }

        internal void Apply(RadianceAppearanceMode mode)
        {
            if (mode == RadianceAppearanceMode.Module) return;
            foreach (MaterialSlot slot in _materials.Values) slot.WriteOriginal();
            foreach (RendererSlot slot in _renderers.Values) slot.WriteOriginal();
            foreach (ParticleSlot slot in _particles.Values) slot.WriteOriginal();
            ApplyCanonicalVanilla();
            if (mode == RadianceAppearanceMode.RadianceSkin) ApplyRadianceSkin();
            if (_loggedApply) return;
            _loggedApply = true;
            _log.Info($"Applied {mode} visual arbitration: materials={_materials.Count}; " +
                      $"renderers={_renderers.Count}; particles={_particles.Count}; pool={_pool.Count}");
        }

        internal Sprite CreateSprite(Texture2D texture, float pixelsPerUnit)
        {
            if (texture == null) return null;
            string key = texture.GetInstanceID() + ":" + pixelsPerUnit.ToString("R");
            if (_generatedSprites.TryGetValue(key, out Sprite existing) && existing != null) return existing;
            Sprite created = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), pixelsPerUnit);
            created.name = texture.name + ".ManyRadiances";
            _generatedSprites[key] = created;
            return created;
        }

        internal void RestoreOwnedWrites()
        {
            foreach (PoolVisualState value in _pool.Values) value.RestoreOwned();
            foreach (ParticleSlot value in _particles.Values) value.RestoreOwned();
            foreach (RendererSlot value in _renderers.Values) value.RestoreOwned();
            foreach (MaterialSlot value in _materials.Values) value.RestoreOwned();
        }

        public void Dispose()
        {
            foreach (Sprite sprite in _generatedSprites.Values)
                if (sprite != null) UObject.Destroy(sprite);
            _generatedSprites.Clear();
            _pool.Clear();
            _particles.Clear();
            _renderers.Clear();
            _materials.Clear();
        }

        private void CaptureBossControl(PlayMakerFSM fsm)
        {
            _vanilla.CaptureBossControl(fsm.gameObject, "first clean runtime scene fallback");
            GameObject boss = fsm.FsmVariables?.FindFsmGameObject("Radiance")?.Value;
            GameObject roar = fsm.FsmVariables?.FindFsmGameObject("Radiance Roar")?.Value;
            CaptureBoss(boss);
            Transform platformRoot = fsm.transform.Find("Plat Sets") ?? FindChild(fsm.transform, "Plat Sets");
            tk2dSprite platform = platformRoot?.GetComponentsInChildren<tk2dSprite>(true).FirstOrDefault();
            _platform ??= CaptureMaterial(platform?.Collection?.materials?.FirstOrDefault());
            _vanilla.CapturePlatform(platform?.Collection?.materials?.FirstOrDefault());
            Transform halo = FindChild(roar?.transform, "Halo");
            _roarHalo ??= AddHalo(halo?.GetComponent<SpriteRenderer>());
            ParticleSystemRenderer feathers = FindChild(roar?.transform, "Roar Feathers")
                ?.GetComponent<ParticleSystemRenderer>();
            _feather ??= CaptureMaterial(feathers?.sharedMaterials?.FirstOrDefault());
            _vanilla.CaptureFeather(feathers?.sharedMaterials?.FirstOrDefault());
        }

        private void CaptureBoss(GameObject boss)
        {
            if (boss == null) return;
            _vanilla.CaptureBoss(boss);
            Material[] materials = boss.GetComponent<tk2dSprite>()?.Collection?.materials;
            if (materials != null)
            {
                for (int index = 0; index < materials.Length; index++)
                {
                    MaterialSlot slot = CaptureMaterial(materials[index]);
                    if (index < _body.Length && _body[index] == null) _body[index] = slot;
                }
            }
            _bossHalo ??= AddHalo(FindChild(boss.transform, "Halo")?.GetComponent<SpriteRenderer>());
            Transform shot = FindChild(boss.transform, "Shot Charge");
            _shotCharge ??= CaptureParticle(shot?.GetComponent<ParticleSystem>());

            Component hitEffects = boss.GetComponents<Component>().FirstOrDefault(component =>
                component != null && component.GetType().Name == "EnemyHitEffectsGhost");
            object ghost = hitEffects?.GetType().GetField("ghostHitPt",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(hitEffects);
            GameObject ghostObject = ghost as GameObject ?? (ghost as Component)?.gameObject;
            ParticleSystemRenderer dream = ghostObject?.GetComponent<ParticleSystemRenderer>();
            _dreamEffect ??= CaptureMaterial(dream?.sharedMaterials?.FirstOrDefault());
            _vanilla.CaptureDreamEffect(dream?.sharedMaterials?.FirstOrDefault());
        }

        private void ApplyCanonicalVanilla()
        {
            for (int index = 0; index < _body.Length; index++)
                if (_vanilla.BodyTextures[index] != null)
                    _body[index]?.WriteTexture(_vanilla.BodyTextures[index]);
            if (_vanilla.PlatformTexture != null) _platform?.WriteTexture(_vanilla.PlatformTexture);
            if (_vanilla.FeatherTexture != null) _feather?.WriteTexture(_vanilla.FeatherTexture);
            if (_vanilla.FeatherShader != null) _feather?.WriteShader(_vanilla.FeatherShader);
            if (_vanilla.DreamEffectTexture != null) _dreamEffect?.WriteTexture(_vanilla.DreamEffectTexture);
            if (_vanilla.DreamEffectShader != null) _dreamEffect?.WriteShader(_vanilla.DreamEffectShader);
            if (_vanilla.BossHaloSprite != null) _bossHalo?.WriteSprite(_vanilla.BossHaloSprite);
            if (_vanilla.RoarHaloSprite != null) _roarHalo?.WriteSprite(_vanilla.RoarHaloSprite);
            if (_vanilla.ShotChargeColor.HasValue)
                _shotCharge?.WriteGradient(_vanilla.ShotChargeColor.Value);
        }

        private void ApplyRadianceSkin()
        {
            if (!_arbiter.TryGetCurrentSkin(out object skin, out object local)) return;
            WriteTexture(_body[0], skin, "skin0");
            WriteTexture(_body[1], skin, "skin1");
            WriteTexture(_body[2], skin, "skin2");
            WriteTexture(_platform, skin, "plats");
            WriteTexture(_feather, skin, "feather");
            WriteTexture(_dreamEffect, skin, "dreamEffect");

            Texture2D haloTexture = RadianceAppearanceArbiter.GetField(skin, "halo") as Texture2D;
            foreach (RendererSlot halo in _halos)
                if (haloTexture != null)
                    halo.WriteSprite(CreateSprite(haloTexture, halo.PixelsPerUnit));

            bool blend = Convert.ToBoolean(RadianceAppearanceArbiter.GetField(local, "blend") ?? false);
            Shader shader = Shader.Find(blend ? "Sprites/Default" : "Legacy Shaders/Particles/Additive (Soft)");
            _feather?.WriteShader(shader);
            _dreamEffect?.WriteShader(shader);

            bool shotEnabled = Convert.ToBoolean(
                RadianceAppearanceArbiter.GetField(local, "shotCharge") ?? false);
            string html = RadianceAppearanceArbiter.GetField(local, "shotColor") as string;
            if (shotEnabled && ColorUtility.TryParseHtmlString(html ?? "#FFFFFFFF", out Color color))
                _shotCharge?.WriteColor(color);
        }

        private static void WriteTexture(MaterialSlot target, object skin, string field)
        {
            Texture texture = RadianceAppearanceArbiter.GetField(skin, field) as Texture;
            if (texture != null) target?.WriteTexture(texture);
        }

        private RendererSlot AddHalo(SpriteRenderer renderer)
        {
            RendererSlot slot = CaptureRenderer(renderer);
            if (slot != null && !_halos.Contains(slot)) _halos.Add(slot);
            return slot;
        }

        private MaterialSlot CaptureMaterial(Material value)
        {
            if (value == null) return null;
            int id = value.GetInstanceID();
            if (!_materials.TryGetValue(id, out MaterialSlot slot))
                _materials[id] = slot = new MaterialSlot(value);
            return slot;
        }

        private RendererSlot CaptureRenderer(SpriteRenderer value)
        {
            if (value == null) return null;
            int id = value.GetInstanceID();
            if (!_renderers.TryGetValue(id, out RendererSlot slot))
                _renderers[id] = slot = new RendererSlot(value, CaptureMaterial(value.sharedMaterial));
            return slot;
        }

        private ParticleSlot CaptureParticle(ParticleSystem value)
        {
            if (value == null) return null;
            int id = value.GetInstanceID();
            if (!_particles.TryGetValue(id, out ParticleSlot slot))
                _particles[id] = slot = new ParticleSlot(value);
            return slot;
        }

        private static Transform FindChild(Transform root, string name)
        {
            if (root == null) return null;
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(value => value.name == name);
        }

        private sealed class PoolVisualState
        {
            private readonly RendererSlot[] _renderers;
            private readonly RendererSlot _fader;
            internal PoolVisualState(GameObject value, Func<SpriteRenderer, RendererSlot> renderer,
                Func<Material, MaterialSlot> material)
            {
                SpriteRenderer[] sprites = value.GetComponentsInChildren<SpriteRenderer>(true);
                _renderers = sprites.Select(renderer).ToArray();
                _fader = sprites.Where(item => item.gameObject.name == "Fader")
                    .Select(renderer).FirstOrDefault();
                foreach (ParticleSystemRenderer item in value.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    foreach (Material shared in item.sharedMaterials ?? Array.Empty<Material>()) material(shared);
            }
            internal void WriteVanilla(bool faderEnabled)
            {
                foreach (RendererSlot value in _renderers) value?.WriteOriginal();
                _fader?.WriteEnabled(faderEnabled);
            }
            internal void WriteFader(bool enabled) => _fader?.WriteEnabled(enabled);
            internal void RestoreOwned() { foreach (RendererSlot value in _renderers) value?.RestoreOwned(); }
        }

        private sealed class MaterialSlot
        {
            private readonly Material _target;
            private readonly Texture _texture;
            private readonly Shader _shader;
            private Texture _lastTexture;
            private Shader _lastShader;
            private bool _ownsTexture;
            private bool _ownsShader;
            internal MaterialSlot(Material target) { _target = target; _texture = target.mainTexture; _shader = target.shader; }
            internal void WriteOriginal() { WriteTexture(_texture); WriteShader(_shader); }
            internal void WriteTexture(Texture value) { if (_target == null) return; _target.mainTexture = value; _lastTexture = value; _ownsTexture = true; }
            internal void WriteShader(Shader value) { if (_target == null || value == null) return; _target.shader = value; _lastShader = value; _ownsShader = true; }
            internal void RestoreOwned()
            {
                if (_target == null) return;
                if (_ownsTexture && _target.mainTexture == _lastTexture) _target.mainTexture = _texture;
                if (_ownsShader && _target.shader == _lastShader) _target.shader = _shader;
            }
        }

        private sealed class RendererSlot
        {
            private readonly SpriteRenderer _target;
            private readonly MaterialSlot _material;
            private readonly Sprite _sprite;
            private readonly Color _color;
            private readonly bool _enabled;
            private Sprite _lastSprite;
            private Color _lastColor;
            private bool _lastEnabled;
            private bool _ownsSprite;
            private bool _ownsColor;
            private bool _ownsEnabled;
            internal RendererSlot(SpriteRenderer target, MaterialSlot material) { _target = target; _material = material; _sprite = target.sprite; _color = target.color; _enabled = target.enabled; }
            internal float PixelsPerUnit => _target != null && _target.sprite != null ? _target.sprite.pixelsPerUnit : 64f;
            internal void WriteOriginal() { WriteSprite(_sprite); WriteColor(_color); WriteEnabled(_enabled); _material?.WriteOriginal(); }
            internal void WriteSprite(Sprite value) { if (_target == null) return; _target.sprite = value; _lastSprite = value; _ownsSprite = true; }
            internal void WriteColor(Color value) { if (_target == null) return; _target.color = value; _lastColor = value; _ownsColor = true; }
            internal void WriteEnabled(bool value) { if (_target == null) return; _target.enabled = value; _lastEnabled = value; _ownsEnabled = true; }
            internal void RestoreOwned()
            {
                if (_target == null) return;
                if (_ownsSprite && _target.sprite == _lastSprite) _target.sprite = _sprite;
                if (_ownsColor && Approximately(_target.color, _lastColor)) _target.color = _color;
                if (_ownsEnabled && _target.enabled == _lastEnabled) _target.enabled = _enabled;
            }
        }

        private sealed class ParticleSlot
        {
            private readonly ParticleSystem _target;
            private readonly ParticleSystem.MinMaxGradient _original;
            private Color _last;
            private bool _owned;
            internal ParticleSlot(ParticleSystem target) { _target = target; _original = target.main.startColor; }
            internal void WriteOriginal() { if (_target == null) return; ParticleSystem.MainModule main = _target.main; main.startColor = _original; _last = main.startColor.color; _owned = true; }
            internal void WriteGradient(ParticleSystem.MinMaxGradient value) { if (_target == null) return; ParticleSystem.MainModule main = _target.main; main.startColor = value; _last = main.startColor.color; _owned = true; }
            internal void WriteColor(Color value) { if (_target == null) return; ParticleSystem.MainModule main = _target.main; main.startColor = value; _last = value; _owned = true; }
            internal void RestoreOwned() { if (_target == null || !_owned || !Approximately(_target.main.startColor.color, _last)) return; ParticleSystem.MainModule main = _target.main; main.startColor = _original; }
        }

        private static bool Approximately(Color left, Color right) =>
            Mathf.Abs(left.r - right.r) < 0.001f && Mathf.Abs(left.g - right.g) < 0.001f &&
            Mathf.Abs(left.b - right.b) < 0.001f && Mathf.Abs(left.a - right.a) < 0.001f;
    }
}
