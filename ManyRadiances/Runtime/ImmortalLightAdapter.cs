using System;
using System.Collections;
using System.Reflection;

namespace ManyRadiances.Runtime
{
    /// <summary>
    /// Temporarily opts the exact supported ImmortalLight build into boss sequences.
    /// Its own setting defaults to false, while ManyRadiances owns the Pantheon switch.
    /// </summary>
    public sealed class ImmortalLightAdapter : NativeToggleAdapter
    {
        private const string EntryType = "ImmortalLight.ImmortalLight";
        private const string ExactHash =
            "f24ad23bb242aa778d59868febf83cdb40df16f8f5eb2029fb68551a3b634e9b";

        private object _settings;
        private FieldInfo _pantheonField;
        private bool _originalValue;
        private bool _hasOverride;

        public ImmortalLightAdapter(LeakAuditor auditor, PreloadBroker preloads)
            : base(auditor, preloads) { }

        public override string Id => "immortalLight";

        public override ModuleValidationResult Validate(ModuleContext context)
        {
            ModuleValidationResult result = base.Validate(context);
            if (!string.Equals(context.Manifest.EntryType, EntryType, StringComparison.Ordinal))
                result.AddError("adapter.entry", $"immortalLight requires Entry type {EntryType}");
            if (!string.Equals(context.Manifest.Sha256, ExactHash, StringComparison.OrdinalIgnoreCase))
                result.AddError("adapter.hash", $"immortalLight requires exact SHA-256 {ExactHash}");
            if (FindBindings(context.Entry, out _, out _) == false)
                result.AddError("adapter.setting", "ImmortalLight setting.inPantheon was not found");
            return result;
        }

        public override IEnumerator Activate(ModuleContext context)
        {
            RestoreOverride(context.Log, "before activation");
            IEnumerator activation = base.Activate(context);
            while (activation.MoveNext()) yield return activation.Current;

            if (!context.IsBossSequenceActivation) yield break;
            if (!FindBindings(context.Entry, out object settings, out FieldInfo field))
                throw new MissingFieldException(EntryType, "setting.inPantheon");

            _settings = settings;
            _pantheonField = field;
            _originalValue = Convert.ToBoolean(field.GetValue(settings));
            _hasOverride = true;
            field.SetValue(settings, true);
            context.Log.Info($"Temporarily forced ImmortalLight inPantheon=true; original={_originalValue}");
        }

        public override IEnumerator Deactivate(ModuleContext context)
        {
            RestoreOverride(context.Log, "safe-scene deactivation");
            IEnumerator cleanup = base.Deactivate(context);
            while (cleanup.MoveNext()) yield return cleanup.Current;
        }

        private void RestoreOverride(ModuleLog log, string reason)
        {
            if (!_hasOverride) return;
            try
            {
                if (_settings != null && _pantheonField != null)
                    _pantheonField.SetValue(_settings, _originalValue);
                log?.Info($"Restored ImmortalLight inPantheon={_originalValue}; reason={reason}");
            }
            catch (Exception exception)
            {
                log?.Error(exception, "Restore ImmortalLight Pantheon setting");
            }
            finally
            {
                _settings = null;
                _pantheonField = null;
                _hasOverride = false;
            }
        }

        private static bool FindBindings(Modding.Mod entry, out object settings, out FieldInfo pantheonField)
        {
            settings = null;
            pantheonField = null;
            FieldInfo settingsField = entry?.GetType().GetField(
                "setting", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            settings = settingsField?.GetValue(entry);
            pantheonField = settings?.GetType().GetField(
                "inPantheon", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return settings != null && pantheonField != null && pantheonField.FieldType == typeof(bool);
        }
    }
}
