namespace ManyRadiances.Module
{
    /// <summary>
    /// One game object that must be prepared before a Mod starts.
    /// </summary>
    public sealed class PreloadInfo
    {
        public string Scene { get; set; }
        public string Path { get; set; }
        public string Key { get; set; }
    }
}
