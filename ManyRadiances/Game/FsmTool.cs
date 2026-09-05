using ManyRadiances.Support;

namespace ManyRadiances.Game
{
    /// <summary>
    /// PlayMaker FSM 的基础查找工具。
    /// </summary>
    public sealed class FsmTool : IFsmTool
    {
        public PlayMakerFSM Find(GameObject target, string name)
        {
            if (target == null)
            {
                HostLog.Warn("查找 FSM 时，游戏对象为空。 ");
                return null;
            }

            foreach (PlayMakerFSM fsm in target.GetComponents<PlayMakerFSM>())
            {
                if (fsm.FsmName == name)
                {
                    return fsm;
                }
            }

            HostLog.Warn("找不到 FSM：" + target.name + " / " + name);
            return null;
        }
    }
}
