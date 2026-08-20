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
