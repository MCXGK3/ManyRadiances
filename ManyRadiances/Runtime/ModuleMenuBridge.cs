using Modding;
using Modding.Menu;
using Modding.Menu.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public sealed class ModuleMenuBridge
    {
        private readonly ModuleCatalog _catalog;
        private readonly LoadoutManager _loadouts;
        private readonly ModuleHost _host;
        private readonly SwitchCoordinator _switcher;
        private readonly RadianceAppearanceArbiter _appearance;
        private readonly RuntimeLog _log;
        private readonly Action _pendingChanged;
        private MenuScreen _root;
        private MenuScreen _generalPage;
        private MenuScreen _modulesPage;
        private MenuScreen _settingsPage;
        private MenuScreen _diagnosticsPage;
        private string _lastMenuAction;

        public ModuleMenuBridge(
            ModuleCatalog catalog,
            LoadoutManager loadouts,
            ModuleHost host,
            SwitchCoordinator switcher,
            RadianceAppearanceArbiter appearance,
            RuntimeLog log,
            Action pendingChanged = null)
        {
            _catalog = catalog;
            _loadouts = loadouts;
            _host = host;
            _switcher = switcher;
            _appearance = appearance;
            _log = log;
            _pendingChanged = pendingChanged;
        }

        public MenuScreen BuildRoot(MenuScreen modListMenu)
        {
            DestroyScreen(_root);
            MenuBuilder builder = MenuUtils.CreateMenuBuilderWithBackButton(
                "ManyRadiance", modListMenu, out _);
            builder.AddContent(RegularGridLayout.CreateVerticalLayout(105f), content =>
            {
                AddNavigation(content, T("常规设置", "General Settings"),
                    T("设置总开关、五门和辐光外观", "Configure the main switch, P5 and Radiance appearance"),
                    () => RebuildGeneral(builder.Screen));
                AddNavigation(content, T("辐光模块", "Radiance Modules"),
                    T("选择下一场要挑战的辐光", "Choose the Radiance for the next fight"),
                    () => RebuildModules(builder.Screen));
                AddNavigation(content, T("模块设置", "Module Settings"),
                    T("调整所选模块的额外选项", "Adjust extra options for selected modules"),
                    () => RebuildSettings(builder.Screen));
                AddNavigation(content, T("运行诊断", "Diagnostics"),
                    T("查看错误、清理情况和日志位置", "View errors, cleanup results and the log location"),
                    () => RebuildDiagnostics(builder.Screen));
            });
            _root = builder.Build();
            MenuPresentation.AttachDirtyWarning(_root, _switcher, _log,
                T("⚠ 目前存在污染模块，请重启游戏", "⚠ A module was not fully cleaned up. Please restart the game"));
            return _root;
        }

        private MenuScreen RebuildGeneral(MenuScreen parent)
        {
            DestroyScreen(_generalPage);
            return _generalPage = BuildGeneral(parent);
        }

        private MenuScreen RebuildModules(MenuScreen parent)
        {
            DestroyScreen(_modulesPage);
            return _modulesPage = BuildModules(parent);
        }

        private MenuScreen RebuildSettings(MenuScreen parent)
        {
            DestroyScreen(_settingsPage);
            return _settingsPage = BuildModuleSettings(parent);
        }

        private MenuScreen RebuildDiagnostics(MenuScreen parent)
        {
            DestroyScreen(_diagnosticsPage);
            return _diagnosticsPage = BuildDiagnostics(parent);
        }

        private MenuScreen BuildGeneral(MenuScreen returnScreen)
        {
            string pendingName = T("待生效状态", "Pending Changes");
            string radianceSkinChoice = T(
                $"启用 RadianceSkin 外观（{_appearance.SelectedSkinName}）",
                $"Use RadianceSkin ({_appearance.SelectedSkinName})");
            string[] appearanceValues = _appearance.IsRadianceSkinSelectable
                ? new[]
                {
                    T("使用模组辐光外观", "Use Boss Module"), radianceSkinChoice,
                    T("强制原版外观", "Force Vanilla")
                }
                : new[] { T("使用模组辐光外观", "Use Boss Module"), T("强制原版外观", "Force Vanilla") };
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>
            {
                new IMenuMod.MenuEntry(
                    T("启用 ManyRadiance", "Enable ManyRadiance"),
                    new[] { T("启用", "Enabled"), T("禁用", "Disabled") },
                    T("下一次切换场景后，完全停用本模组的所有功能。",
                        "After the next scene change, completely disables all features of this mod."),
                    index => SetHostEnabled(index == 0), () => _loadouts.HostEnabled ? 0 : 1),
                new IMenuMod.MenuEntry(
                    T("在万神殿启动", "Enable in Pantheon 5"),
                    new[] { T("启用", "Enabled"), T("禁用", "Disabled") },
                    T("使选择的辐光出现在五门中。", "Makes the selected Radiance appear in Pantheon 5."),
                    index => SetPantheon(index == 0), () => _loadouts.EnableInPantheons ? 0 : 1),
                new IMenuMod.MenuEntry(
                    T("辐光外观来源", "Radiance Appearance"), appearanceValues,
                    T("如有安装 RadianceSkin，可进行联动。", "Links with RadianceSkin when it is installed."),
                    SetAppearanceIndex, GetAppearanceIndex),
                ReadOnly("RadianceSkin", RadianceSkinStatusText(),
                    T($"当前皮肤为 {_appearance.SelectedSkinName}，皮肤本身在 RadianceSkin 中选择。",
                        $"Current skin: {_appearance.SelectedSkinName}. Choose the skin in RadianceSkin.")),
                ReadOnly(pendingName, PendingStatusText())
            };
            MenuScreen screen = MenuUtils.CreateMenuScreen(
                T("ManyRadiance / 常规设置", "ManyRadiance / General Settings"), entries, returnScreen);
            MenuPresentation.AttachMarquee(screen, pendingName, PendingStatusText, _log);
            return screen;
        }

        private MenuScreen BuildModules(MenuScreen returnScreen)
        {
            string explanationName = T("说明", "Note");
            string explanation = T(
                "大型替换只能生效一个，切换 Mod 后下次进入辐光场景生效。",
                "Only one major replacement can be active. Module changes apply the next time you enter a Radiance scene.");
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>
            {
                ReadOnly(explanationName, explanation)
            };
            foreach (ModuleDescriptor module in _catalog.Modules
                         .OrderBy(item => item.Manifest?.LoadPhase)
                         .ThenBy(item => item.Manifest?.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                ModuleDescriptor captured = module;
                string menuName = ModuleMenuName(module);
                string warning = WarningText(module);
                if (!module.IsUsable)
                {
                    entries.Add(ReadOnly(menuName, T("暂不可用", "Unavailable"),
                        T("请在“运行诊断”中查看缺少的文件或前置。", "See Diagnostics for missing files or dependencies.")));
                    continue;
                }
                if (module.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired ||
                    module.State == ModuleRuntimeState.RestartRequired)
                {
                    entries.Add(ReadOnly(menuName, T("仅重启后生效", "Applies After Restart"),
                        Describe(module)));
                    continue;
                }

                if ((module.Manifest.Modes?.Count ?? 0) > 0)
                {
                    string[] values = module.Manifest.Modes
                        .Select(ModeName)
                        .Concat(new[] { T("关闭", "Disabled") })
                        .ToArray();
                    entries.Add(new IMenuMod.MenuEntry(
                        menuName,
                        values,
                        Describe(module) + "。" +
                        T("依次选择普通、困难或关闭。", "Choose Normal, Hard or Disabled."),
                        index => TrySetMode(captured, index),
                        () => ModeIndex(captured)));
                }
                else
                {
                    entries.Add(new IMenuMod.MenuEntry(
                        menuName,
                        string.IsNullOrWhiteSpace(warning)
                            ? new[] { T("启用", "Enabled"), T("禁用", "Disabled") }
                            : new[] { T("已启用（含崩溃风险）", "Enabled (Crash Risk)"), T("禁用", "Disabled") },
                        Describe(module),
                        index => TryToggle(captured, index == 0),
                        () => _loadouts.Pending.Contains(captured.Id) ? 0 : 1));
                }
            }
            MenuScreen screen = MenuUtils.CreateMenuScreen(
                T("ManyRadiance / 辐光模块", "ManyRadiance / Radiance Modules"), entries, returnScreen);
            MenuPresentation.AttachMarquee(screen, explanationName, () => explanation, _log, 520f);
            return screen;
        }

        private MenuScreen BuildModuleSettings(MenuScreen returnScreen)
        {
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>();
            PrepareSelectedModules(entries);
            foreach (ModuleContext context in _host.Contexts.OrderBy(item => item.Manifest.DisplayName))
            {
                if (string.Equals(context.Manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(ReadOnly(context.Manifest.DisplayName,
                        T("由 ManyRadiance 管理", "Managed by ManyRadiance"),
                        T("此模块的雕像、存档与五门选择由 ManyRadiance 统一管理。",
                            "ManyRadiance manages this module's statue, save and Pantheon choices.")));
                    continue;
                }
                if (string.Equals(context.Manifest.Adapter, "radianceExtras", StringComparison.OrdinalIgnoreCase))
                {
                    AddRadianceExtrasSettings(context, entries);
                    continue;
                }
                if (context.Entry is IMenuMod menuMod)
                {
                    try
                    {
                        List<IMenuMod.MenuEntry> forwarded = menuMod.GetMenuData(null) ?? new List<IMenuMod.MenuEntry>();
                        for (int index = 0; index < forwarded.Count; index++)
                        {
                            IMenuMod.MenuEntry original = forwarded[index];
                            bool hostManagedToggle =
                                string.Equals(context.Manifest.Adapter, "biblicalLasers",
                                    StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(context.Manifest.Adapter, "rngRadiance",
                                    StringComparison.OrdinalIgnoreCase);
                            if (hostManagedToggle &&
                                (index == 0 || (original.Name ?? string.Empty).IndexOf("Mod On",
                                    StringComparison.OrdinalIgnoreCase) >= 0))
                                continue;
                            IMenuMod.MenuEntry copy = original;
                            copy.Name = $"{context.Manifest.DisplayName}: {original.Name}";
                            entries.Add(copy);
                        }
                    }
                    catch (Exception exception)
                    {
                        context.Log.Error(exception, "Build standard module settings menu");
                        entries.Add(ReadOnly(context.Manifest.DisplayName, T("菜单错误", "Menu Error"), exception.Message));
                    }
                }
                else if (context.Entry is ICustomMenuMod)
                {
                    entries.Add(ReadOnly(context.Manifest.DisplayName, T("需要专用适配器", "Adapter Required"),
                        T("不会自动信任任意 ICustomMenuMod 页面。", "Arbitrary ICustomMenuMod screens are not auto-trusted.")));
                }
            }

            if (entries.Count == 0)
                entries.Add(ReadOnly(T("暂无可转接设置", "No Forwarded Settings"), "—",
                    T("模块首次准备并创建 Entry 后，其标准 IMenuMod 设置会显示在这里。",
                        "Standard IMenuMod settings appear after a module Entry is first prepared.")));
            return MenuUtils.CreateMenuScreen(T("ManyRadiance / 模块设置", "ManyRadiance / Module Settings"), entries, returnScreen);
        }

        private void PrepareSelectedModules(ICollection<IMenuMod.MenuEntry> entries)
        {
            foreach (string id in _loadouts.Pending.GetModuleIds().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ModuleDescriptor descriptor = _catalog.Find(id);
                if (descriptor?.IsUsable != true || descriptor.State == ModuleRuntimeState.Active ||
                    descriptor.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired) continue;
                try
                {
                    _host.PrepareSynchronously(descriptor, _loadouts.Pending, startupActivation: false);
                }
                catch (Exception exception)
                {
                    _log.Error($"Prepare module settings for {id}: {exception}");
                    entries.Add(ReadOnly(descriptor.Manifest.DisplayName, T("设置准备失败", "Settings Unavailable"),
                        exception.Message));
                }
            }
        }

        private static void AddRadianceExtrasSettings(
            ModuleContext context,
            ICollection<IMenuMod.MenuEntry> entries)
        {
            AddEnum("Xero 剑", "Xero Swords", "xyn", new[] { T("启用", "Enabled"), T("禁用", "Disabled") });
            AddEnum("水晶猎手", "Crystal Hunters", "cyn", new[] { T("启用", "Enabled"), T("禁用", "Disabled") });
            AddEnum("守望者骑士", "Watcher Knights", "myn", new[] { T("启用", "Enabled"), T("禁用", "Disabled") });
            AddEnum("马科斯盾", "Markoth Shields", "syn", new[] { T("启用", "Enabled"), T("禁用", "Disabled") });
            AddEnum("剑数量", "Sword Count", "swordamount", new[] { "2", "4" });
            AddEnum("守望者数量", "Watcher Count", "miniamount", new[] { "2", "4", "6" });

            void AddEnum(string zh, string en, string fieldName, string[] values)
            {
                FieldInfo field = context.Entry.GetType().GetField(fieldName,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field == null) return;
                entries.Add(new IMenuMod.MenuEntry(
                    context.Manifest.DisplayName + ": " + T(zh, en), values,
                    T("此设置会保存，并在该模块启用时使用。",
                        "This setting is saved and used whenever the module is enabled."),
                    index =>
                    {
                        int bounded = Math.Max(0, Math.Min(index, values.Length - 1));
                        field.SetValue(context.Entry, Enum.ToObject(field.FieldType, bounded));
                        RadianceExtrasAdapter.NormalizeCounts(context.Entry);
                        context.Log.Info($"Trusted settings bridge wrote {fieldName}={bounded}");
                    },
                    () => Math.Max(0, Math.Min(Convert.ToInt32(field.GetValue(context.Entry)), values.Length - 1))));
            }
        }

        private MenuScreen BuildDiagnostics(MenuScreen returnScreen)
        {
            ConflictResolution pending = _switcher.ValidatePending();
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>
            {
                ReadOnly(T("运行时锁定", "Runtime Lock"), _switcher.IsDirty ? T("污染 / 必须重启", "Dirty / Restart") :
                    _switcher.IsRestartLocked ? T("需要重启", "Restart Required") : T("正常", "Clean")),
                ReadOnly(T("整体开关", "Host Switch"), _loadouts.HostEnabled
                    ? T("启用", "Enabled") : T("禁用", "Disabled")),
                ReadOnly(T("活动模块", "Active"), _switcher.ActiveModules.Count == 0 ? T("原版", "Vanilla") :
                    string.Join(", ", _switcher.ActiveModules.Select(module => module.Id))),
                ReadOnly(T("待应用组合", "Pending Combination"),
                    string.Join(", ", _loadouts.Pending.GetModuleIds().DefaultIfEmpty(T("原版", "Vanilla")))),
                ReadOnly(T("变更状态", "Change State"), _switcher.HasPendingChange ?
                    T("下次安全进入时应用", "Pending next safe entry") : T("已应用", "Applied")),
                ReadOnly(T("万神殿支持", "Pantheon Support"), _loadouts.EnableInPantheons
                    ? T("启用（原版结算保护）", "Enabled (vanilla ending guard)") : T("禁用", "Disabled"),
                    _switcher.PantheonBlockers.Count == 0 ? T("无阻止模块", "No blocking modules") :
                    T("阻止模块：", "Blocked by: ") + string.Join(", ", _switcher.PantheonBlockers)),
                ReadOnly(T("外观仲裁", "Appearance Arbitration"),
                    $"{_appearance.EffectiveMode} / {_appearance.Status}"),
                ReadOnly(T("待应用校验", "Pending Validation"), pending.IsValid ? T("有效", "Valid") : T("已阻止", "Blocked"),
                    string.Join("; ", pending.Errors.Concat(pending.Warnings))),
                ReadOnly(T("最近菜单操作", "Last Menu Action"),
                    string.IsNullOrWhiteSpace(_lastMenuAction) ? T("无", "None") : _lastMenuAction),
                ReadOnly(T("最近运行失败", "Last Runtime Failure"),
                    string.IsNullOrWhiteSpace(_switcher.LastFailure) ? T("无", "None") : T("存在", "Present"),
                    _switcher.LastFailure),
                ReadOnly(T("本次会话日志", "Session Log"), _log.SessionLogPath ?? T("不可用", "Unavailable"))
            };
            foreach (ModuleDescriptor module in _catalog.Modules.Where(item => item.LastAudit != null))
                entries.Add(ReadOnly(module.Manifest.DisplayName,
                    module.LastAudit.IsClean ? T("清理审计通过", "Audit Clean") : T("清理审计失败", "Audit Failed"),
                    string.Join("; ", module.LastAudit.Findings)));
            return MenuUtils.CreateMenuScreen(T("ManyRadiance / 运行诊断", "ManyRadiance / Diagnostics"), entries, returnScreen);
        }

        private void TryToggle(ModuleDescriptor module, bool enabled)
        {
            LoadoutProfile profile = _loadouts.Pending;
            LoadoutProfile snapshot = profile.Clone();
            _loadouts.SetModuleEnabled(module, enabled);
            IReadOnlyList<string> automaticallyRemoved = enabled && module.Manifest.Role == ModuleRole.FullReplacement
                ? _loadouts.RemoveModulesIncompatibleWithBase(module, _catalog)
                : Array.Empty<string>();
            ConflictResolution result = _switcher.ValidatePending();
            if (result.IsValid)
            {
                string removed = automaticallyRemoved.Count == 0
                    ? string.Empty
                    : T($"；自动禁用不兼容模块：{string.Join(", ", automaticallyRemoved)}",
                        $"; automatically disabled incompatible modules: {string.Join(", ", automaticallyRemoved)}");
                string warning = enabled ? WarningText(module) : null;
                string state = enabled && !string.IsNullOrWhiteSpace(warning)
                    ? T("已启用（含崩溃风险）", "Enabled (Crash Risk)")
                    : T(enabled ? "已启用" : "已禁用", enabled ? "Enabled" : "Disabled");
                _lastMenuAction = T(
                    $"{state} {module.Manifest.DisplayName}{removed}",
                    $"{state} {module.Manifest.DisplayName}{removed}");
                _log.Info($"Accepted module toggle: id={module.Id}; enabled={enabled}; removed=[{string.Join(",", automaticallyRemoved)}]; " +
                          LoadoutManager.Describe(_loadouts.Pending));
                if (!string.IsNullOrWhiteSpace(warning))
                    _log.Warn($"Module risk acknowledged by enabling {module.Id}: {warning}");
                _pendingChanged?.Invoke();
                return;
            }

            profile.BaseModuleId = snapshot.BaseModuleId;
            profile.MutatorIds = snapshot.MutatorIds;
            profile.AddonIds = snapshot.AddonIds;
            profile.ModuleModes = snapshot.ModuleModes;
            string errors = string.Join("; ", result.Errors);
            _lastMenuAction = T($"已拒绝 {module.Manifest.DisplayName}：{errors}",
                $"Rejected {module.Manifest.DisplayName}: {errors}");
            _log.Warn($"Rejected module toggle for {module.Id}: {errors}; restored={LoadoutManager.Describe(profile)}");
        }

        private void TrySetMode(ModuleDescriptor module, int index)
        {
            int modeCount = module.Manifest.Modes?.Count ?? 0;
            if (index >= modeCount)
            {
                TryToggle(module, false);
                return;
            }
            if (index < 0) return;

            LoadoutProfile profile = _loadouts.Pending;
            LoadoutProfile snapshot = profile.Clone();
            ModuleMode mode = module.Manifest.Modes[index];
            _loadouts.SetModuleMode(module, mode.Id);
            IReadOnlyList<string> removed = module.Manifest.Role == ModuleRole.FullReplacement
                ? _loadouts.RemoveModulesIncompatibleWithBase(module, _catalog)
                : Array.Empty<string>();
            ConflictResolution result = _switcher.ValidatePending();
            if (result.IsValid)
            {
                _lastMenuAction = T(
                    $"已选择 {module.Manifest.DisplayName} / {ModeName(mode)}",
                    $"Selected {module.Manifest.DisplayName} / {ModeName(mode)}");
                _log.Info($"Accepted module mode: id={module.Id}; mode={mode.Id}; removed=[{string.Join(",", removed)}]; " +
                          LoadoutManager.Describe(profile));
                _pendingChanged?.Invoke();
                return;
            }

            profile.BaseModuleId = snapshot.BaseModuleId;
            profile.MutatorIds = snapshot.MutatorIds;
            profile.AddonIds = snapshot.AddonIds;
            profile.ModuleModes = snapshot.ModuleModes;
            string errors = string.Join("; ", result.Errors);
            _lastMenuAction = T($"已拒绝 {module.Manifest.DisplayName}：{errors}",
                $"Rejected {module.Manifest.DisplayName}: {errors}");
            _log.Warn($"Rejected module mode for {module.Id}: {errors}");
        }

        private int ModeIndex(ModuleDescriptor module)
        {
            if (!_loadouts.Pending.Contains(module.Id)) return module.Manifest.Modes.Count;
            string selected = _loadouts.Pending.GetMode(module.Id);
            int index = module.Manifest.Modes.FindIndex(mode =>
                string.Equals(mode.Id, selected, StringComparison.OrdinalIgnoreCase));
            return index < 0 ? 0 : index;
        }

        private static string ModeName(ModuleMode mode) =>
            Language.Language.CurrentLanguage() == Language.LanguageCode.ZH &&
            !string.IsNullOrWhiteSpace(mode.DisplayNameZh)
                ? mode.DisplayNameZh
                : mode.DisplayName;

        private void SetPantheon(bool enabled)
        {
            _loadouts.EnableInPantheons = enabled;
            _switcher.NotifyPantheonSettingChanged();
            _pendingChanged?.Invoke();
            _lastMenuAction = T(enabled ? "已请求在五门启用" : "已请求在五门关闭",
                enabled ? "Requested enable in P5" : "Requested disable in P5");
            _log.Info($"EnableInPantheons changed to {enabled}");
        }

        private void SetHostEnabled(bool enabled)
        {
            _loadouts.HostEnabled = enabled;
            _switcher.NotifyHostSettingChanged();
            _pendingChanged?.Invoke();
            _lastMenuAction = T(enabled ? "已请求启用 ManyRadiance" : "已请求关闭 ManyRadiance",
                enabled ? "Requested enable ManyRadiance" : "Requested disable ManyRadiance");
            _log.Info($"ManyRadiances host switch changed to {enabled}");
        }

        private void SetAppearanceIndex(int index)
        {
            RadianceAppearanceMode mode = _appearance.IsRadianceSkinSelectable
                ? index == 1 ? RadianceAppearanceMode.RadianceSkin :
                  index == 2 ? RadianceAppearanceMode.Vanilla : RadianceAppearanceMode.Module
                : index == 1 ? RadianceAppearanceMode.Vanilla : RadianceAppearanceMode.Module;
            if (!_appearance.TrySetMode(mode)) return;
            _lastMenuAction = T($"已选择外观来源：{mode}", $"Selected appearance source: {mode}");
            _pendingChanged?.Invoke();
        }

        private int GetAppearanceIndex()
        {
            RadianceAppearanceMode mode = _appearance.EffectiveMode;
            if (_appearance.IsRadianceSkinSelectable)
                return mode == RadianceAppearanceMode.RadianceSkin ? 1 :
                    mode == RadianceAppearanceMode.Vanilla ? 2 : 0;
            return mode == RadianceAppearanceMode.Vanilla ? 1 : 0;
        }

        private string RadianceSkinStatusText()
        {
            string version = string.IsNullOrWhiteSpace(_appearance.DetectedVersion)
                ? T("未安装", "Not Found")
                : _appearance.DetectedVersion;
            string status;
            switch (_appearance.IntegrationState)
            {
                case RadianceSkinIntegrationState.Supported:
                    status = T("成功", "Supported");
                    break;
                case RadianceSkinIntegrationState.Compatible:
                    status = T("实验版", "Experimental");
                    break;
                default:
                    status = T("不支持", "Unsupported");
                    break;
            }
            return $"RS {version} / {status}";
        }

        private string PendingStatusText()
        {
            bool chinese = Language.Language.CurrentLanguage() == Language.LanguageCode.ZH;
            return PendingChangeFormatter.Format(
                _switcher.AppliedProfile ?? _loadouts.Current,
                _loadouts.Pending,
                _switcher.IsHostApplied,
                _loadouts.HostEnabled,
                _switcher.IsPantheonApplied,
                _loadouts.EnableInPantheons,
                _appearance.HasPendingCombatMode,
                _appearance.EffectiveMode,
                ModuleDisplayName,
                ModuleModeName,
                chinese);
        }

        private string ModuleDisplayName(string moduleId) =>
            _catalog.Find(moduleId)?.Manifest?.DisplayName ?? moduleId;

        private string ModuleModeName(string moduleId, string modeId)
        {
            ModuleMode mode = _catalog.Find(moduleId)?.Manifest?.Modes?
                .FirstOrDefault(item => string.Equals(item.Id, modeId, StringComparison.OrdinalIgnoreCase));
            return mode == null ? modeId : ModeName(mode);
        }

        private static IMenuMod.MenuEntry ReadOnly(string name, string value, string description = null) =>
            new IMenuMod.MenuEntry(name, new[] { value ?? "—" }, description, _ => { }, () => 0);

        private static string Describe(ModuleDescriptor module)
        {
            List<string> parts = new List<string>
            {
                RoleName(module.Manifest.Role),
                SupportName(module.Manifest.SupportLevel),
                T("版本 ", "Version ") + module.Manifest.Version
            };
            if (module.Manifest.RequiresMods.Count > 0)
                parts.Add(T("需要：", "Requires: ") + string.Join(", ", module.Manifest.RequiresMods));
            return string.Join(" · ", parts);
        }

        private static string ModuleMenuName(ModuleDescriptor module)
        {
            string displayName = module?.Manifest?.DisplayName ?? module?.Id ?? "—";
            return string.IsNullOrWhiteSpace(WarningText(module)) ? displayName : "⚠ " + displayName;
        }

        private static string WarningText(ModuleDescriptor module)
        {
            ModuleManifest manifest = module?.Manifest;
            if (manifest == null) return null;
            bool chinese = Language.Language.CurrentLanguage() == Language.LanguageCode.ZH;
            return chinese && !string.IsNullOrWhiteSpace(manifest.WarningZh)
                ? manifest.WarningZh
                : manifest.Warning;
        }

        private static string RoleName(ModuleRole role) => T(
            role == ModuleRole.FullReplacement ? "大型替换" : role == ModuleRole.Addon ? "扩展" :
            "普通替换",
            role == ModuleRole.FullReplacement ? "Major Replacement" : role == ModuleRole.Addon ? "Add-on" :
            "Standard Replacement");

        private static string SupportName(ModuleSupportLevel support) => T(
            support == ModuleSupportLevel.StableHotSwitch ? "可切换" :
            support == ModuleSupportLevel.Experimental ? "实验版" : "需要重启",
            support == ModuleSupportLevel.StableHotSwitch ? "Supported" :
            support == ModuleSupportLevel.Experimental ? "Experimental" : "Restart Required");

        private static string T(string chinese, string english) =>
            Language.Language.CurrentLanguage() == Language.LanguageCode.ZH ? chinese : english;

        private static void AddNavigation(ContentArea content, string label, string description, Func<MenuScreen> destination)
        {
            content.AddMenuButton(label.Replace(" ", string.Empty), new MenuButtonConfig
            {
                Label = label,
                Description = new DescriptionInfo { Text = description },
                Proceed = true,
                SubmitAction = _ => UIManager.instance.UIGoToDynamicMenu(destination()),
                CancelAction = null,
                Style = MenuButtonStyle.VanillaStyle
            });
        }

        private static void DestroyScreen(MenuScreen screen)
        {
            if (screen != null && screen.gameObject != null)
                UnityEngine.Object.Destroy(screen.gameObject);
        }
    }
}
