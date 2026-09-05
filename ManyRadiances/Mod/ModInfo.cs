using ManyRadiances.Load;
using ManyRadiances.Module.Adapters;

namespace ManyRadiances.Module
{
    /// <summary>
    /// The common description of one external Mod.
    /// </summary>
    public sealed class ModInfo
    {
        public ModManifest Manifest { get; set; }
        public DllInfo Dll { get; set; }
        public LoadedDll LoadedDll { get; set; }
        public ModContent Content { get; set; }
        public ModRun Run { get; set; }
        public IModAdapter Adapter { get; set; }
        public ModState State { get; set; }
        public object Entry { get; set; }
        public bool Started { get; set; }
    }
}
