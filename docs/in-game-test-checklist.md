# 游戏内验收清单

首批 `Experimental` 模块升级为 `StableHotSwitch` 前，必须在同一 Hollow Knight 进程完成本清单。测试前确认 Mods 根目录没有独立加载的辐光 DLL，且 ManyRadiances 的 Diagnostics 为 `Clean`。

## 首批 Loadout

1. `Vanilla`：不启用模块。
2. `Iron`：只启用 Iron Head Radiance。
3. `Double`：只启用 Double Radiance。
4. `Iron + Double`：验证允许的 Mutator/Addon 顺序叠加。

## 场景与 Pending

- 在 `GG_Radiance` 战斗中修改到另一 Loadout，确认只显示 Pending。
- 直接死亡重试，确认仍是当前组合。
- 退出到一次非 `GG_Radiance` 安全场景，再进入，确认 Pending 才生效。
- 依次执行 `Vanilla → Iron → Vanilla → Double → Iron + Double → Vanilla`，循环至少 10 轮。
- 同一 Loadout 连续重进至少 20 次。
- 进入含辐光的 `BossSequence`，确认始终为原版行为。

## 清理与增长

每次离场后检查 Diagnostics 与 ModLog：

- 模块状态回到 `LoadedInactive`，最近 Audit 为 Clean。
- 没有模块程序集声明的 Behaviour、外部 delegate、owned/unknown DDOL 或静态 Unity 引用。
- Hero FSM、PlayerData、相机缩放和语言恢复基线。
- `Cache/<id>/<sha>` 只在首次加载增长；重复循环不增加 Entry 实例。
- DDOL 根对象数、模块 Behaviour 数和内存不随轮次持续增长。
- 任何 `Dirty` 都立即停止后续切换、保存日志并重启游戏，不把该哈希升级为稳定。

## 故障注入

- 临时改动 DLL 一个字节，确认 SHA-256 不符时模块 Invalid，基础 Boss 回退原版。
- 临时禁用必需前置，确认只禁用问题模块。
- 同时选择两个 fullReplacement，确认菜单拒绝组合。
- 把已知辐光 DLL 恢复到 Modding API 直接扫描目录，确认宿主锁定内部切换并提示重启。

验收记录至少保存：游戏/Modding API 版本、模块 SHA-256、Loadout、循环数、最大对象/内存值、ModLog 路径和最终支持等级。

## PURITY / Sunset v9 专项顺序

测试前先备份存档，并确认 Diagnostics 中两者的源 SHA-256 与兼容表一致：

1. `Sunset 困难 → 离场 → Uradiance`，在 Uradiance 雕像上挥梦之钉，确认不会触发旧 Sunset 数据，挑战 UI、继续按钮和存档正常。
2. Sunset 普通/困难各连续进入 10 次；每次检查背景色、隐藏的寻神者人群、音乐、Knight 控制和 ESC。
3. PURITY 普通/困难各连续进入 10 次；每次检查 BGM、背景、两个 Gate、招式和 throne/pillar 无累计偏移。
4. 循环 `PURITY → 原版 → Sunset → Uradiance`，每次返回工坊确认原雕像网格、Plaque、梦钉交互和颜色完整恢复。
5. 战斗中用 DEBUG Mod 改无敌或其他测试状态，离场后确认用户设置仍保留；日志应记录“preserved external/DebugMod”，不能把它审计为模块泄漏。
6. 日志中每个 scene handle 只应有一次 arena/statue 指纹记录；不应再出现成千上万条重复预览、`ChangeColor` 空引用或旧场景对象实例。

## Laser Hudiance (Sin)

1. 只启用 Sin 进入辐光，确认激光与其伤害行为生效。
2. 离场关闭 Sin，再进入原版或其他辐光，确认 `HealthManager.TakeDamage` Hook 与 `ElderFu.Radiance` 组件无残留。
3. 同时选择 Sin 与 Nightclub，确认菜单/冲突解析严格拒绝组合。
4. 分别单独启用两者，Diagnostics 中应显示不同 SHA-256 和不同归一化程序集身份。
