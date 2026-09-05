using ManyRadiances.Support;

namespace ManyRadiances.Game
{
    /// <summary>
    /// Unity 游戏对象的基础工具。
    /// </summary>
    public sealed class ObjectTool : IObjectTool
    {
        public GameObject Find(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                HostLog.Warn("查找游戏对象时，名称为空。 ");
                return null;
            }

            GameObject target = GameObject.Find(name);

            if (target == null)
            {
                HostLog.Warn("找不到游戏对象：" + name);
            }

            return target;
        }

        public Component AddComponent(GameObject target, Type type)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (type == null)
            {
                throw new ArgumentNullException(nameof(type));
            }

            if (!typeof(Component).IsAssignableFrom(type))
            {
                throw new ArgumentException("类型不是 Unity Component：" + type.FullName, nameof(type));
            }

            return target.AddComponent(type);
        }
    }
}
