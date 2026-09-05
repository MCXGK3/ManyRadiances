namespace ManyRadiances.Load
{
    /// <summary>
    /// Holds an external DLL after it has been loaded.
    /// </summary>
    public sealed class LoadedDll
    {
        public DllInfo Info { get; set; }
        public System.Reflection.Assembly Assembly { get; set; }
    }
}
