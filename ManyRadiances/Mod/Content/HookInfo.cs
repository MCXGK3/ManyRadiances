namespace ManyRadiances.Module
{
    /// <summary>
    /// One Hook used by a battle Mod.
    /// </summary>
    public sealed class HookInfo
    {
        public string Name { get; set; }
        public string Target { get; set; }
        public string Type { get; set; }
        public bool Enabled { get; set; } = true;
    }
}
