using ManyRadiances.Game;
using ManyRadiances.Load;
using ManyRadiances.Module;
using ManyRadiances.Module.Adapters;
using ManyRadiances.Support;
using System.Linq;

namespace ManyRadiances
{
    /// <summary>
    /// ManyRadiances 的 Mod 入口。
    /// </summary>
    public sealed class ManyRadiances : Mod, IGlobalSettings<Settings>, IMenuMod, ITogglableMod
    {
        private readonly string moduleFolder;
        private readonly IModManager modManager;
        private IReadOnlyList<ModInfo> mods = Array.Empty<ModInfo>();

        public static ManyRadiances Instance;
        public Settings Settings { get; set; } = new();

        public bool ToggleButtonInsideMenu => true;

        public ManyRadiances() : base("ManyRadiances")
        {
            Instance = this;
            moduleFolder = RuntimePath.GetModuleFolder();

            PreloadTool preloadTool = new();
            ModContext context = new(
                preloadTool,
                new ResourceTool(),
                new ObjectTool(),
                new FsmTool(),
                new HookTool());

            ModAdapterCatalog adapterCatalog = new();
            adapterCatalog.Scan(typeof(ManyRadiances).Assembly);

            modManager = new ModManager(
                new DllScanner(),
                new JsonManifestReader(),
                new AssemblyDllLoader(),
                new ReflectionDllInspector(),
                adapterCatalog,
                context);
        }

        public override string GetVersion()
        {
            return "0.0.1.5";
        }

        /// <summary>
        /// 在游戏预加载阶段读取外部 JSON 中登记的对象。
        /// 此时不会载入或执行外部 DLL。
        /// </summary>
        public override List<(string, string)> GetPreloadNames()
        {
            return modManager.GetPreloadNames(moduleFolder).ToList();
        }

        public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            Instance = this;

            try
            {
                modManager.SetPreloadedObjects(preloadedObjects);
                mods = modManager.Discover(moduleFolder, Settings);
                modManager.Load(mods, Settings);
                modManager.StartEnabled(mods, Settings);
            }
            catch (Exception exception)
            {
                HostLog.Error("初始化外部 Mod 系统失败。", exception);
            }
        }

        void IGlobalSettings<Settings>.OnLoadGlobal(Settings settings)
        {
            Settings = settings ?? new Settings();

            if (Settings.Mods == null)
            {
                Settings.Mods = new List<ModState>();
            }
        }

        Settings IGlobalSettings<Settings>.OnSaveGlobal()
        {
            return Settings;
        }

        public List<IMenuMod.MenuEntry> GetMenuData(IMenuMod.MenuEntry? toggleButtonEntry)
        {
            List<IMenuMod.MenuEntry> menu = new();

            if (toggleButtonEntry != null)
            {
                menu.Add(toggleButtonEntry.Value);
            }

            if (Settings.Mods.Count == 0)
            {
                mods = modManager.Discover(moduleFolder, Settings);
            }

            foreach (ModState state in Settings.Mods
                .Where(item => item != null)
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                ModState current = state;
                string name = string.IsNullOrWhiteSpace(current.Name) ? current.Id : current.Name;

                menu.Add(new IMenuMod.MenuEntry
                {
                    Name = name,
                    Description = "启用或关闭整场战斗。修改将在下次游戏初始化时生效。",
                    Values = new[] { "关闭", "启用" },
                    Loader = () => current.Enabled ? 1 : 0,
                    Saver = index => current.Enabled = index == 1
                });
            }

            return menu;
        }

        public void Unload()
        {
            try
            {
                modManager.UnloadAll(mods, Settings);
            }
            catch (Exception exception)
            {
                HostLog.Error("卸载外部 Mod 系统失败。", exception);
            }
        }
    }
}
