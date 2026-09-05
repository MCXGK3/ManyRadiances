namespace ManyRadiances.Module
{
    /// <summary>
    /// One assembly or Mod dependency.
    /// </summary>
    public sealed class DependencyInfo
    {
        public string Name { get; set; }
        public string Version { get; set; }
        public bool Required { get; set; } = true;
    }
}
