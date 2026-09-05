using ManyRadiances.Module;

namespace ManyRadiances.Load
{
    /// <summary>
    /// Reads one external Mod.json file.
    /// </summary>
    public interface IModManifestReader
    {
        ModManifest Read(string file);
    }
}
