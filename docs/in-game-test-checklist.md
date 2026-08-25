# 游戏内验收清单

首批 `Experimental` 模块升级为 `StableHotSwitch` 前，必须在同一 Hollow Knight 进程完成本清单。测试前确认 Mods 根目录没有独立加载的辐光 DLL，且 ManyRadiances 的 Diagnostics 为 `Clean`。

## 唯一模块组合

1. `Vanilla`：不启用模块。
2. `Iron`：只启用 Iron Head Radiance。
3. `Double`：只启用 Double Radiance。
4. `Iron + Double`：验证允许的 Mutator/Addon 顺序叠加。

## 场景与 Pending

- 在 `GG_Radiance` 战斗中修改到另一组合，确认只显示 Pending。
- 直接死亡重试，确认仍是当前组合。
- 退出到一次非 `GG_Radiance` 安全场景，再进入，确认 Pending 才生效。
- 依次执行 `Vanilla → Iron → Vanilla → Double → Iron + Double → Vanilla`，循环至少 10 轮。
- 同一组合连续重进至少 20 次。
- 关闭万神殿开关，确认五门辐光始终原版；开启后按下方 `0.5.1.0` 顺序验证已知模块及原版结算保护。
- 战斗中关闭 ManyRadiances 总开关并直接死亡重试，确认当前战斗组合不变；离开到安全场景后再次进入，确认模块、外观仲裁和雕像预览均已关闭。重新启用后确认原模块选择仍保留。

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

验收记录至少保存：游戏/Modding API 版本、模块 SHA-256、组合、循环数、最大对象/内存值、ModLog 路径和最终支持等级。

## PURITY / Sunset v10 专项顺序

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

## 0.5.1.0 四 Addon、全模块万神殿、总开关与外观

1. Abskoth、Marmalade、Radiance Extras、BAL 分别完成 `原版 → 模块 → 原版` 十轮，再启用四者组合完成死亡重试和胜利离场。
2. Radiance Extras 六项设置分别验证，并重启确认保存；BAL 菜单中不应出现独立 `Mod On`。
3. 五门最终辐光先只启用四个 Addon，检查结算、绑定、无伤、HUD、ESC 和 DreamReturn；再逐个验证旧 Mutator 与大型替换，重点确认原版 `Final Impact → Ending Scene → EndGGBossScene` 返回流程不被替换。
4. 安装已测试或结构兼容的 RadianceSkin 后依次测试 Boss Module、RadianceSkin、Vanilla；检查本体、光环、平台、Shot Charge、Radiant Orb Fader 和工坊雕像，同时确认音乐、背景、文本与终局未被 RadianceSkin 接管。
5. 禁用 RadianceSkin 时确认菜单只剩 Boss Module/Vanilla；未知哈希但结构兼容时显示“未测试兼容”，结构不兼容时自动回退并在日志列出缺失字段或 Hook。
6. Marmalade 先单独测试；若与 Any Radiance 2 等高频模块叠加，只做短时观察并确认菜单显示崩溃风险提示，发现 Marmu 持续累积应立即离场，不把该现象误判为热切换清理残留。
7. Any 3、Quasar、PURITY、Sunset、Aura、Omega、Uradiance 分别至少完成一次五门胜利；检查 Soul Orb、HUD、ESC 继续按钮、Knight 控制、绑定/无伤判定和五门结算动画。
8. 在工坊关闭总开关，确认 PURITY/Sunset 雕像恢复，RadianceSkin 若独立启用则重新接管其原始皮肤；重新启用总开关后确认 MR 外观来源选项再次生效。

## 0.5.1.1 玩家菜单

1. 最外层标题显示 `ManyRadiance`，不存在“多辐光运行时”或复数 `ManyRadiances`。
2. 在辐光战斗中更改两个以上模块，确认“待生效状态”逐项显示开启、关闭或难度变化；光标停留后长文本自动滚动。
3. 关闭总开关后，确认状态显示“关闭 ManyRadiance（待生效）”，并在下一次切换场景后完整停用。
4. RadianceSkin 行显示 `RS <版本> / 成功|实验版|不支持`，描述只说明当前皮肤与选择位置。
5. 辐光模块首行显示玩家说明；普通模块不再使用“旧版修改”等内部术语。
6. 制造一次 Dirty 审计结果后返回最外层，确认出现“目前存在污染模块，请重启游戏”。
