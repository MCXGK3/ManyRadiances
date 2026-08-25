using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine.SceneManagement;
using UObject = UnityEngine.Object;

namespace ManyRadiances.Runtime
{
    internal sealed class AnyRadianceMusicSnapshot
    {
        private object _cue;
        private Array _channelInfos;
        private object _channelInfo;
        private FieldInfo _channelInfosField;
        private FieldInfo _clipField;
        private object _originalClip;

        public void Apply(ModuleContext context, Scene scene)
        {
            Restore(context.Log);
            AudioClip moduleClip = FindModuleMusic(context);
            GameObject bossControl = Resources.FindObjectsOfTypeAll<GameObject>().FirstOrDefault(gameObject =>
                gameObject != null && gameObject.scene == scene && gameObject.name == "Boss Control");
            PlayMakerFSM control = bossControl?.GetComponents<PlayMakerFSM>()
                .FirstOrDefault(fsm => fsm.FsmName == "Control");
            FsmState titleUp = control?.FsmStates?.FirstOrDefault(state => state.Name == "Title Up");
            ApplyMusicCue action = titleUp?.Actions?.OfType<ApplyMusicCue>().FirstOrDefault();
            object cue = action?.musicCue?.Value;
            if (cue == null) throw new InvalidOperationException("Boss Control/Control/Title Up MusicCue was not found");

            FieldInfo channelInfosField = FindField(cue.GetType(), "channelInfos");
            Array channelInfos = channelInfosField?.GetValue(cue) as Array;
            if (channelInfos == null || channelInfos.Length == 0)
                throw new InvalidOperationException("MusicCue.channelInfos was empty");
            object channelInfo = channelInfos.GetValue(0);
            FieldInfo clipField = FindField(channelInfo?.GetType(), "clip");
            if (clipField == null) throw new MissingFieldException("MusicCue.MusicChannelInfo", "clip");

            _cue = cue;
            _channelInfos = channelInfos;
            _channelInfo = channelInfo;
            _channelInfosField = channelInfosField;
            _clipField = clipField;
            _originalClip = clipField.GetValue(channelInfo);
            SetClip(moduleClip);
            context.Log.Info($"Applied host-owned module music '{moduleClip.name}' and captured original cue clip");
        }

        public void Restore(ModuleLog log)
        {
            if (_cue == null) return;
            try
            {
                if (!(_cue is UObject unityObject) || unityObject != null)
                {
                    SetClip(_originalClip);
                    log?.Info("Restored original Absolute Radiance MusicCue clip");
                }
            }
            catch (Exception exception)
            {
                log?.Error(exception, "Restore original MusicCue");
            }
            finally
            {
                _cue = null;
                _channelInfos = null;
                _channelInfo = null;
                _channelInfosField = null;
                _clipField = null;
                _originalClip = null;
            }
        }

        private void SetClip(object clip)
        {
            _clipField.SetValue(_channelInfo, clip);
            _channelInfos.SetValue(_channelInfo, 0);
            _channelInfosField.SetValue(_cue, _channelInfos);
        }

        private static AudioClip FindModuleMusic(ModuleContext context)
        {
            FieldInfo field = context.Entry.GetType().GetField("AudioClips",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (!(field?.GetValue(context.Entry) is IDictionary clips) || !clips.Contains("Music") ||
                !(clips["Music"] is AudioClip music) || music == null)
                throw new InvalidOperationException("Entry AudioClips['Music'] is unavailable");
            return music;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }
    }
}
