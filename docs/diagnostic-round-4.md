# ManyRadiances 第四轮：AuraInfiniteDash、Any 3 与 Quasar

目标：验证 `0.3.0.0-diagnostic` 的受限大型模块架构。全程只使用神居单 Boss；每次更换配置都先回到 `GG_Workshop`，不要在五门中测试。

## 0. 启动确认

1. 完全退出旧游戏进程后重新启动。
2. 在 Mod 列表确认 ManyRadiances 版本为 `0.3.0.0-diagnostic`。
3. 打开 `ManyRadiances -> 运行诊断`，确认运行时为“正常 / Clean”，Any Radiance 3 与 Quasar 不再显示“需要重启”。
4. 如果任一模块显示哈希、Vasi 或配置无效，停止测试并退出游戏。

## 1. AuraInfiniteDash 清理

1. 在 `GG_Workshop` 只启用 Aura Radiance，进入辐光并确认 Aura 生效。
2. 在战斗中确认 Aura 的无限空中冲刺功能确实生效。
3. 正常离开战斗回到工坊，禁用 Aura，配置改为原版。
4. 再次进入原版辐光：离地后连续尝试冲刺，确认 Hero 不再保留无限冲刺。
5. 回到工坊检查 Aura 显示“清理审计通过 / Audit Clean”。若出现 `AuraInfiniteDash@Knight` 或 Dirty，停止后续测试。

## 2. Any Radiance 3

1. 只启用 Any Radiance 3；工坊雕像文字应由 ManyRadiances 显示为 `Any Radiance`。
2. 进入辐光，确认标题出现 `Any`，且 Boss 已使用 Any 3 的招式与音乐，而非只有标题变化。
3. 在战斗中死亡并直接重试一次：仍应是 Any 3，不应用其他 Pending 配置。
4. 正常离开到工坊，禁用 Any 3 并改为原版，再次进入确认原版招式、音乐、法术和冲刺均恢复。
5. 返回工坊确认 Any 3 的清理审计通过。

## 3. Quasar 与同进程程序集隔离

1. 只启用 Quasar Radiance；雕像文字应为 `Shattered Quasar`。
2. 进入并确认标题为 `Eternal Shattered / quasar`，Boss 招式与音乐实际生效。
3. 离开到工坊后直接切换为 Any Radiance 3，再次进入；确认加载的是 Any 3，而不是残留的 Quasar。
4. 再离开并切换回原版，确认 Hero 控制、重力、渲染、下砸 FSM、冲刺与辐光音乐均恢复。
5. 在运行诊断中确认 Any 3、Quasar 都是 Audit Clean，运行时没有 Dirty。

## 4. 日志回传

正常退出游戏，让重复异常汇总写入日志。最新日志位于：

```text
%MANYRADIANCES_LOG_ROOT%\Logs\<当天日期>\ManyRadiances-*.log
```

日志中每类 Unity 异常应只保留第一条完整堆栈，重复项以 `EXTERNAL/.../SUMMARY` 和 `Suppressed N repeated message(s)` 汇总。测试结束后告诉 Codex各步骤结果；Codex会读取最新日志继续分析。
