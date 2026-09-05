namespace ManyRadiances.Module.Adapters
{
    /// <summary>
    /// Finds Adapters by scanning their attributes. No Mod list is hard-coded here.
    /// </summary>
    public interface IModAdapterCatalog
    {
        void Scan(System.Reflection.Assembly assembly);
        IReadOnlyList<IModAdapter> FindAll();
        IModAdapter Find(string name);
    }
}
