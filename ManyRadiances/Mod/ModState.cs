namespace ManyRadiances.Module
{
    /// <summary>
    /// The small saved state of one external Mod.
    /// </summary>
    public sealed class ModState
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Dll { get; set; }

        /// <summary>
        /// Shows whether the DLL is loaded in the current game session.
        /// </summary>
        public bool Loaded { get; set; }

        /// <summary>
        /// Shows whether the player wants to use this Mod.
        /// </summary>
        public bool Enabled { get; set; }
    }
}
