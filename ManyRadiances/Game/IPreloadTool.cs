using ManyRadiances.Module;

namespace ManyRadiances.Game
{
    /// <summary>
    /// Gets game objects from the stable preload source of a Mod.
    /// </summary>
    public interface IPreloadTool
    {
        GameObject Get(PreloadInfo info);
    }
}
