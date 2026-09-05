namespace ManyRadiances.Module
{
    /// <summary>
    /// One resource inside an external Mod assembly.
    /// </summary>
    public sealed class ResourceInfo
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Target { get; set; }
        public bool Required { get; set; } = true;
    }
}
