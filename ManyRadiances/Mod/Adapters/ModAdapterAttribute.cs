namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Gives an adapter the name used by Mod.json.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class ModAdapterAttribute : Attribute
    {
        public string Name { get; }

        public ModAdapterAttribute(string name)
        {
            Name = name;
        }
    }
}
