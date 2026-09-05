namespace ManyRadiances.Load
{
    /// <summary>
    /// Finds external DLL files and their descriptions.
    /// </summary>
    public interface IDllScanner
    {
        IReadOnlyList<DllInfo> Find(string folder);
    }
}
