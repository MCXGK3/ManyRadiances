using ManyRadiances.Module;
using ManyRadiances.Support;

namespace ManyRadiances.Game
{
    /// <summary>
    /// 管理 Modding API 传给 ManyRadiances 的预加载对象。
    /// </summary>
    public sealed class PreloadTool : IPreloadTool
    {
        private Dictionary<string, Dictionary<string, GameObject>> objects = new();

        public void Set(Dictionary<string, Dictionary<string, GameObject>> objects)
        {
            this.objects = objects ?? new Dictionary<string, Dictionary<string, GameObject>>();
            HostLog.Debug("预加载对象已更新，场景数量：" + this.objects.Count + "。 ");
        }

        public GameObject Get(PreloadInfo info)
        {
            if (info == null)
            {
                HostLog.Warn("请求预加载对象时，描述为空。 ");
                return null;
            }

            string key = string.IsNullOrWhiteSpace(info.Key) ? info.Path : info.Key;

            if (!objects.TryGetValue(info.Scene, out Dictionary<string, GameObject> sceneObjects)
                || !sceneObjects.TryGetValue(key, out GameObject target))
            {
                HostLog.Warn("找不到预加载对象：" + info.Scene + " / " + key);
                return null;
            }

            return target;
        }

        public Dictionary<string, Dictionary<string, GameObject>> GetAll()
        {
            return objects;
        }
    }
}
