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
- `HardMode=0/1` 分别对应普通/困难。宿主不安装原语言、读档、梦钉 Hook，直接设置模式并安装 Hero/FSM/伤害战斗 Hook。

提取文件位于本地分析目录 `Resource/RadianceMods/Decompiled/PURITY-d6bf6dfd/Resources`，不会进入发行包。运行时雕像 Halo 直接从用户提供的、哈希吻合的源 DLL 读取。

## Sunset Radiance

- 文件：`SUNSET.Rad.dll`
- SHA-256：`e723866e1f2ee2e023a7901f423cdda437a537acc8faf9e84ef7c0fc150b1bb9`
- Entry：`SETTINGSUN_RADIANCE.SUNSET_RADIANCE`
- 程序集身份：`test, Version=1.0.0.0`；Mod 自报版本 `0.0.1.0`
- 对照仓库：<https://github.com/Rotaelis/SunSet-Rad>，本地 clone commit `c52ec06a037b87c1a3e6745b95751cef6f28de0e`
- 该 DLL 与仓库旧目录 `Sunset Rad v0.0.1.0` 对应，而不是当前 `SunSet Rad` 源码；因此不能按新版结构适配。
- DLL 没有嵌入资源；视觉使用原版对象和颜色修改。
- 原实现没有 `Unload()`，`Initialize` 直接挂 Hero、语言、FSM 和雕像 Hook。宿主只重装 Hero/FSM 战斗 Hook，并接管普通/困难、文本与雕像。

## 行为卸载策略

两者共用精确哈希适配器 `rotaelisRadiance`：Entry/私有 preload 只初始化一次；离场时解除回调、恢复共享材质和相机字段、移除模块程序集 Behaviour、清空其 ObjectPool 条目与静态场景集合、销毁已知工坊对象并恢复静态值。第三方程序集常驻内存，未知 DLL 版本拒绝使用这些规则。
