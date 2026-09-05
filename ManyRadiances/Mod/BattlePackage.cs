namespace ManyRadiances.Module
{
    /// <summary>
    /// The complete content needed by one battle Mod.
    /// </summary>
    public sealed class BattlePackage
    {
        public List<BattleChange> Changes { get; set; } = new();
        public List<PreloadInfo> Preloads { get; set; } = new();
        public List<ResourceInfo> Resources { get; set; } = new();
        public List<HookInfo> Hooks { get; set; } = new();
    }

    /// <summary>
    /// A common description of a change made by a battle Mod.
    /// This is a description only. The Adapter performs the real work later.
    /// </summary>
    public sealed class BattleChange
    {
        public string Name { get; set; }
        public BattleChangeKind Kind { get; set; }
        public string Target { get; set; }
        public string TypeName { get; set; }
        public bool Enabled { get; set; } = true;
    }

    public enum BattleChangeKind
    {
        Fsm,
        Object,
        Language,
        Other
    }
}
