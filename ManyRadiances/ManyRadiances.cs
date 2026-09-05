namespace ManyRadiances
{
    /// <summary>
    /// Main Mod entry. Runtime loading is intentionally not implemented yet.
    /// </summary>
    public sealed class ManyRadiances : Mod, IGlobalSettings<Settings>, IMenuMod, ITogglableMod
    {
        public static ManyRadiances Instance;
        public Settings Settings { get; set; } = new();

        public bool ToggleButtonInsideMenu => true;

        public ManyRadiances() : base("ManyRadiances")
        {
            Instance = this;
        }

        public override string GetVersion()
        {
            return "0.0.1.5";
        }

        public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            Instance = this;
        }

        void IGlobalSettings<Settings>.OnLoadGlobal(Settings settings)
        {
            Settings = settings;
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

            return menu;
        }

        public void Unload()
        {
        }
    }
}
