namespace ManyRadiances.Module
{
    /// <summary>
    /// Controls discovery and execution of all selected Mods.
    /// </summary>
    public interface IModManager
    {
        IReadOnlyList<ModInfo> Discover(string folder, Settings settings);
        void Load(IReadOnlyList<ModInfo> mods, Settings settings);
        void StartEnabled(IReadOnlyList<ModInfo> mods, Settings settings);
        void StopAll(IReadOnlyList<ModInfo> mods, Settings settings);
    }
}
