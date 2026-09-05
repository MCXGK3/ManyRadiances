namespace ManyRadiances.Load
{
    /// <summary>
    /// Loads an external DLL without defining how it is used by the game.
    /// </summary>
    public interface IDllLoader
    {
        LoadedDll Load(DllInfo info);
    }
}
