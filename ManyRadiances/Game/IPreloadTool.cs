using ManyRadiances.Module;

namespace ManyRadiances.Game
{
    /// <summary>
    /// Gets game objects from the stable preload source of a Mod.
    /// </summary>
    public interface IPreloadTool
    {
        void Set(Dictionary<string, Dictionary<string, GameObject>> objects);
        GameObject Get(PreloadInfo info);
        Dictionary<string, Dictionary<string, GameObject>> GetAll();
    }
}
