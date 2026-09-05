using ManyRadiances.Module;

namespace ManyRadiances.Load
{
    /// <summary>
    /// Describes one external DLL before it is loaded.
    /// </summary>
    public sealed class DllInfo
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Version { get; set; }
        public List<DependencyInfo> Dependencies { get; set; } = new();
    }
}
