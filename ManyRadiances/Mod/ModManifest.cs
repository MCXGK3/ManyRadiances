namespace ManyRadiances.Module
{
    /// <summary>
    /// Data read from an external Mod.json file.
    /// </summary>
    public sealed class ModManifest
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Dll { get; set; }
        public string Adapter { get; set; }
        public string EntryType { get; set; }
        public string BattleMode { get; set; } = "WholeBattle";
        public int Order { get; set; }
        public BattlePackage Battle { get; set; } = new();
        public List<DependencyInfo> Dependencies { get; set; } = new();
        public List<ModSetting> Settings { get; set; } = new();
        public ModRun Run { get; set; } = new();
    }
}
