using ManyRadiances.Load;
using System.IO;

namespace ManyRadiances.Game
{
    /// <summary>
    /// Operations on embedded and runtime resources.
    /// </summary>
    public interface IResourceTool
    {
        Stream Read(LoadedDll dll, string name);
    }
}
