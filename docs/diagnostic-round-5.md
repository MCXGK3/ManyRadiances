# ManyRadiances 第五轮：Any 3 终局与旧 manifest 兼容

目标：验证 `0.3.1.0-diagnostic` 对 Any 3/Quasar 终局污染的修复，并确认另一台机器无需手工替换旧 JSON。

## 1. 启动与旧 manifest

1. 完全退出游戏后替换 `ManyRadiances.dll`，重新启动。
2. Mod 列表确认版本为 `0.3.1.0-diagnostic`。
3. 旧 JSON 的机器打开模块页：Aura、Any Radiance 3、Quasar 都应可选择。
4. 该机器日志应出现：
   - `Upgraded the exact legacy Aura manifest in memory`
   - Any 3/Quasar 的 `adapter legacyShim -> any3Restricted`

如果仍显示不可用，停止测试并回传最新日志及三个 `module.json`。

## 2. Any Radiance 3 完整战斗

1. 只启用 Any Radiance 3，从 `GG_Workshop` 进入战斗。
2. 第二阶段应不再出现 `AudioClips['Final Hit']` / `KeyNotFoundException`。Mega Orb 本身击杀玩家是原 Mod 设计，不等同于加载失败。
3. 到达约 `Y=158.65` 的第三阶段并击败 Boss。
4. 正常终局应在约 14 秒后返回；若原结算协程失效，宿主会在检测最终死亡 18 秒后保底返回。
5. 返回工坊后确认：左上角血条可见、Hero 可操作且可见、相机不持续震动。
6. 切换为原版并再次进入：辐光初始位置、传送动画和原版 FSM 攻击必须正常。
7. 退出主菜单再读档，再次验证 HUD 与原版辐光没有残留。

## 3. Quasar

按同样流程完成 Quasar → 原版。重点确认同进程 Any 3/Quasar 互换后，动画、对象池攻击和 HUD 不串状态。

## 4. 日志检查

成功日志应包含：

- `Added missing upstream AudioClips['Final Hit'] alias`
- `Prepared shared-state guard`
- `Observed Any 3 phase=...`
- `Restored shared Tele Out clip`
- `Removed module scene pools before unload`
- `Restored pre-exit HUD/Hero state`

如果出现 `running host completion fallback`，说明宿主成功解除卡死，但第三方原结算仍发生异常；请保留完整日志继续定位。
