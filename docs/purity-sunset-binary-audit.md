# PURITY / Sunset 精确二进制审计

本记录以本地 DLL 为适配依据，以 GitHub 源码为对照；适配规则只对以下 SHA-256 生效。

## PURITY

- 文件：`PURITY.dll`
- SHA-256：`d6bf6dfd0af1b648542363b5d05be9cfccb1abab65d0dcfd4e1e4f71e8149dc7`
- Entry：`PURITY.PURITY`
- 程序集身份：`PURITY, Version=1.0.0.0`；Mod 自报版本 `0.0.3.0`
- 对照仓库：<https://github.com/Rotaelis/PURITY>，本地 clone commit `1ab249f42e7b91d47de126cbf3effc5fe447d872`
- dnSpy/dnlib 后端提取到 13 个嵌入资源：8 个 WAV、3 个 skin PNG、2 个 Halo PNG，总计 104,264,965 bytes。
- 原实现没有 `Unload()`；`Initialize` 建立私有 preload/音频后只挂 `GameManager.LoadGame`，读档时再挂语言、Hero、FSM、伤害和雕像 Hook。
- `HardMode=0/1` 分别对应普通/困难。宿主不安装原语言、读档、梦钉或 HeroUpdate Hook；Entry 只初始化一次以取得 preload、资源与音频，战斗只安装 FSM/伤害 Hook。

提取文件位于本地分析目录 `Resource/RadianceMods/Decompiled/PURITY-d6bf6dfd/Resources`，不会进入发行包。运行时雕像 Halo 直接从用户提供的、哈希吻合的源 DLL 读取。

## Sunset Radiance

- 文件：`SUNSET.Rad.dll`
- SHA-256：`e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9`
- Entry：`SETTINGSUN_RADIANCE.SUNSET_RADIANCE`
- 程序集身份：`test, Version=1.0.0.0`；Mod 自报版本 `0.0.1.0`
- 对照仓库：<https://github.com/Rotaelis/SunSet-Rad>，本地 clone commit `c52ec06a037b87c1a3e6745b95751cef6f28de0e`
- 该 DLL 与仓库旧目录 `Sunset Rad v0.0.1.0` 对应，而不是当前 `SunSet Rad` 源码；因此不能按新版结构适配。
- DLL 没有嵌入资源；视觉使用原版对象和颜色修改。
- 原实现没有 `Unload()`，`Initialize` 直接挂 Hero、语言、FSM 和雕像 Hook。宿主会立即移除原回调，不重装 HeroUpdate，只安装 FSM 战斗 Hook并接管普通/困难、文本与雕像。

## 行为卸载策略

两者共用精确哈希适配器 `rotaelisRadiance`。Normalizer v9 把两个精确 DLL 的 `ChangeColor.ChangeStart/FixedUpdate` 与 `Away.FixedUpdate` 改写到 MR 安全代理，缓存不会复用 v8 产物。

- 每次 `GG_Radiance` 以 `Scene.handle` 建立独立战斗会话，只查询该场景根对象；旧场景、inactive preload 和其他已加载场景不会参与匹配。
- 原 `SceneSwitchDetector`、`Dreamcheck`、`Dreamcheck2`、`CameraControl` 永不运行，因此不会在返回工坊后重写 `dreamBossScene`、`dreamStatueStatePD`、DreamToggle owner 或存档状态。
- throne/pillar 使用每场绝对基线，只移动一次；背景渲染器、寻神者人群与 PURITY 两个 Gate 都按当前场景登记并条件恢复。
- PURITY 每场克隆 `MusicCue`、`channelInfos` 和 channel record 后才写 BGM1/BGM2；离场恢复 FSM action 引用并销毁克隆，Sunset 始终看到未污染的原版 cue。
- 相机缩放只在当前战斗写入；离场仅在当前值仍等于 MR 最后写入值时恢复。检测到其他 Mod 后写时停止接管并保留外部值。
- 工坊预览以 `sceneHandle + statueId + moduleId + mode` 幂等。PURITY 只隐藏原网格/Plaque并移动可见子物体，Sunset 保留原雕像；两者都不写 BossScene、DreamToggle owner、挑战状态或碰撞实体。

离场时还会解除回调、恢复共享材质、移除模块程序集 Behaviour、清空其 ObjectPool 条目与静态场景集合并恢复有所有权的静态值。第三方程序集常驻内存，未知 DLL 版本拒绝使用这些规则。
