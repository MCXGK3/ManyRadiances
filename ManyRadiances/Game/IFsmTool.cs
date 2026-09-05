namespace ManyRadiances.Game
{
    /// <summary>
    /// Operations on PlayMaker FSMs used by Mod adapters.
    /// </summary>
    public interface IFsmTool
    {
        PlayMakerFSM Find(GameObject target, string name);
    }
}
