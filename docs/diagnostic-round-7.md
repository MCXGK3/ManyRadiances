# ManyRadiances 第七轮：Any 3/Quasar 终局持久对象保护

目标：验证 `0.3.3.0-diagnostic` 阻止终局误删 HUD Soul Orb、Hero Nail Art 音源及取消全部 Hero FSM。

## 测试流程

1. 完全退出游戏并更新 DLL；旧 Cache 会因 normalizer v5 自动重建，不要手工删除。
2. 单独启用 Any Radiance 3 并完成胜利流程，返回 `GG_Workshop`。
3. 确认左上角生命与灵魂槽均完整；按 ESC 后“继续”按钮能够正常关闭菜单。
4. 日志应出现若干：
   - `Blocked module Destroy on external object`，目标通常包括 `Soul Orb`、`Nail Art Charge`、`Nail Art Ready`。
   - `Blocked broad FSM CANCEL on Hero FSM`。
   - `Leak audit passed`。
5. 日志不得再出现：
   - `HeroAudioController.PauseAllSounds` / `UnPauseAllSounds` 空引用。
   - `GameManager.SetupSceneRefs` 空引用。
   - `Persistent HUD Soul Orb was destroyed`。
6. 完全退出游戏后以相同步骤测试 Quasar。

如果仍失败，请不要继续在该进程测试其他模块，直接回传最新 ManyRadiances 日志与 `ModLog.txt`。
