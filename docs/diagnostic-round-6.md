# ManyRadiances 第六轮：Any 3 对象池清理

目标：验证 `0.3.2.0-diagnostic` 修复离场时的 `InvalidCastException`，并确认游戏本体的 Hero 特效 DDOL 不再被误判为模块泄漏。

## 测试流程

1. 完全退出游戏后更新 `ManyRadiances.dll`，确认版本为 `0.3.2.0-diagnostic`。
2. 在工坊只启用 Any Radiance 3，进入 `GG_Radiance`，随后正常退出到工坊。
3. 日志必须出现 `Removed module scene pools before unload`，且不得出现：
   - `Specified cast is not valid`
   - `Global ObjectPool cleanup failed`
   - `Jump Effects(Clone)` 或 `Soft Land Effect(Clone)` 被记录为 Unknown
   - `Runtime locked Dirty`
4. 关闭 Any Radiance 3，选择原版或 Aura，再次进入辐光，确认新组合正常加载。
5. 再进入 Any 3，在战斗中用 DebugMod 开启人物无敌，并可手工设置一次危险重生点；退出战斗后无敌状态不得被 ManyRadiances 关闭。
6. 日志应出现 `Preserved DebugMod-owned player invincibility` 或 `Preserved externally changed`，不能把这些状态报告为辐光模块泄漏。
7. 最后执行一次 Any 3 完整击杀，检查 HUD、Hero 控制、终局动画与返回工坊流程。

若失败，请退出游戏并回传本轮最新的 `ManyRadiances-*.log` 与 `ModLog.txt`。
