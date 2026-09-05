using ManyRadiances.Module;

namespace ManyRadiances.Load
{
    /// <summary>
    /// Reads the visible structure of a loaded DLL.
    /// </summary>
    public interface IDllInspector
    {
        ModContent Inspect(LoadedDll dll, ModManifest manifest);
    }
}
