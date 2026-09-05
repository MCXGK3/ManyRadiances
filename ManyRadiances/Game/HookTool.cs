using ManyRadiances.Module;
using ManyRadiances.Support;
using System.Linq;
using System.Reflection;

namespace ManyRadiances.Game
{
    /// <summary>
    /// 通过反射注册静态事件 Hook，并记录每次注册。
    /// 允许多个 Mod 注册相同目标，冲突由玩家承担。
    /// </summary>
    public sealed class HookTool : IHookTool
    {
        private readonly List<HookItem> items = new();

        public void Add(HookInfo info, Delegate handler)
        {
            CheckArguments(info, handler);

            if (!info.Enabled)
            {
                HostLog.Debug("跳过已关闭的 Hook：" + info.Name);
                return;
            }

            EventInfo eventInfo = FindEvent(info.Target);
            eventInfo.AddEventHandler(null, handler);
            items.Add(new HookItem(info, handler, eventInfo));
            HostLog.Debug("已注册 Hook：" + info.Name + " → " + info.Target);
        }

        public void Remove(HookInfo info, Delegate handler)
        {
            CheckArguments(info, handler);

            HookItem item = items.LastOrDefault(current =>
                current.Info.Name == info.Name
                && current.Info.Target == info.Target
                && current.Handler.Equals(handler));

            if (item == null)
            {
                HostLog.Warn("找不到要移除的 Hook：" + info.Name);
                return;
            }

            item.Event.RemoveEventHandler(null, item.Handler);
            items.Remove(item);
            HostLog.Debug("已移除 Hook：" + info.Name + "。 ");
        }

        public void RemoveAll()
        {
            for (int i = items.Count - 1; i >= 0; i--)
            {
                HookItem item = items[i];

                try
                {
                    item.Event.RemoveEventHandler(null, item.Handler);
                }
                catch (Exception exception)
                {
                    HostLog.Error("移除 Hook 失败：" + item.Info.Name, exception);
                }

                items.RemoveAt(i);
            }
        }

        private static void CheckArguments(HookInfo info, Delegate handler)
        {
            if (info == null)
            {
                throw new ArgumentNullException(nameof(info));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }
        }

        private static EventInfo FindEvent(string target)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ArgumentException("Hook 目标为空。", nameof(target));
            }

            int split = target.LastIndexOf('.');

            if (split <= 0 || split == target.Length - 1)
            {
                throw new ArgumentException("Hook 目标格式应为 Type.Event：" + target, nameof(target));
            }

            string typeName = target.Substring(0, split);
            string eventName = target.Substring(split + 1);
            Type type = FindType(typeName);

            if (type == null)
            {
                throw new InvalidOperationException("找不到 Hook 类型：" + typeName);
            }

            EventInfo eventInfo = type.GetEvent(
                eventName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

            if (eventInfo == null)
            {
                throw new InvalidOperationException("找不到 Hook 事件：" + target);
            }

            MethodInfo addMethod = eventInfo.GetAddMethod(true);

            if (addMethod == null || !addMethod.IsStatic)
            {
                throw new InvalidOperationException("Hook 目标不是静态事件：" + target);
            }

            return eventInfo;
        }

        private static Type FindType(string name)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(name, false, true);

                if (type == null)
                {
                    type = assembly.GetType(name.Replace('.', '+'), false, true);
                }

                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        private sealed class HookItem
        {
            public HookInfo Info { get; }
            public Delegate Handler { get; }
            public EventInfo Event { get; }

            public HookItem(HookInfo info, Delegate handler, EventInfo eventInfo)
            {
                Info = info;
                Handler = handler;
                Event = eventInfo;
            }
        }
    }
}
