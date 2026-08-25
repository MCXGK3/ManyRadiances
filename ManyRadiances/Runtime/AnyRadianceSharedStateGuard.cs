using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    internal sealed class AnyRadianceSharedStateGuard
    {
        private readonly List<GameObject> _scenePoolPrefabs = new List<GameObject>();
        private readonly List<GameObject> _auditedPoolPrefabs = new List<GameObject>();
        private readonly Dictionary<FieldInfo, AudioSource> _heroAudioSources =
            new Dictionary<FieldInfo, AudioSource>();
        private GameObject _hudCanvas;
        private Vector3 _hudPosition;
        private Vector3 _hudScale;
        private bool _hudWasOut;
        private bool _hudCaptured;
        private bool _heroRendererEnabled;
        private bool _terminalStateOwned;
        private TextMeshPro _dialogueText;
        private Color _dialogueColor;
        private TextAlignmentOptions _dialogueAlignment;
        private tk2dSpriteAnimationClip _teleOutClip;
        private tk2dSpriteAnimationClip.WrapMode _teleOutWrapMode;
        private int _teleOutLoopStart;
        private bool _teleOutCaptured;
        private string _poolCleanupFailure;
        private GameObject _soulOrb;
        private string _persistentBaselineFailure;

        public void BeginActivation(ModuleContext context)
        {
            _scenePoolPrefabs.Clear();
            _auditedPoolPrefabs.Clear();
            _poolCleanupFailure = null;
            _persistentBaselineFailure = null;
            _heroAudioSources.Clear();
            _soulOrb = null;
            _teleOutClip = null;
            _teleOutCaptured = false;
            _terminalStateOwned = false;
            CaptureGlobalBaseline(context.Log);
        }

        public void MarkTerminalStateOwned(ModuleLog log)
        {
            if (_terminalStateOwned) return;
            _terminalStateOwned = true;
            log.Info("Marked Any 3 terminal HUD/Hero state as module-owned");
        }

        public bool TryPrepareScene(ModuleContext context, GameObject boss)
        {
            IDictionary objects = EntryDictionary(context, "GameObjects");
            IDictionary clips = EntryDictionary(context, "AudioClips");
            if (boss == null || objects == null || clips == null ||
                !objects.Contains("Eye Beam") || !objects.Contains("Spike") || !clips.Contains("Final Hit 2"))
                return false;

            if (!clips.Contains("Final Hit"))
            {
                clips["Final Hit"] = clips["Final Hit 2"];
                context.Log.Warn("Added missing upstream AudioClips['Final Hit'] alias from 'Final Hit 2'");
            }

            _scenePoolPrefabs.Clear();
            AddPoolPrefab(objects["Eye Beam"] as GameObject);
            AddPoolPrefab(objects["Spike"] as GameObject);
            tk2dSpriteAnimator animator = boss.GetComponent<tk2dSpriteAnimator>();
            tk2dSpriteAnimationClip clip = animator?.Library?.GetClipByName("Tele Out");
            if (clip != null)
            {
                _teleOutClip = clip;
                _teleOutWrapMode = clip.wrapMode;
                _teleOutLoopStart = clip.loopStart;
                _teleOutCaptured = true;
            }

            context.Log.Info($"Prepared shared-state guard: finalHitAlias={clips.Contains("Final Hit")}, " +
                             $"poolPrefabs={_scenePoolPrefabs.Count}, teleOutClip={_teleOutCaptured}");
            return true;
        }

        public void RestoreBeforeSceneExit(ModuleContext context, string reason)
        {
            context.Log.Info("Restoring Any 3 shared state before scene exit: " + reason);
            RestoreTeleOutClip(context.Log);
            CleanupScenePools(context.Log);
            RestoreDialogue(context.Log);
            RestoreHeroAndHud(context);
        }

        public IEnumerable<string> Audit()
        {
            if (!string.IsNullOrWhiteSpace(_poolCleanupFailure))
                yield return "Global ObjectPool cleanup failed: " + _poolCleanupFailure;
            IDictionary pools = TryGetPoolDictionary("pooledObjects");
            if (pools != null)
                foreach (GameObject prefab in _auditedPoolPrefabs)
                    if (ContainsReference(pools, prefab))
                        yield return $"Global ObjectPool still contains module scene prefab '{SafeName(prefab)}'";
            if (_teleOutCaptured && _teleOutClip != null &&
                (_teleOutClip.wrapMode != _teleOutWrapMode || _teleOutClip.loopStart != _teleOutLoopStart))
                yield return "Shared Tele Out animation clip was not restored";
            if (!string.IsNullOrWhiteSpace(_persistentBaselineFailure))
                yield return _persistentBaselineFailure;
            if (_soulOrb == null)
                yield return "Persistent HUD Soul Orb was destroyed by the module";
            foreach (KeyValuePair<FieldInfo, AudioSource> source in _heroAudioSources)
                if (source.Value == null)
                    yield return $"HeroAudioController AudioSource '{source.Key.Name}' was destroyed by the module";
        }

        private void CaptureGlobalBaseline(ModuleLog log)
        {
            try
            {
                _hudCanvas = GameCameras.instance?.hudCanvas;
                if (_hudCanvas != null)
                {
                    _hudPosition = _hudCanvas.transform.position;
                    _hudScale = _hudCanvas.transform.localScale;
                    _hudWasOut = PlayMakerGlobals.Instance?.Variables?.GetFsmBool("Is HUD Out")?.Value == true;
                    _hudCaptured = true;
                }
                HeroController hero = HeroController.instance;
                MeshRenderer renderer = hero?.GetComponent<MeshRenderer>();
                _heroRendererEnabled = renderer == null || renderer.enabled;
                _soulOrb = _hudCanvas?.transform.Find("Soul Orb")?.gameObject;
                HeroAudioController audioController = hero?.GetComponent<HeroAudioController>();
                if (audioController != null)
                    foreach (FieldInfo field in typeof(HeroAudioController).GetFields(
                                 BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        if (field.FieldType == typeof(AudioSource))
                            _heroAudioSources[field] = field.GetValue(audioController) as AudioSource;
                List<string> missingAudio = _heroAudioSources
                    .Where(pair => pair.Value == null).Select(pair => pair.Key.Name).ToList();
                if (_soulOrb == null || audioController == null || missingAudio.Count > 0)
                    _persistentBaselineFailure = "Persistent HUD/Hero audio baseline was already incomplete: " +
                                                 $"soulOrb={_soulOrb != null}, audioController={audioController != null}, " +
                                                 $"missingAudio=[{string.Join(",", missingAudio)}]";
                _dialogueText = GameCameras.instance?.hudCamera?.transform
                    .Find("DialogueManager/Text")?.GetComponent<TextMeshPro>();
                if (_dialogueText != null)
                {
                    _dialogueColor = _dialogueText.color;
                    _dialogueAlignment = _dialogueText.alignment;
                }
                log.Info($"Captured shared HUD/Hero baseline: hud={_hudCaptured}, hudOut={_hudWasOut}, " +
                         $"heroRenderer={_heroRendererEnabled}, dialogue={_dialogueText != null}, " +
                         $"soulOrb={_soulOrb != null}, heroAudioSources={_heroAudioSources.Count}");
            }
            catch (Exception exception) { log.Error(exception, "Capture Any 3 shared HUD/Hero baseline"); }
        }

        private void RestoreHeroAndHud(ModuleContext context)
        {
            ModuleLog log = context.Log;
            try
            {
                if (_hudCaptured && _hudCanvas != null && !_hudWasOut)
                {
                    PlayMakerFSM slide = _hudCanvas.LocateMyFSM("Slide Out");
                    slide?.SendEvent("IN");
                    slide?.SetState("In");
                    _hudCanvas.transform.position = _hudPosition;
                    _hudCanvas.transform.localScale = _hudScale;
                    FsmBool isHudOut = PlayMakerGlobals.Instance?.Variables?.GetFsmBool("Is HUD Out");
                    if (isHudOut != null) isHudOut.Value = false;
                }

                context.Lifetime.RestoreTrackedPlayerDataMutations();
                HeroController hero = HeroController.instance;
                bool heroDead = hero?.cState?.dead == true;
                if (hero != null && !heroDead)
                {
                    bool restoreControl = hero.controlReqlinquished;
                    if (restoreControl) hero.RegainControl();
                    if (_terminalStateOwned || restoreControl) hero.StartAnimationControl();
                    if (_terminalStateOwned)
                    {
                        hero.AffectedByGravity(true);
                        MeshRenderer renderer = hero.GetComponent<MeshRenderer>();
                        if (renderer != null && !renderer.enabled) renderer.enabled = _heroRendererEnabled;
                    }
                }
                log.Info($"Restored owned pre-exit state; hudForcedIn={_hudCaptured && !_hudWasOut}, " +
                         $"terminalOwned={_terminalStateOwned}, heroDead={heroDead}");
            }
            catch (Exception exception) { log.Error(exception, "Restore Any 3 HUD/Hero state"); }
        }

        private void RestoreDialogue(ModuleLog log)
        {
            try
            {
                if (_dialogueText == null) return;
                _dialogueText.color = _dialogueColor;
                _dialogueText.alignment = _dialogueAlignment;
            }
            catch (Exception exception) { log.Error(exception, "Restore dialogue text state"); }
        }

        private void RestoreTeleOutClip(ModuleLog log)
        {
            try
            {
                if (!_teleOutCaptured || _teleOutClip == null) return;
                _teleOutClip.wrapMode = _teleOutWrapMode;
                _teleOutClip.loopStart = _teleOutLoopStart;
                log.Info($"Restored shared Tele Out clip: wrapMode={_teleOutWrapMode}, loopStart={_teleOutLoopStart}");
            }
            catch (Exception exception) { log.Error(exception, "Restore shared Tele Out clip"); }
        }

        private void CleanupScenePools(ModuleLog log)
        {
            if (_scenePoolPrefabs.Count == 0) return;
            try
            {
                IDictionary pooled = TryGetPoolDictionary("pooledObjects");
                IDictionary spawned = TryGetPoolDictionary("spawnedObjects");
                int destroyedPooled = 0;
                int destroyedSpawned = 0;
                foreach (GameObject prefab in _scenePoolPrefabs.ToArray())
                {
                    if (spawned != null)
                    {
                        foreach (DictionaryEntry entry in SnapshotEntries(spawned))
                            if (ReferenceEquals(entry.Value, prefab))
                            {
                                if (entry.Key is GameObject instance && instance != null) UObject.Destroy(instance);
                                spawned.Remove(entry.Key);
                                destroyedSpawned++;
                            }
                    }
                    if (pooled != null && TryGetReferenceValue(pooled, prefab, out object value))
                    {
                        if (value is IEnumerable instances)
                            foreach (object instance in instances.Cast<object>().ToArray())
                                if (instance is GameObject gameObject && gameObject != null)
                                {
                                    UObject.Destroy(gameObject);
                                    destroyedPooled++;
                                }
                        RemoveReferenceKey(pooled, prefab);
                    }
                }
                log.Info($"Removed module scene pools before unload: prefabs={_scenePoolPrefabs.Count}, " +
                         $"pooledObjects={destroyedPooled}, spawnedObjects={destroyedSpawned}");
                _poolCleanupFailure = null;
                _scenePoolPrefabs.Clear();
            }
            catch (Exception exception)
            {
                _poolCleanupFailure = exception.Message;
                log.Error(exception, "Remove Any 3 scene ObjectPool entries");
            }
        }

        private void AddPoolPrefab(GameObject prefab)
        {
            if (prefab == null || _scenePoolPrefabs.Any(item => ReferenceEquals(item, prefab))) return;
            _scenePoolPrefabs.Add(prefab);
            if (!_auditedPoolPrefabs.Any(item => ReferenceEquals(item, prefab))) _auditedPoolPrefabs.Add(prefab);
        }

        private static IDictionary EntryDictionary(ModuleContext context, string fieldName) =>
            context.Entry?.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(context.Entry) as IDictionary;

        private static IDictionary TryGetPoolDictionary(string fieldName)
        {
            ObjectPool pool = typeof(ObjectPool).GetField("_instance",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) as ObjectPool;
            return pool?.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(pool) as IDictionary;
        }

        private static bool ContainsReference(IDictionary dictionary, object key)
        {
            foreach (DictionaryEntry entry in dictionary)
                if (ReferenceEquals(entry.Key, key)) return true;
            return false;
        }

        private static bool TryGetReferenceValue(IDictionary dictionary, object key, out object value)
        {
            foreach (DictionaryEntry entry in dictionary)
                if (ReferenceEquals(entry.Key, key)) { value = entry.Value; return true; }
            value = null;
            return false;
        }

        private static void RemoveReferenceKey(IDictionary dictionary, object key)
        {
            object actual = null;
            foreach (DictionaryEntry entry in dictionary)
                if (ReferenceEquals(entry.Key, key))
                {
                    actual = entry.Key;
                    break;
                }
            if (actual != null) dictionary.Remove(actual);
        }

        private static DictionaryEntry[] SnapshotEntries(IDictionary dictionary)
        {
            List<DictionaryEntry> entries = new List<DictionaryEntry>(dictionary.Count);
            IDictionaryEnumerator enumerator = dictionary.GetEnumerator();
            while (enumerator.MoveNext()) entries.Add(enumerator.Entry);
            return entries.ToArray();
        }

        private static string SafeName(GameObject gameObject)
        {
            try { return gameObject == null ? "destroyed" : gameObject.name; }
            catch (Exception) { return "unavailable"; }
        }
    }
}
