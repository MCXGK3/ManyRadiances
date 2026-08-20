# ManyRadiances 第二轮：Aura 停用与 Omega 注入

目标：验证 `0.2.1.0-diagnostic` 的两个确定性修复。暂时不要测试其他模块。

## 1. Aura 热停用

1. 启动游戏并确认 ManyRadiances 版本是 `0.2.1.0-diagnostic`。
2. 在非 `GG_Radiance` 场景打开 `ManyRadiances -> 辐光模块`，启用 Aura Radiance。
   当前保存的 Uradiance 会被 Aura 自动替换。
3. 确认 `运行诊断 -> 待应用校验` 为“有效”。
4. 进入 `GG_Radiance`，确认 Aura 生效。
5. 正常返回 `GG_Workshop`，不要立即重新进入；等待至少 3 秒。
6. 打开 `运行诊断`：
   - 活动模块应为“原版/Vanilla”；
   - Aura 应显示“清理审计通过/Audit Clean”；
   - 运行时锁定应为“正常/Clean”。
7. 如果出现 Dirty、Restart Required 或 Aura 审计失败，到此停止测试并正常退出游戏。

## 2. Omega 真实 Boss 注入

仅当上一部分清理通过时继续：

1. 在 `GG_Workshop` 禁用 Aura，再启用 Omega Radiance。
2. 确认待应用校验有效。
3. 进入 `GG_Radiance`。
4. 不只检查标题；实际观察 Omega 的攻击与 Boss 行为是否出现。
5. 正常返回 `GG_Workshop` 并等待 3 秒，然后退出游戏。

成功日志应包含：

```text
Unity sceneLoaded current=GG_Workshop
Beginning reverse-order deactivation of 'aura-radiance'
Leak audit passed
Invoked deferred Omega Radiance AddComponent(); GameManager AbsFinder count=1
Added AbsFinder MonoBehaviour
Found the Radiance!
```

完成后告诉 Codex“Aura 清理结果 + Omega 招式结果”；Codex 会直接读取最新会话日志。
