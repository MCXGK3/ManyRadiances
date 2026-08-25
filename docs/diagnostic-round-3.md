# ManyRadiances 第三轮：旧版 Finder、Aura 皮肤与对象池恢复

目标：验证 `0.2.2.0-diagnostic` 的三组修复。每组都从 `GG_Workshop` 修改配置，并正常离开战斗；不要用死亡重试代替离场。

## 1. 旧版模块实际招式

依次单独测试 Any Radiance 1、Any Radiance 2、Any Radiance Prime、Atomic Radiance、Supernova Radiance：

1. 只启用当前模块，确认待应用校验有效。
2. 进入 `GG_Radiance`，观察实际招式，不以标题作为生效依据。
3. 返回 `GG_Workshop`，等待 3 秒，确认审计通过后再换下一个。

每个模块的日志都应出现：

```text
Attached deferred <FinderType>; before=0, after=1
Activation ownership: 1 behaviour(s)
Leak audit passed
```

## 2. Aura 皮肤恢复

1. 单独启用 Aura，进入战斗并确认 Aura 皮肤生效。
2. 正常返回工坊，等待 3 秒。
3. 禁用 Aura，保持原版配置，再次进入辐光。
4. 确认 Boss 精灵/皮肤已恢复原版。

日志应出现 `Captured ... shared tk2d material` 与 `Restored ... shared Radiance material texture(s)`，且恢复数量大于 0。

## 3. Forgotten Light 对象池

1. 单独启用 Forgotten Light，战斗到至少出现一次 Sword Burst 和 Sword Wall。
2. 正常返回工坊，等待 3 秒；禁用 Forgotten Light。
3. 以原版配置再次进入，观察剑不再保留由慢到快的旋转/加速效果。

停用日志应出现 `restoredPooledFsmActions=` 且数值大于 0；审计中不能出现 `pooled FSM mutation(s) remain`。

若任一步出现 Dirty、Finder 数量不是 1、恢复材质为 0，或原版战斗仍残留效果，请停止后续组合测试并正常退出游戏，以保留完整日志。
