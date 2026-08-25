using System;
using System.Collections.Generic;
using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    internal sealed class RadianceVanillaVisualBaseline
    {
        internal const string SceneName = "GG_Radiance";
        internal const string ObjectName = "Boss Control";

        private readonly RuntimeLog _log;
        private bool _logged;

        internal RadianceVanillaVisualBaseline(RuntimeLog log) => _log = log;

        internal Texture[] BodyTextures { get; } = new Texture[3];
        internal Texture PlatformTexture { get; private set; }
        internal Texture FeatherTexture { get; private set; }
        internal Shader FeatherShader { get; private set; }
        internal Texture DreamEffectTexture { get; private set; }
        internal Shader DreamEffectShader { get; private set; }
        internal Sprite BossHaloSprite { get; private set; }
        internal Sprite RoarHaloSprite { get; private set; }
        internal ParticleSystem.MinMaxGradient? ShotChargeColor { get; private set; }
        internal bool OrbFaderEnabled { get; private set; } = true;
        internal bool HasCoreBody => BodyTextures.All(value => value != null);

        internal static void EnsurePreloadRequest(List<(string, string)> requests)
        {
            if (requests == null) return;
            if (!requests.Any(value => value.Item1 == SceneName && value.Item2 == ObjectName))
                requests.Add((SceneName, ObjectName));
        }

        internal void Capture(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            if (preloadedObjects == null ||
                !preloadedObjects.TryGetValue(SceneName, out Dictionary<string, GameObject> scene) ||
                !scene.TryGetValue(ObjectName, out GameObject bossControl) || bossControl == null)
            {
                _log.Warn("Canonical vanilla Radiance preload was unavailable; first clean GG_Radiance scene will be used");
                return;
            }
            CaptureBossControl(bossControl, "startup preload");
            if (!HasCoreBody)
                _log.WarnLimited("appearance.vanilla-baseline.incomplete",
                    "Canonical vanilla Radiance preload was found, but one or more body textures were missing; " +
                    "Vanilla mode will restore every field that was captured safely");
        }

        internal void CaptureBossControl(GameObject bossControl, string source)
        {
            if (bossControl == null) return;
            PlayMakerFSM control = bossControl.GetComponents<PlayMakerFSM>()
                .FirstOrDefault(value => value.FsmName == "Control");
            GameObject boss = control?.FsmVariables?.FindFsmGameObject("Radiance")?.Value ??
                              FindChild(bossControl.transform, "Absolute Radiance")?.gameObject;
            GameObject roar = control?.FsmVariables?.FindFsmGameObject("Radiance Roar")?.Value ??
                              FindChild(bossControl.transform, "Radiance Roar")?.gameObject;
            CaptureBoss(boss);

            Transform platformRoot = FindChild(bossControl.transform, "Plat Sets");
            Material platform = platformRoot?.GetComponentsInChildren<tk2dSprite>(true)
                .SelectMany(value => value.Collection?.materials ?? Array.Empty<Material>())
                .FirstOrDefault();
            CapturePlatform(platform);

            SpriteRenderer roarHalo = FindChild(roar?.transform, "Halo")?.GetComponent<SpriteRenderer>();
            if (RoarHaloSprite == null) RoarHaloSprite = roarHalo?.sprite;
            Material feather = FindChild(roar?.transform, "Roar Feathers")
                ?.GetComponent<ParticleSystemRenderer>()?.sharedMaterials?.FirstOrDefault();
            CaptureFeather(feather);
            CaptureOrbFader(boss);
            LogSnapshot(source);
        }

        internal void CaptureBoss(GameObject boss)
        {
            if (boss == null) return;
            Material[] materials = boss.GetComponent<tk2dSprite>()?.Collection?.materials;
            if (materials != null)
                for (int index = 0; index < Math.Min(BodyTextures.Length, materials.Length); index++)
                    if (BodyTextures[index] == null) BodyTextures[index] = materials[index]?.mainTexture;

            SpriteRenderer halo = FindChild(boss.transform, "Halo")?.GetComponent<SpriteRenderer>();
            if (BossHaloSprite == null) BossHaloSprite = halo?.sprite;
            ParticleSystem shot = FindChild(boss.transform, "Shot Charge")?.GetComponent<ParticleSystem>();
            if (!ShotChargeColor.HasValue && shot != null) ShotChargeColor = shot.main.startColor;

            Component hitEffects = boss.GetComponents<Component>().FirstOrDefault(component =>
                component != null && component.GetType().Name == "EnemyHitEffectsGhost");
            object ghost = hitEffects?.GetType().GetField("ghostHitPt",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic)?.GetValue(hitEffects);
            GameObject ghostObject = ghost as GameObject ?? (ghost as Component)?.gameObject;
            CaptureDreamEffect(ghostObject?.GetComponent<ParticleSystemRenderer>()
                ?.sharedMaterials?.FirstOrDefault());
        }

        internal void CapturePlatform(Material material)
        {
            if (PlatformTexture == null) PlatformTexture = material?.mainTexture;
        }

        internal void CaptureFeather(Material material)
        {
            if (FeatherTexture == null) FeatherTexture = material?.mainTexture;
            if (FeatherShader == null) FeatherShader = material?.shader;
        }

        internal void CaptureDreamEffect(Material material)
        {
            if (DreamEffectTexture == null) DreamEffectTexture = material?.mainTexture;
            if (DreamEffectShader == null) DreamEffectShader = material?.shader;
        }

        private void CaptureOrbFader(GameObject boss)
        {
            PlayMakerFSM attack = boss?.GetComponents<PlayMakerFSM>()
                .FirstOrDefault(value => value.FsmName == "Attack Commands");
            FsmState spawn = (attack?.FsmStates ?? Array.Empty<FsmState>()).FirstOrDefault(value =>
                value.Name == "Spawn Fireball");
            SpawnObjectFromGlobalPool action = spawn?.Actions?.OfType<SpawnObjectFromGlobalPool>().FirstOrDefault();
            GameObject orb = action?.gameObject?.Value;
            SpriteRenderer fader = FindChild(orb?.transform, "Fader")?.GetComponent<SpriteRenderer>();
            if (fader != null) OrbFaderEnabled = fader.enabled;
        }

        private void LogSnapshot(string source)
        {
            if (_logged) return;
            _logged = true;
            _log.Info($"Captured canonical vanilla Radiance visuals from {source}: " +
                      $"body=[{string.Join(",", BodyTextures.Select(Name))}]; platform={Name(PlatformTexture)}; " +
                      $"feather={Name(FeatherTexture)}; dream={Name(DreamEffectTexture)}; " +
                      $"bossHalo={Name(BossHaloSprite)}; roarHalo={Name(RoarHaloSprite)}; " +
                      $"shot={ShotChargeColor.HasValue}; orbFader={OrbFaderEnabled}");
        }

        private static string Name(UnityEngine.Object value) => value == null ? "null" : value.name;

        private static Transform FindChild(Transform root, string name)
        {
            if (root == null) return null;
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(value => value.name == name);
        }
    }
}
