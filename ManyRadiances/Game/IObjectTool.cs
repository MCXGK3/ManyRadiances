namespace ManyRadiances.Game
{
    /// <summary>
    /// Operations on Unity objects used by Mod adapters.
    /// </summary>
    public interface IObjectTool
    {
        GameObject Find(string name);
        Component AddComponent(GameObject target, Type type);
    }
}
