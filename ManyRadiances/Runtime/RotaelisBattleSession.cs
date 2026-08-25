using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using USceneManager = UnityEngine.SceneManagement.SceneManager;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Owns the battle-only portion of PURITY/Sunset. The original module Entry is
    /// initialized for resources, but its persistent scene/statue controller is never run.
    /// </summary>
    internal sealed class RotaelisBattleSession : IDisposable
    {
        private static readonly string[] UnsafeCameraComponents =
        {
            "SceneSwitchDetector", "Dreamcheck", "Dreamcheck2", "CameraControl"
        };

        private readonly ModuleContext _context;
        private readonly Type _entryType;
        private readonly Type _changeColorType;
        private readonly Type _awayType;
        private readonly RotaelisArenaSession _arena;
        private readonly RotaelisMusicCueSession _music;
        private readonly bool _purity;
        private GameObject _camera;
        private MonoBehaviour _changeColor;
        private MonoBehaviour _away;
        private Coroutine _arenaWait;
        private int _activeSceneHandle = -1;
        private bool _started;

        internal RotaelisBattleSession(ModuleContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _entryType = context.Assembly.GetType(context.Manifest.EntryType, true, false);
            _changeColorType = _entryType.GetNestedType("ChangeColor",
                BindingFlags.Public | BindingFlags.NonPublic);
            _awayType = _entryType.GetNestedType("Away", BindingFlags.Public | BindingFlags.NonPublic);
            _purity = string.Equals(context.Descriptor.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase);
            _arena = new RotaelisArenaSession(context, _changeColorType);
            _music = new RotaelisMusicCueSession(context, _purity);
        }

        internal void Start()
        {
            if (_started) return;
            _started = true;
            RotaelisArenaCompatibilityProxy.Register(_context.Assembly, _arena);
            USceneManager.sceneLoaded += OnSceneLoaded;
            USceneManager.sceneUnloaded += OnSceneUnloaded;
            ResolveCamera();
            RemoveUnsafeCameraComponents();
            Scene current = USceneManager.GetActiveScene();
            if (RotaelisArenaCompatibilityProxy.IsBattleScene(current)) BeginBattle(current);
            _context.Log.Info(
                $"Started isolated battle session module={_context.Descriptor.Id}, mode={CurrentMode()}, " +
                $"camera={Describe(_camera)}, ChangeColor={_changeColorType?.FullName}, Away={_awayType?.FullName}");
        }

        internal void PrepareBeforeModulePatch(PlayMakerFSM fsm)
        {
            if (!_started || fsm == null || _context.IsCallbacksBlocked) return;
            Scene scene = USceneManager.GetActiveScene();
            if (RotaelisArenaCompatibilityProxy.IsBattleScene(scene) && scene.handle != _activeSceneHandle)
                BeginBattle(scene);
            _music.PrepareBeforeModulePatch(fsm, scene);
        }

        internal void AfterModulePatched(PlayMakerFSM fsm)
        {
            if (!_started || fsm == null) return;
            _music.AfterModulePatched(fsm);
        }

        public void Dispose()
        {
            if (!_started) return;
            _started = false;
            USceneManager.sceneLoaded -= OnSceneLoaded;
            USceneManager.sceneUnloaded -= OnSceneUnloaded;
            RotaelisArenaCompatibilityProxy.Unregister(_context.Assembly, _arena);
            EndBattle("dispose");
            DestroyBattleComponent(ref _changeColor);
            DestroyBattleComponent(ref _away);
            int unsafeRemoved = RemoveUnsafeCameraComponents();
            _music.Dispose();
            _context.Log.Info($"Disposed isolated battle session; unsafeCameraComponentsRemoved={unsafeRemoved}, " +
                              $"arenaClean={!_arena.IsAppliedTo(USceneManager.GetActiveScene())}");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!_started) return;
            ResolveCamera();
            RemoveUnsafeCameraComponents();
            if (RotaelisArenaCompatibilityProxy.IsBattleScene(scene)) BeginBattle(scene);
            else if (_activeSceneHandle >= 0) EndBattle("loaded " + scene.name);
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (_started && scene.handle == _activeSceneHandle) EndBattle("unloaded " + scene.name);
        }

        private void BeginBattle(Scene scene)
        {
            if (_activeSceneHandle >= 0 && _activeSceneHandle != scene.handle)
                EndBattle("rebind " + scene.handle);
            _activeSceneHandle = scene.handle;
            SetMode();
            ResolveCamera();
            RemoveUnsafeCameraComponents();
            _changeColor = EnsureSingleBattleComponent(_changeColorType, _changeColor);
            _away = EnsureSingleBattleComponent(_awayType, _away);
            ResetAway();
            if (_changeColor != null) _changeColor.enabled = true;
            if (_away != null) _away.enabled = true;
            ConfigurePurityBattle(scene);
            _arena.BeginScene(scene);
            _music.BeginScene(scene);
            ScheduleArenaApply(scene);
            _context.Log.InfoOnce($"rotaelis.scene.{scene.handle}",
                $"Battle scene bound module={_context.Descriptor.Id}, mode={CurrentMode()}, " +
                $"scene={scene.name}/{scene.handle}, camera={Describe(_camera)}, " +
                $"ChangeColor={Describe(_changeColor)}, Away={Describe(_away)}");
        }

        private void EndBattle(string reason)
        {
            if (_arenaWait != null && GameManager.instance != null)
            {
                try { GameManager.instance.StopCoroutine(_arenaWait); }
                catch (Exception) { }
            }
            _arenaWait = null;
            int oldHandle = _activeSceneHandle;
            _music.EndScene();
            _arena.EndScene();
            ResetChangeColorState();
            if (_changeColor != null) _changeColor.enabled = false;
            if (_away != null) _away.enabled = false;
            _activeSceneHandle = -1;
            if (oldHandle >= 0)
                _context.Log.Info($"Ended battle scene handle={oldHandle}; reason={reason}; arena/music restored");
        }

        private void ScheduleArenaApply(Scene scene)
        {
            MonoBehaviour owner = GameManager.instance;
            if (owner == null)
            {
                _context.Log.WarnLimited("rotaelis.arena.owner", "Cannot schedule arena initialization: GameManager unavailable");
                return;
            }
            _arenaWait = owner.StartCoroutine(ApplyArenaWhenReady(scene));
            _context.Lifetime.TrackCoroutine(owner, _arenaWait);
        }

        private IEnumerator ApplyArenaWhenReady(Scene scene)
        {
            for (int frame = 0; frame < 120; frame++)
            {
                if (!_started || _context.IsCallbacksBlocked || scene.handle != _activeSceneHandle) yield break;
                if (_arena.TryApply(scene, _changeColor))
                {
                    ConfigurePurityBattle(scene);
                    _arenaWait = null;
                    yield break;
                }
                yield return null;
            }
            _arenaWait = null;
            _context.Log.WarnLimited($"rotaelis.arena.timeout.{scene.handle}",
                $"GG_Radiance arena objects were not ready within 120 frames for scene handle {scene.handle}");
        }

        private void ConfigurePurityBattle(Scene scene)
        {
            if (!_purity) return;
            int nailDamage = GameManager.instance?.playerData?.nailDamage ?? 0;
            int multiplier = string.Equals(CurrentMode(), "hard", StringComparison.OrdinalIgnoreCase) ? 30 : 20;
            SetStatic(_entryType, "P4Hp", 1020 + nailDamage * multiplier);
            try
            {
                GameObject cloud = RotaelisArenaCompatibilityProxy.FindInScene(scene, "Cloud Hazard");
                PlayMakerFSM damageFsm = cloud?.GetComponents<PlayMakerFSM>()
                    .FirstOrDefault(value => string.Equals(value.FsmName, "damages_hero", StringComparison.Ordinal));
                FsmInt damage = damageFsm?.FsmVariables?.FindFsmInt("damageDealt");
                if (damage != null) damage.Value = 2;

                GameObject control = RotaelisArenaCompatibilityProxy.FindInScene(scene, "Boss Control");
                DamageHero spike = control?.transform.Find("Abyss Pit/Spike Collider")?.GetComponent<DamageHero>();
                if (spike != null) spike.damageDealt = 2;
            }
            catch (Exception exception)
            {
                _context.Log.ErrorLimited("rotaelis.purity.hazards", exception,
                    "Configure PURITY scene-local hazard damage");
            }
        }

        private MonoBehaviour EnsureSingleBattleComponent(Type componentType, MonoBehaviour existing)
        {
            if (_camera == null || componentType == null) return null;
            Component[] matches = _camera.GetComponents(componentType);
            MonoBehaviour keep = existing != null && existing.gameObject == _camera ? existing :
                matches.OfType<MonoBehaviour>().FirstOrDefault();
            foreach (Component match in matches)
            {
                if (ReferenceEquals(match, keep)) continue;
                if (match is Behaviour extra) extra.enabled = false;
                UnityEngine.Object.Destroy(match);
            }
            if (keep == null) keep = _camera.AddComponent(componentType) as MonoBehaviour;
            if (keep != null) _context.Lifetime.TrackBehaviour(keep);
            return keep;
        }

        private int RemoveUnsafeCameraComponents()
        {
            int removed = 0;
            foreach (string nestedName in UnsafeCameraComponents)
            {
                Type componentType = _entryType?.GetNestedType(nestedName,
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (componentType == null) continue;
                foreach (Component component in Resources.FindObjectsOfTypeAll(componentType).OfType<Component>())
                {
                    if (component == null) continue;
                    if (component is Behaviour behaviour) behaviour.enabled = false;
                    UnityEngine.Object.Destroy(component);
                    removed++;
                }
            }
            if (removed > 0)
                _context.Log.Info($"Removed {removed} original camera lifecycle/statue component(s)");
            return removed;
        }

        private void ResolveCamera()
        {
            GameObject candidate = GameCameras.instance?.tk2dCam?.gameObject;
            if (candidate == null)
                candidate = GameCameras.instance?.transform.Find("CameraParent/tk2dCamera")?.gameObject;
            if (candidate != null) _camera = candidate;
            SetStatic(_entryType, "Camera", _camera);
        }

        private void ResetAway()
        {
            if (_away == null) return;
            SetInstance(_away, "Timer", 0f);
            SetInstance(_away, "Stop", false);
        }

        private void ResetChangeColorState()
        {
            SetStatic(_changeColorType, "Started1", false);
            SetStatic(_changeColorType, "Started2", false);
            SetStatic(_changeColorType, "Started3", false);
            SetStatic(_changeColorType, "Timer", 0f);
            SetStatic(_changeColorType, "Haze1", null);
        }

        private void SetMode()
        {
            SetStatic(_entryType, "HardMode",
                string.Equals(CurrentMode(), "hard", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        }

        private string CurrentMode() => _context.CurrentLoadout?.GetMode(_context.Descriptor.Id) ?? "normal";

        private static void DestroyBattleComponent(ref MonoBehaviour behaviour)
        {
            if (behaviour != null)
            {
                behaviour.enabled = false;
                UnityEngine.Object.Destroy(behaviour);
            }
            behaviour = null;
        }

        private static void SetStatic(Type type, string name, object value) => type?.GetField(name,
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(null, value);
        private static void SetInstance(object target, string name, object value) => target?.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(target, value);
        private static string Describe(UnityEngine.Object value) => value == null ? "null" :
            $"{value.name}#{value.GetInstanceID()}:{value.GetType().FullName}";
    }
}
