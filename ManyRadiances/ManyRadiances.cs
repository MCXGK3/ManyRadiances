using ManyRadiances.Runtime;
using Modding;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace ManyRadiances
{
    public sealed class ManyRadiances : Mod, IGlobalSettings<Settings>, ICustomMenuMod
    {
        private RuntimeLog _runtimeLog;
        private ModuleCatalog _catalog;
        private PreloadBroker _preloads;
        private DependencyResolver _dependencies;
        private ModuleHost _host;
        private LoadoutManager _loadouts;
        private RadianceAppearanceArbiter _appearance;
        private SwitchCoordinator _switcher;
        private ModuleMenuBridge _menus;
        private RadianceStatueController _statue;
        private bool _firstInitialize = true;
        private bool _hooksInstalled;

        public static ManyRadiances Instance { get; private set; }
        public Settings s_;
        public bool ToggleButtonInsideMenu => false;

        public ManyRadiances() : base("ManyRadiances")
        {
            Instance = this;
            s_ ??= new Settings();
            ComposeRuntime();
        }

        public override string GetVersion() => "0.5.2.1";

        public override List<(string, string)> GetPreloadNames()
        {
            List<(string, string)> requested = _preloads.GetRequestedPreloads();
            RadianceVanillaVisualBaseline.EnsurePreloadRequest(requested);
            _runtimeLog.Info($"GetPreloadNames returning {requested.Count} unique request(s)");
            return requested;
        }

        public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            Instance = this;
            _runtimeLog.Info($"Initialize start; first={_firstInitialize}, preloadScenes={preloadedObjects?.Count ?? 0}");
            if (_firstInitialize)
            {
                _catalog.ValidateRuntimeDependencies(_dependencies);
                _appearance.CaptureVanillaBaseline(preloadedObjects);
                _preloads.Capture(preloadedObjects);
                DetectExternallyLoadedRadianceMods();
                _runtimeLog.Info("Loaded current profile: " + LoadoutManager.Describe(_loadouts.Current));
                _runtimeLog.Info("Loaded pending profile: " + LoadoutManager.Describe(_loadouts.Pending));
                _firstInitialize = false;
            }

            InstallHooks();
            _appearance.Start();
            _switcher.Start();
            _statue.Start();
            _runtimeLog.Info($"Initialize complete; modules={_catalog.Modules.Count}, " +
                             $"sessionLog={_runtimeLog.SessionLogPath ?? "unavailable"}");
        }

        public void ShutdownRuntime()
        {
            _runtimeLog.Info("Unload requested for ManyRadiances host");
            RemoveHooks();
            _statue.Dispose();
            _appearance.Dispose();
            _switcher.Dispose();
            _runtimeLog.Info("ManyRadiances behavior unloaded; catalog, Entry instances and preload baselines remain resident");
        }

        public MenuScreen GetMenuScreen(MenuScreen modListMenu, ModToggleDelegates? toggleDelegates) =>
            _menus.BuildRoot(modListMenu);

        void IGlobalSettings<Settings>.OnLoadGlobal(Settings settings)
        {
            s_ = settings ?? new Settings();
            if (_loadouts == null) return;
            SettingsMigrator.MigrateLegacy(s_, _runtimeLog);
            _loadouts.Reload(s_);
            _loadouts.NormalizeAgainstCatalog(_catalog);
            _switcher?.ReloadAppliedConfiguration();
        }

        Settings IGlobalSettings<Settings>.OnSaveGlobal() => s_;

        private void ComposeRuntime()
        {
            string runtimeRoot = Path.GetDirectoryName(GetType().Assembly.Location);
            string diagnosticRoot = Environment.GetEnvironmentVariable("MANYRADIANCES_LOG_ROOT");
            if (string.IsNullOrWhiteSpace(diagnosticRoot)) diagnosticRoot = runtimeRoot;
            _runtimeLog = new RuntimeLog(Log, LogWarn, LogError, diagnosticRoot);
            string modulesRoot = Path.Combine(runtimeRoot, "Modules");
            string cacheRoot = Path.Combine(runtimeRoot, "Cache");
            _runtimeLog.Info($"Runtime root={runtimeRoot}; diagnostic root={diagnosticRoot}; " +
                             $"session file={_runtimeLog.SessionLogPath ?? "unavailable"}");

            _catalog = new ModuleCatalog(modulesRoot, _runtimeLog);
            _catalog.Scan(BuiltInLegacyAdapter.CreateDescriptors());
            SettingsMigrator.MigrateLegacy(s_, _runtimeLog);
            _loadouts = new LoadoutManager(s_, _runtimeLog);
            _loadouts.NormalizeAgainstCatalog(_catalog);
            _preloads = new PreloadBroker(_catalog, _runtimeLog);
            _dependencies = new DependencyResolver(_runtimeLog);
            AssemblyNormalizer normalizer = new AssemblyNormalizer(cacheRoot, _runtimeLog);
            LeakAuditor auditor = new LeakAuditor(_runtimeLog);
            AdapterRegistry adapters = new AdapterRegistry(auditor, _preloads);
            _host = new ModuleHost(normalizer, _dependencies, _preloads, adapters, _runtimeLog);
            ConflictResolver conflicts = new ConflictResolver(_catalog);
            _appearance = new RadianceAppearanceArbiter(_loadouts, _runtimeLog);
            _switcher = new SwitchCoordinator(_loadouts, conflicts, _host, _appearance, _runtimeLog);
            _statue = new RadianceStatueController(_catalog, _loadouts, _switcher, _appearance, _runtimeLog);
            _appearance.SelectionChanged += _statue.RefreshNow;
            _menus = new ModuleMenuBridge(
                _catalog, _loadouts, _host, _switcher, _appearance, _runtimeLog, _statue.RefreshNow);
        }

        private void InstallHooks()
        {
            if (_hooksInstalled) return;
            On.PlayMakerFSM.OnEnable += OnPlayMakerFsmEnable;
            ModHooks.LanguageGetHook += LanguageGet;
            ModHooks.ApplicationQuitHook += OnApplicationQuit;
            Application.logMessageReceivedThreaded += OnUnityLogMessage;
            _hooksInstalled = true;
            _runtimeLog.Info("Installed host FSM, language, application-quit and Unity error-capture hooks");
        }

        private void DetectExternallyLoadedRadianceMods()
        {
            HashSet<string> knownAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "AnyRadiance", "Ultimatum Radiance", "AnyRadiancePrime", "AtomicRadiance",
                "IronHeadRadiance", "Supernova Radiance", "Uradiance", "DoubleRadiance",
                "PURITY", "test", "AuraRadaiance", "Marmalade", "RadianceExtras", "Abskoth",
                "BiblicallyAccurateLasers", "ImmortalLight", "RNGRadiance", "laser hudiance"
            };
            foreach (IMod mod in ModHooks.GetAllMods(onlyEnabled: true))
            {
                if (ReferenceEquals(mod, this)) continue;
                string assemblyName = mod.GetType().Assembly.GetName().Name;
                if (knownAssemblies.Contains(assemblyName))
                    _switcher.LockForExternalMod($"{mod.GetName()} ({assemblyName})");
            }
        }

        private void OnApplicationQuit()
        {
            _runtimeLog.Info("Application quit observed; active=[" +
                             string.Join(",", _switcher.ActiveModules.Select(module => module.Id)) + "]; pending=" +
                             LoadoutManager.Describe(_loadouts.Pending));
            _runtimeLog.Flush();
        }

        private void OnUnityLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            _runtimeLog.CaptureExternal("UNITY-" + type, condition, stackTrace);
        }

        private void RemoveHooks()
        {
            if (!_hooksInstalled) return;
            On.PlayMakerFSM.OnEnable -= OnPlayMakerFsmEnable;
            ModHooks.LanguageGetHook -= LanguageGet;
            ModHooks.ApplicationQuitHook -= OnApplicationQuit;
            Application.logMessageReceivedThreaded -= OnUnityLogMessage;
            _hooksInstalled = false;
            _runtimeLog.Info("Removed host FSM, language, application-quit and Unity error-capture hooks");
        }

        private void OnPlayMakerFsmEnable(On.PlayMakerFSM.orig_OnEnable orig, PlayMakerFSM self)
        {
            if (ForgottenLightActive() && self != null &&
                self.gameObject.name == "Absolute Radiance" && self.FsmName == "Control")
            {
                _runtimeLog.Info("Applying retained Forgotten Light component to Absolute Radiance/Control");
                BuiltInLegacyAdapter.ApplyToBoss(self.gameObject);
            }
            orig(self);
        }

        private string LanguageGet(string key, string sheetTitle, string original)
        {
            if (_switcher?.IsHostApplied != true) return original;
            if (_statue.TryGetSelection(out ModuleDescriptor rotaelis, out string mode))
            {
                bool hard = string.Equals(mode, "hard", StringComparison.OrdinalIgnoreCase);
                bool purity = string.Equals(rotaelis.Id, "purity-radiance", StringComparison.OrdinalIgnoreCase);
                bool chinese = Language.Language.CurrentLanguage() == Language.LanguageCode.ZH;
                if (purity)
                {
                    switch (key)
                    {
                        case "NAME_FINAL_BOSS":
                        case "ABSOLUTE_RADIANCE_MAIN": return chinese ? "净空" : "PURIFY";
                        case "ABSOLUTE_RADIANCE_SUPER": return hard ? chinese ? "力量解放" : "BOUNDLESS" : string.Empty;
                        case "GG_S_RADIANCE":
                        case "GODSEEKER_RADIANCE_STATUE":
                            return hard
                                ? chinese ? "涤荡万物，死而后生\n[力量解放]" :
                                    "Purifying all things, death gives way to life.\n[Power Unbounded]"
                                : chinese ? "涤荡万物，死而后生" :
                                    "Purifying all things, death gives way to life.";
                    }
                }
                else
                {
                    switch (key)
                    {
                        case "NAME_FINAL_BOSS":
                        case "ABSOLUTE_RADIANCE_MAIN":
                            return hard ? chinese ? "旧日·残阳" : "FORMER SUN" : chinese ? "残阳" : "SUNSET";
                        case "ABSOLUTE_RADIANCE_SUPER":
                            return hard ? chinese ? "万古伊始" : "BEGINNING OF ETERNITY" :
                                chinese ? "现世将尽" : "DOOMSDAY";
                        case "GG_S_RADIANCE":
                        case "GODSEEKER_RADIANCE_STATUE":
                            return hard ? chinese ? "铸造与毁灭旧时代之神" :
                                "The god who forged and destroyed the former era" :
                                chinese ? "旧时代湮灭的余烬" : "Ember of former era";
                    }
                }
            }
            ModuleDescriptor managedStatue = ManagedRestrictedStatueModule();
            if (managedStatue != null)
            {
                bool quasar = string.Equals(managedStatue.Id, "quasar-radiance", StringComparison.OrdinalIgnoreCase);
                switch (key)
                {
                    case "ABSOLUTE_RADIANCE_SUPER": return quasar ? "Eternal Shattered" : "Any";
                    case "ABSOLUTE_RADIANCE_MAIN": return quasar ? "quasar" : original;
                    case "GG_S_RADIANCE": return quasar ? "Shattered Quasar" : "Any Radiance";
                    case "GODSEEKER_RADIANCE_STATUE":
                        return quasar ? "Weakened form of the strongest deity." : "Why.";
                    case "GODSEEKER_ANYRAD_STATUE":
                        return sheetTitle == "CP3"
                            ? quasar ? "Okay.\nReload from main menu to play again." : "k"
                            : original;
                }
            }
            if (!ForgottenLightActive()) return original;
            switch (key)
            {
                case "ABSOLUTE_RADIANCE_SUPER": return "遗忘之光";
                case "GG_S_RADIANCE": return "ForgottenLight";
                case "GODSEEKER_RADIANCE_STATUE": return string.Empty;
                default: return original;
            }
        }

        private ModuleDescriptor ManagedRestrictedStatueModule()
        {
            ModuleDescriptor active = _switcher?.ActiveModules.FirstOrDefault(module =>
                string.Equals(module.Manifest?.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase));
            if (active != null) return active;
            ModuleDescriptor pending = _catalog?.Find(_loadouts?.Pending?.BaseModuleId);
            return string.Equals(pending?.Manifest?.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase)
                ? pending
                : null;
        }

        private bool ForgottenLightActive() => _switcher.ActiveModules.Any(module =>
            module.IsBuiltIn && string.Equals(module.Id, BuiltInLegacyAdapter.ForgottenLightId,
                StringComparison.OrdinalIgnoreCase));
    }
}
