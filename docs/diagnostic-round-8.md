# 第八轮诊断：Aura 剑雨对象池隔离

本轮只验证 Aura 对对象池 Sword/Nail 的 `Rigidbody2D` 污染是否已经清除。请使用 0.3.4.0-diagnostic，并从完全退出游戏后的新进程开始。

## 步骤

1. 进入游戏后确认 ManyRadiances 诊断页显示 Aura Radiance 可用，且运行时没有 `Dirty`。
2. 配置为只启用 Aura Radiance，离开辐光战斗到安全场景后重新进入 `GG_Radiance`。
3. 至少打到 Aura 的剑雨/平台剑雨阶段，让多批 Sword/Nail 生成、回收并再次取出。
4. 正常退出战斗到神居大厅，配置改为 Vanilla、Omega 或 Any 3；再次经过安全场景后进入辐光。
5. 观察后续剑雨：剑不应因 Aura 残留而零重力、由下向上反冲或以约 5 倍速度异常移动。
6. 重复 `Aura -> 非 Aura -> Aura -> 非 Aura` 至少 5 轮；若条件允许完成 10 轮。

## 预期日志

首次为 Aura 生成 Normalizer v6 缓存时应出现：

```text
tracked <n> Rigidbody2D write(s)
```

离开 Aura 后，若该场战斗触发过剑雨，应出现：

```text
Restored tracked Rigidbody2D state: bodies=..., gravity=..., velocity=..., externalPreserved=..., destroyed=...
```

`gravity` 通常应大于 0。`velocity` 可以为 0，因为物理系统在 Aura 写入后继续更新速度时，宿主会保留这个较新的外部值。最终不得进入 `Dirty`。

## 回报内容

- Aura 后选择的模块与剑雨表现。
- 是否使用 Debug Mod 修改时间、无敌或物理状态。
- ManyRadiances 当次日期日志；若有异常，也附 `ModLog.txt`。
