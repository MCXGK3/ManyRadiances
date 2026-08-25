using Modding;
using Modding.Delegates;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Hosts the exact legacy RNGRadiance build without keeping its unrelated F9 debug shortcut alive.
    /// The upstream Unload method omits HeroUpdateHook, so this adapter owns all three delegates explicitly.
    /// </summary>
    public sealed class RngRadianceAdapter : ExternalAdapterBase
    {
        public const string ExactSha256 =
            "d9e247ea91a08b55f2c6812842eba4ab2e721063a4c983d753fd65c04d1a9c19";

        private const BindingFlags AllInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private On.PlayMakerFSM.hook_OnEnable _radianceHook;
        private Action _heroUpdateHook;
        private LanguageGetProxy _languageHook;
        private MethodInfo _unload;
        private FieldInfo _settingsField;
        private FieldInfo _enabledField;
        private RngOrbCompatibilitySession _orbSession;

        public RngRadianceAdapter(LeakAuditor auditor, PreloadBroker preloads)
            : base(auditor, preloads) { }

        public override string Id => "rngRadiance";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!string.Equals(context.Descriptor.Id, "rng-radiance", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(context.Manifest.Sha256, ExactSha256, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", "rngRadiance is bound to the exact audited RNGRadiance 1.0.1.4 DLL");
            if (!string.Equals(context.Manifest.EntryType, "RNGRadiance.RNGRadiance", StringComparison.Ordinal))
                result.AddError("adapter.entry", "rngRadiance expects RNGRadiance.RNGRadiance");
            if (context.Manifest.Capabilities?.NativeUnload != true)
                result.AddError("adapter.capability", "rngRadiance requires the known public Unload method");
            if (!context.Manifest.Cleanup.RemoveComponentTypes.Contains("any1") ||
                !context.Manifest.Cleanup.RemoveComponentTypes.Contains("Any1.BeamSweeperClone"))
                result.AddError("adapter.cleanup", "rngRadiance must remove both legacy scene Behaviour types");

            try
            {
                EnsureBindings(context);
            }
            catch (Exception exception)
            {
                result.AddError("adapter.binding", exception.Message);
            }
            return result;
        }

        public override IEnumerator Prepare(ModuleContext context)
        {
            EnsureBindings(context);
            if (_orbSession == null) _orbSession = new RngOrbCompatibilitySession(context);
            context.Log.Info(
                "RNGRadiance exact lifecycle prepared; orb size/speed and ObjectPool ownership are host-managed, " +
                "and its unused Absolute Radiance preload is intentionally not cloned");
            IEnumerator prepare = base.Prepare(context);
            while (prepare.MoveNext()) yield return prepare.Current;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            EnsureBindings(context);
            if (_orbSession == null) _orbSession = new RngOrbCompatibilitySession(context);
            _orbSession.BeginActivation();
            RngOrbCompatibilityProxy.Register(context.Assembly, _orbSession);
            SetInternalEnabled(context, true);
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            // Initialize installs this debug shortcut even though it is unrelated to the boss implementation.
            ModHooks.HeroUpdateHook -= _heroUpdateHook;
            context.Log.Info(
                "RNGRadiance active; retained Radiance FSM/language hooks and suppressed the upstream F9 scene shortcut");
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            _orbSession?.Cleanup("module deactivation");
            IEnumerator cleanup = Cleanup(context, () =>
            {
                try
                {
                    _unload.Invoke(context.Entry, null);
                }
                catch (Exception exception)
                {
                    Exception cause = exception is TargetInvocationException invocation &&
                                      invocation.InnerException != null
                        ? invocation.InnerException
                        : exception;
                    context.Log.Error(cause,
                        "RNGRadiance upstream Unload failed; continuing with host-owned delegate cleanup");
                }
                finally
                {
                    DetachKnownHooks();
                    SetInternalEnabled(context, false);
                    RngOrbCompatibilityProxy.Unregister(context.Assembly, _orbSession);
                }
            });
            while (cleanup.MoveNext()) yield return cleanup.Current;
            context.Log.Info(
                "RNGRadiance inactive; all known hooks detached and scene Behaviours scheduled for destruction");
        }

        public override ModuleAuditResult Audit(ModuleContext context)
        {
            ModuleAuditResult result = base.Audit(context);
            _orbSession?.AppendAudit(result);
            return result;
        }

        private void EnsureBindings(ModuleContext context)
        {
            if (_radianceHook != null) return;
            Type entryType = context.Entry?.GetType() ??
                             throw new InvalidOperationException("RNGRadiance Entry is unavailable");
            MethodInfo radiance = RequireMethod(entryType, "RadFSM");
            MethodInfo heroUpdate = RequireMethod(entryType, "SelfUpdate");
            MethodInfo language = RequireMethod(entryType, "langet");
            _unload = RequireMethod(entryType, "Unload");
            _radianceHook = (On.PlayMakerFSM.hook_OnEnable)Delegate.CreateDelegate(
                typeof(On.PlayMakerFSM.hook_OnEnable), context.Entry, radiance, true);
            _heroUpdateHook = (Action)Delegate.CreateDelegate(
                typeof(Action), context.Entry, heroUpdate, true);
            _languageHook = (LanguageGetProxy)Delegate.CreateDelegate(
                typeof(LanguageGetProxy), context.Entry, language, true);

            _settingsField = entryType.GetField("mySettings", AllInstance) ??
                             throw new MissingFieldException(entryType.FullName, "mySettings");
            object settings = _settingsField.GetValue(context.Entry) ??
                              throw new InvalidOperationException("RNGRadiance mySettings was null");
            _enabledField = settings.GetType().GetField("on", AllInstance) ??
                            throw new MissingFieldException(settings.GetType().FullName, "on");
            if (_enabledField.FieldType != typeof(bool))
                throw new InvalidOperationException("RNGRadiance Settings.on is not Boolean");
        }

        private void SetInternalEnabled(ModuleContext context, bool enabled)
        {
            object settings = _settingsField.GetValue(context.Entry);
            if (settings == null)
            {
                settings = Activator.CreateInstance(_settingsField.FieldType);
                _settingsField.SetValue(context.Entry, settings);
            }
            _enabledField.SetValue(settings, enabled);
            context.Log.Info($"RNGRadiance host-managed Settings.on={enabled}");
        }

        private void DetachKnownHooks()
        {
            if (_radianceHook != null) On.PlayMakerFSM.OnEnable -= _radianceHook;
            if (_heroUpdateHook != null) ModHooks.HeroUpdateHook -= _heroUpdateHook;
            if (_languageHook != null) ModHooks.LanguageGetHook -= _languageHook;
        }

        private static MethodInfo RequireMethod(Type type, string name) =>
            type.GetMethod(name, AllInstance, null, Type.EmptyTypes, null) ??
            type.GetMethods(AllInstance).SingleOrDefault(method => method.Name == name) ??
            throw new MissingMethodException(type.FullName, name);
    }
}
