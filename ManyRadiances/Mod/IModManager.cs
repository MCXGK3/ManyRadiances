namespace ManyRadiances.Module
{
    /// <summary>
    /// Controls discovery and execution of all selected Mods.
    /// </summary>
    public interface IModManager
    {
        IReadOnlyList<(string sceneName, string objectName)> GetPreloadNames(string folder);
        IReadOnlyList<ModInfo> Discover(string folder, Settings settings);
        void SetPreloadedObjects(Dictionary<string, Dictionary<string, GameObject>> objects);
        void Load(IReadOnlyList<ModInfo> mods, Settings settings);
        void StartEnabled(IReadOnlyList<ModInfo> mods, Settings settings);
        void StopAll(IReadOnlyList<ModInfo> mods, Settings settings);
        void UnloadAll(IReadOnlyList<ModInfo> mods, Settings settings);
    }
}
