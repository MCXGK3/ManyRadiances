using Modding;
using Modding.Menu;
using Modding.Menu.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ManyRadiances.Runtime
{
    public sealed class ModuleMenuBridge
    {
        private readonly ModuleCatalog _catalog;
        private readonly LoadoutManager _loadouts;
        private readonly ModuleHost _host;
        private readonly SwitchCoordinator _switcher;
        private readonly RuntimeLog _log;
        private readonly Action _pendingChanged;
        private MenuScreen _root;
        private MenuScreen _loadoutsPage;
        private MenuScreen _modulesPage;
        private MenuScreen _settingsPage;
        private MenuScreen _diagnosticsPage;
        private string _lastMenuAction;

        public ModuleMenuBridge(
            ModuleCatalog catalog,
            LoadoutManager loadouts,
            ModuleHost host,
            SwitchCoordinator switcher,
            RuntimeLog log,
            Action pendingChanged = null)
        {
            _catalog = catalog;
            _loadouts = loadouts;
            _host = host;
            _switcher = switcher;
            _log = log;
            _pendingChanged = pendingChanged;
        }

        public MenuScreen BuildRoot(MenuScreen modListMenu)
        {
            DestroyScreen(_root);
            MenuBuilder builder = MenuUtils.CreateMenuBuilderWithBackButton(
                T("多辐光运行时", "ManyRadiances Runtime"), modListMenu, out _);
            builder.AddContent(RegularGridLayout.CreateVerticalLayout(105f), content =>
            {
                AddNavigation(content, T("配置档", "Loadouts"),
                    T("管理下一次进入辐光时应用的命名配置档", "Manage the named loadout pending for the next Radiance entry"),
                    () => RebuildLoadouts(builder.Screen));
                AddNavigation(content, T("辐光模块", "Modules"),
                    T("启用模块并查看兼容性", "Enable modules and inspect compatibility"),
                    () => RebuildModules(builder.Screen));
                AddNavigation(content, T("模块设置", "Module Settings"),
                    T("转接已经载入模块的标准设置", "Forward standard settings from loaded module entries"),
                    () => RebuildSettings(builder.Screen));
                AddNavigation(content, T("运行诊断", "Diagnostics"),
                    T("查看活动、待应用、锁定和清理审计状态", "Inspect Active, Pending, lock and cleanup audit status"),
                    () => RebuildDiagnostics(builder.Screen));
            });
            _root = builder.Build();
            return _root;
        }

        private MenuScreen RebuildLoadouts(MenuScreen parent)
        {
            DestroyScreen(_loadoutsPage);
            return _loadoutsPage = BuildLoadouts(parent);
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

        private MenuScreen BuildLoadouts(MenuScreen returnScreen)
        {
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>();
            string[] names = _loadouts.Profiles.Select(profile => profile.Name).ToArray();
            entries.Add(new IMenuMod.MenuEntry(
                T("待应用配置档", "Pending Loadout"), names,
                T("选择和修改只会在离开战斗并安全地重新进入 GG_Radiance 时生效。",
                    "Selection and edits apply only after leaving combat and safely re-entering GG_Radiance."),
                index => { if (index >= 0 && index < _loadouts.Profiles.Count) _loadouts.SelectPending(_loadouts.Profiles[index].Id); },
                () => Math.Max(0, _loadouts.Profiles.ToList().FindIndex(profile => profile.Id == _loadouts.Pending.Id))));
            entries.Add(ReadOnly(T("当前已应用", "Currently Applied"), _loadouts.Current.Name));
            entries.Add(new IMenuMod.MenuEntry(
                T("创建配置档", "Create Loadout"), new[] { "—", T("创建副本", "Create Copy") },
                T("复制当前待应用配置档。", "Creates a named copy of the pending loadout."),
                index => { if (index == 1) CreateCopy(); }, () => 0));
            string[] renameChoices =
            {
                _loadouts.Pending.Name, T("原版", "Vanilla"), T("练习", "Practice"),
                T("叠加", "Stacked"), T("挑战", "Challenge"),
                T("配置档 1", "Loadout 1"), T("配置档 2", "Loadout 2"),
                T("配置档 3", "Loadout 3"), T("配置档 4", "Loadout 4")
            };
            entries.Add(new IMenuMod.MenuEntry(
                T("重命名待应用配置档", "Rename Pending"), renameChoices,
                T("选择一个全局名称；重名时会自动添加数字。",
                    "Choose a global preset name; duplicate names receive a numeric suffix."),
                index =>
                {
                    if (index > 0 && index < renameChoices.Length)
                        _loadouts.Rename(_loadouts.Pending.Id, renameChoices[index]);
                },
                () => 0));
            entries.Add(new IMenuMod.MenuEntry(
                T("删除待应用配置档", "Delete Pending"),
                new[] { T("保留", "Keep"), T("删除", "Delete") },
                T("不能删除当前已应用配置档；请先应用另一个配置档。",
                    "The currently applied loadout cannot be deleted; apply another one first."),
                index => { if (index == 1) _loadouts.Delete(_loadouts.Pending.Id); }, () => 0));
            return MenuUtils.CreateMenuScreen(T("ManyRadiances / 配置档", "ManyRadiances / Loadouts"), entries, returnScreen);
        }

        private MenuScreen BuildModules(MenuScreen returnScreen)
        {
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>
            {
                ReadOnly(T("生效边界", "Effect Boundary"), T("下一次安全进入 GG_Radiance", "Next safe GG_Radiance entry")),
                ReadOnly(T("最近菜单操作", "Last Menu Action"),
                    string.IsNullOrWhiteSpace(_lastMenuAction) ? T("无", "None") : _lastMenuAction)
            };
            foreach (ModuleDescriptor module in _catalog.Modules
                         .OrderBy(item => item.Manifest?.LoadPhase)
                         .ThenBy(item => item.Manifest?.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                ModuleDescriptor captured = module;
                if (!module.IsUsable)
                {
                    entries.Add(ReadOnly(module.Manifest?.DisplayName ?? module.Id, T("无效", "Invalid"),
                        string.Join("; ", module.Validation.Issues.Select(issue => issue.ToString()))));
                    continue;
                }
                if (module.Manifest.SupportLevel == ModuleSupportLevel.RestartRequired ||
                    module.State == ModuleRuntimeState.RestartRequired)
                {
                    entries.Add(ReadOnly(module.Manifest.DisplayName, T("需要重启（不可热切换）", "Restart Required (not hot-switchable)"),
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
                        module.Manifest.DisplayName,
                        values,
                        Describe(module) + " | " +
                        T("依次切换：普通 → 困难 → 关闭", "Cycles Normal → Hard → Disabled"),
                        index => TrySetMode(captured, index),
                        () => ModeIndex(captured)));
                }
                else
                {
                    entries.Add(new IMenuMod.MenuEntry(
                        module.Manifest.DisplayName,
                        new[] { T("启用", "Enabled"), T("禁用", "Disabled") },
                        Describe(module),
                        index => TryToggle(captured, index == 0),
                        () => _loadouts.Pending.Contains(captured.Id) ? 0 : 1));
                }
            }
            return MenuUtils.CreateMenuScreen(T("ManyRadiances / 辐光模块", "ManyRadiances / Modules"), entries, returnScreen);
        }

        private MenuScreen BuildModuleSettings(MenuScreen returnScreen)
        {
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>();
            foreach (ModuleContext context in _host.Contexts.OrderBy(item => item.Manifest.DisplayName))
            {
                if (string.Equals(context.Manifest.Adapter, "any3Restricted", StringComparison.OrdinalIgnoreCase))
                {
                    entries.Add(ReadOnly(context.Manifest.DisplayName,
                        T("由 ManyRadiances 管理", "Managed by ManyRadiances"),
                        T("此模块原有的雕像、存档和五门开关已停用；辐光模块配置档统一决定单 Boss 入口。",
                            "The module's statue, save and Pantheon hooks are disabled; the ManyRadiances loadout owns the single-boss entry.")));
                    continue;
                }
                if (context.Entry is IMenuMod menuMod)
                {
                    try
                    {
                        List<IMenuMod.MenuEntry> forwarded = menuMod.GetMenuData(null) ?? new List<IMenuMod.MenuEntry>();
                        foreach (IMenuMod.MenuEntry original in forwarded)
                        {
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
            return MenuUtils.CreateMenuScreen(T("ManyRadiances / 模块设置", "ManyRadiances / Module Settings"), entries, returnScreen);
        }

        private MenuScreen BuildDiagnostics(MenuScreen returnScreen)
        {
            ConflictResolution pending = _switcher.ValidatePending();
            List<IMenuMod.MenuEntry> entries = new List<IMenuMod.MenuEntry>
            {
                ReadOnly(T("运行时锁定", "Runtime Lock"), _switcher.IsDirty ? T("污染 / 必须重启", "Dirty / Restart") :
                    _switcher.IsRestartLocked ? T("需要重启", "Restart Required") : T("正常", "Clean")),
                ReadOnly(T("活动模块", "Active"), _switcher.ActiveModules.Count == 0 ? T("原版", "Vanilla") :
                    string.Join(", ", _switcher.ActiveModules.Select(module => module.Id))),
                ReadOnly(T("待应用配置档", "Pending"), _loadouts.Pending.Name),
                ReadOnly(T("变更状态", "Change State"), _switcher.HasPendingChange ?
                    T("下次安全进入时应用", "Pending next safe entry") : T("已应用", "Applied")),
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
            return MenuUtils.CreateMenuScreen(T("ManyRadiances / 运行诊断", "ManyRadiances / Diagnostics"), entries, returnScreen);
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
                _lastMenuAction = T(
                    $"已{(enabled ? "启用" : "禁用")} {module.Manifest.DisplayName}{removed}",
                    $"{(enabled ? "Enabled" : "Disabled")} {module.Manifest.DisplayName}{removed}");
                _log.Info($"Accepted module toggle: id={module.Id}; enabled={enabled}; removed=[{string.Join(",", automaticallyRemoved)}]; " +
                          LoadoutManager.Describe(_loadouts.Pending));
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

        private void CreateCopy()
        {
            LoadoutProfile source = _loadouts.Pending.Clone();
            LoadoutProfile created = _loadouts.Create(source.Name + " Copy");
            created.BaseModuleId = source.BaseModuleId;
            created.MutatorIds = source.MutatorIds;
            created.AddonIds = source.AddonIds;
            created.ModuleModes = source.ModuleModes;
        }

        private static IMenuMod.MenuEntry ReadOnly(string name, string value, string description = null) =>
            new IMenuMod.MenuEntry(name, new[] { value ?? "—" }, description, _ => { }, () => 0);

        private static string Describe(ModuleDescriptor module)
        {
            string hash = string.IsNullOrWhiteSpace(module.SourceSha256) ? "built-in" : module.SourceSha256.Substring(0, 8);
            string dependencies = module.Manifest.RequiresMods.Count == 0
                ? T("无", "none")
                : string.Join(",", module.Manifest.RequiresMods);
            return $"{StateName(module.State)} | {RoleName(module.Manifest.Role)} | {SupportName(module.Manifest.SupportLevel)} | " +
                   $"v{module.Manifest.Version} | sha {hash} | {T("前置", "deps")} {dependencies}";
        }

        private static string StateName(ModuleRuntimeState state) => T(
            new Dictionary<ModuleRuntimeState, string>
            {
                [ModuleRuntimeState.Discovered] = "已发现", [ModuleRuntimeState.Invalid] = "无效",
                [ModuleRuntimeState.LoadedInactive] = "已加载未启用", [ModuleRuntimeState.Prepared] = "已准备",
                [ModuleRuntimeState.PendingActivation] = "正在启用", [ModuleRuntimeState.Active] = "活动",
                [ModuleRuntimeState.PendingDeactivation] = "正在停用", [ModuleRuntimeState.Dirty] = "污染",
                [ModuleRuntimeState.RestartRequired] = "需要重启"
            }[state], state.ToString());

        private static string RoleName(ModuleRole role) => T(
            role == ModuleRole.FullReplacement ? "大型替换" : role == ModuleRole.Addon ? "扩展" :
            role == ModuleRole.BuiltInLegacy ? "内置旧版" : "旧版修改", role.ToString());

        private static string SupportName(ModuleSupportLevel support) => T(
            support == ModuleSupportLevel.StableHotSwitch ? "稳定热切换" :
            support == ModuleSupportLevel.Experimental ? "实验性" : "需要重启", support.ToString());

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
