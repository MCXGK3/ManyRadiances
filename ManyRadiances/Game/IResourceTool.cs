namespace ManyRadiances.Game
{
    /// <summary>
    /// Operations on embedded and runtime resources.
    /// </summary>
    public interface IResourceTool
    {
        object Read(string name);
    }
}
