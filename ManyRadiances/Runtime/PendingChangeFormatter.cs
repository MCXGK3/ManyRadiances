using System;
using System.Collections.Generic;
using System.Linq;

namespace ManyRadiances.Runtime
{
    public static class PendingChangeFormatter
    {
        public static string Format(
            LoadoutProfile applied,
            LoadoutProfile pending,
            bool appliedHostEnabled,
            bool requestedHostEnabled,
            bool appliedPantheonEnabled,
            bool requestedPantheonEnabled,
            bool appearancePending,
            RadianceAppearanceMode requestedAppearance,
            Func<string, string> moduleName,
            Func<string, string, string> modeName,
            bool chinese)
        {
            applied ??= new LoadoutProfile();
            pending ??= new LoadoutProfile();
            moduleName ??= id => id;
            modeName ??= (_, id) => id;
            List<string> changes = new List<string>();

            if (appliedHostEnabled != requestedHostEnabled)
                changes.Add(chinese
                    ? requestedHostEnabled ? "开启 ManyRadiance" : "关闭 ManyRadiance"
                    : requestedHostEnabled ? "Enable ManyRadiance" : "Disable ManyRadiance");
            if (appliedPantheonEnabled != requestedPantheonEnabled)
                changes.Add(chinese
                    ? requestedPantheonEnabled ? "在五门启用" : "在五门关闭"
                    : requestedPantheonEnabled ? "Enable in P5" : "Disable in P5");

            Dictionary<string, string> appliedIds = IdMap(applied);
            Dictionary<string, string> pendingIds = IdMap(pending);
            foreach (string id in pendingIds.Keys.Except(appliedIds.Keys, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(moduleName, StringComparer.OrdinalIgnoreCase))
            {
                string mode = pending.GetMode(id);
                string suffix = string.IsNullOrWhiteSpace(mode)
                    ? string.Empty
                    : chinese ? $"（{modeName(id, mode)}）" : $" ({modeName(id, mode)})";
                changes.Add((chinese ? "开启 " : "Enable ") + moduleName(id) + suffix);
            }
            foreach (string id in appliedIds.Keys.Except(pendingIds.Keys, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(moduleName, StringComparer.OrdinalIgnoreCase))
                changes.Add((chinese ? "关闭 " : "Disable ") + moduleName(id));

            foreach (string id in pendingIds.Keys.Intersect(appliedIds.Keys, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(moduleName, StringComparer.OrdinalIgnoreCase))
            {
                string before = applied.GetMode(id);
                string after = pending.GetMode(id);
                if (string.Equals(before, after, StringComparison.OrdinalIgnoreCase)) continue;
                string beforeName = string.IsNullOrWhiteSpace(before) ? "—" : modeName(id, before);
                string afterName = string.IsNullOrWhiteSpace(after) ? "—" : modeName(id, after);
                changes.Add(chinese
                    ? $"{moduleName(id)}：{beforeName} → {afterName}"
                    : $"{moduleName(id)}: {beforeName} → {afterName}");
            }

            if (appearancePending)
            {
                string appearance = AppearanceName(requestedAppearance, chinese);
                changes.Add(chinese ? "外观改为 " + appearance : "Appearance: " + appearance);
            }

            if (changes.Count == 0)
                return chinese ? "无待生效更改" : "No pending changes";
            string joined = string.Join(chinese ? "，" : ", ", changes);
            return chinese ? joined + "（待生效）" : joined + " (pending)";
        }

        private static Dictionary<string, string> IdMap(LoadoutProfile profile) =>
            profile.GetModuleIds().Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(id => id, id => id, StringComparer.OrdinalIgnoreCase);

        private static string AppearanceName(RadianceAppearanceMode mode, bool chinese)
        {
            if (mode == RadianceAppearanceMode.RadianceSkin) return "RadianceSkin";
            if (mode == RadianceAppearanceMode.Vanilla)
                return chinese ? "原版外观" : "Vanilla";
            return chinese ? "模组外观" : "Boss Module";
        }
    }
}
