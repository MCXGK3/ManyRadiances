using ManyRadiances.Module;

namespace ManyRadiances
{
    /// <summary>
    /// Main Mod settings. It stores the current state of all external Mods.
    /// </summary>
    public sealed class Settings
    {
        public List<ModState> Mods { get; set; } = new();
    }
}
