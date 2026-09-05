namespace ManyRadiances.Module
{
    /// <summary>
    /// One setting that can be shown and saved by ManyRadiances.
    /// </summary>
    public sealed class ModSetting
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public object DefaultValue { get; set; }
        public object Value { get; set; }
        public string TargetField { get; set; }
    }
}
