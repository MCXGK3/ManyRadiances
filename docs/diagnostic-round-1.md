# ManyRadiances 第一轮游戏内诊断

目标：只验证 `Aura Radiance -> Omega Radiance -> 重启后 Omega`，暂时不要叠加其他模块。

## 运行前

1. 完全关闭 Hollow Knight。
2. 启动游戏后，在 `ModLog.txt` 或 Mod 列表确认版本为 `0.2.0.0-diagnostic`。
3. 暂时不要进入 `GG_Radiance`。
4. 打开 `Mod 设置 -> ManyRadiances -> 辐光模块`。
5. 启用 `Aura Radiance`。大型替换会自动禁用未声明兼容的旧 Mutator/Addon。
6. 打开 `运行诊断`，确认：
   - `运行时锁定 = 正常`
   - `待应用校验 = 有效`
   - `最近菜单操作` 显示 Aura 已启用

## A. Aura 首次激活

1. 保持在神居大厅、辐光雕像房或标题界面等非 `GG_Radiance` 场景至少 3 秒。
2. 从雕像正常进入 `GG_Radiance`。
3. 确认 Aura 的外观和攻击确实生效。
4. 不要通过死亡后立即重试来测试切换；直接重载 `GG_Radiance` 按设计会保持当前模块。

## B. Aura 停用并切换 Omega

1. 正常离开战斗，回到神居安全场景；也可以退回标题界面。
2. 在安全场景停留至少 3 秒，让离场停用、Unity Destroy 和泄漏审计完成。
3. 打开 ManyRadiances 的 `运行诊断`：
   - `活动模块` 应为 `原版/Vanilla`
   - Aura 应出现 `清理审计通过/Audit Clean`
   - 不应出现 `污染/Dirty`
4. 打开 `辐光模块`，禁用 Aura，再启用 Omega。
5. 回到 `运行诊断`，确认待应用配置有效，最近菜单操作为 Omega 已启用。
6. 再次进入 `GG_Radiance`，确认这次是 Omega，而不是 Aura。

## C. 保存与重启

1. Omega 生效后正常离开战斗并等待 3 秒。
2. 保持 Omega 为启用状态，从游戏菜单正常退出游戏，确保 Modding API 保存全局设置。
3. 重新启动游戏，不修改模块设置。
4. 查看 `运行诊断`，确认没有“缺失前置”，待应用配置有效。
5. 从安全场景进入 `GG_Radiance`，确认 Omega 在第一次进入时直接生效。
6. 完成后退出游戏并告诉 Codex“第一轮完成”；不要手工清理日志。

## 日志位置

- 独立会话日志：`%MANYRADIANCES_LOG_ROOT%\Logs\<日期>\ManyRadiances-<启动时间>-p<进程号>.log`
- Modding API 通用日志：`%USERPROFILE%\AppData\LocalLow\Team Cherry\Hollow Knight\ModLog.txt`
- Unity 日志：`%USERPROFILE%\AppData\LocalLow\Team Cherry\Hollow Knight\Player.log`

如果游戏崩溃，直接告诉 Codex崩溃发生在哪一步。独立日志每次启动使用新文件，不会被下一次启动覆盖。
