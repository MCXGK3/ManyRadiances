# ManyRadiances 0.5.2.1

适用于 Hollow Knight 1.5.78。ManyRadiances 是外部辐光模块的宿主：它负责检查、加载、切换与清理第三方 Boss DLL，但不随本模组重新分发这些 DLL。

## 安装

1. 将本压缩包完整解压到 `hollow_knight_Data/Managed/Mods/ManyRadiances`。
2. 压缩包已经包含 `Modules/<module-id>/module.json`，请把需要的原始 DLL 放入相应目录。
3. DLL 文件名必须与该目录 `module.json` 中的 `assemblyFile` 一致；必要时可以重命名文件，重命名不会改变哈希。
4. Satchel、Vasi、SFCore、WavLib、HKMirror、ModCommon 等前置仍由 Lumafly/Modding API 正常安装，禁止复制到 `Modules`。
5. ManyRadiances 只在游戏启动时扫描模块。新增或替换 DLL 后需要完全重启游戏。

ManyRadiances 会严格核对 SHA-256。下表的“精确下载”均已验证其压缩包内 DLL 与随附 manifest 哈希一致；仅有源码或致谢链接的旧模块，必须使用你自己保存的精确旧二进制。版本更新并不代表兼容，哈希不一致时模块会被安全禁用。

## 致谢与精确下载

`Any Radiance 1`、`Any Radiance 2` 和 `Any Radiance 3` 归入同一原作者系列。1/2 的旧发布后来被删除；现存 Any Radiance 3 仓库由 jngo102 发布，Any Radiance 2 的 1.5 移植由 EarlyHemisphere 维护。这里的游戏内名称是 **Any Radiance 3**，不会把 Any 1 或 Any 2 改名为 3。

| 模块 | 作者、源码与致谢 | 与随附 manifest 匹配的下载 |
| --- | --- | --- |
| Any Radiance 1 | [Any Radiance 系列现存仓库](https://github.com/jngo102/AnyRadiance)；旧版发布已删除 | 暂无公开精确下载，请使用自存旧 DLL |
| Any Radiance 2 | 原 Any Radiance 作者；[EarlyHemisphere 的 1.5 移植](https://github.com/EarlyHemisphere/HollowKnight.AnyRadiance2-1.5) | [v1.0.1 AnyRadiance.zip](https://github.com/EarlyHemisphere/HollowKnight.AnyRadiance2-1.5/releases/download/v1.0.1/AnyRadiance.zip) |
| Any Radiance 3 | [jngo102 / AnyRadiance](https://github.com/jngo102/AnyRadiance) | [1.0.0.0 Windows](https://github.com/jngo102/AnyRadiance/releases/download/1.0.0.0/AnyRadiance_Windows.zip) |
| Any Radiance Prime | [EarlyHemisphere / Any-Radiance-Prime](https://github.com/EarlyHemisphere/Any-Radiance-Prime)，并按上游说明致谢 Bob Fred 与 Allison Fleischer | [v1.0.6](https://github.com/EarlyHemisphere/Any-Radiance-Prime/releases/download/v1.0.6/AnyRadiancePrime.zip) |
| Atomic Radiance | Lordette；[Hollow Knight Modding Discord 来源讨论](https://discord.com/channels/1057517144474144888/1074058236979843114) | 暂无公开精确下载，请使用自存旧 DLL |
| Aura Radiance | [OsHK00 / AuraRad](https://github.com/OsHK00/AuraRad) | [Release 3](https://github.com/OsHK00/AuraRad/releases/download/3/AuraRadiance.zip) |
| Biblically Accurate Lasers | [thegodfriend](https://github.com/thegodfriend/BiblicallyAccurateLasers) | [v1.1.0](https://github.com/thegodfriend/BiblicallyAccurateLasers/releases/download/v1.1.0/BiblicallyAccurateLasers.zip) |
| Double Radiance | [ygsbzr](https://github.com/ygsbzr/HollowKnight.DoubleRadiance) | [HK 1.5 / DoubleRadiance.1578.dll](https://github.com/ygsbzr/HollowKnight.DoubleRadiance/releases/download/1.5/DoubleRadiance.1578.dll) |
| Dumb Radiance | 作者/来源：[哔哩哔哩 UID 379726654](https://space.bilibili.com/379726654) | 暂无公开精确下载 |
| Immortal Light | [MCXGK3](https://github.com/MCXGK3/ImmortalLight) | [0.0.1.1](https://github.com/MCXGK3/ImmortalLight/releases/download/0.0.1.1/ImmortalLight.zip) |
| Iron Head Radiance | Lordette；[Hollow Knight Modding Discord 来源讨论](https://discord.com/channels/1057517144474144888/1074058236979843114) | 暂无公开精确下载，请使用自存旧 DLL |
| Laser Hudiance (Sin) | [MCXGK3 / ElderFu](https://github.com/MCXGK3/ElderFu) | [m.x.1.1 / laser.hudiance.dll](https://github.com/MCXGK3/ElderFu/releases/download/m.x.1.1/laser.hudiance.dll) |
| Marmalade | [TheMathGeek314](https://github.com/TheMathGeek314/Marmalade) | [v1.0.0.0](https://github.com/TheMathGeek314/Marmalade/releases/download/v1.0.0.0/Marmalade.zip) |
| Nightclub Radiance | [MCXGK3 / ElderFu](https://github.com/MCXGK3/ElderFu) | [m.x.0.1](https://github.com/MCXGK3/ElderFu/releases/download/m.x.0.1/laser.hudiance.dll) |
| Omega Radiance | [Talezshadid](https://github.com/Talezshadid/Omega-Radiance)，基于 Any Radiance | [OmegaRadiance.dll](https://raw.githubusercontent.com/Talezshadid/Omega-Radiance/main/OmegaRadiance.dll) |
| PURITY | [Rotaelis](https://github.com/Rotaelis/PURITY) | [v1.0.3.0](https://github.com/Rotaelis/PURITY/releases/download/v1.0.3.0/PURITY.zip) |
| Quasar Radiance | [Talezshadid / Shattered Quasar](https://github.com/Talezshadid/Shattered-Quasar-)，复用 Any Radiance 架构 | [Release A](https://github.com/Talezshadid/Shattered-Quasar-/releases/download/A/ShatteredQuasar.dll) |
| Radiance Extras | [Zickles](https://github.com/Zickles/RadianceExtras) | [1.0.3](https://github.com/Zickles/RadianceExtras/releases/download/1.0.3/RadianceExtras.zip) |
| Sunset Radiance | [Rotaelis](https://github.com/Rotaelis/SunSet-Rad) | [1.0.0.1](https://github.com/Rotaelis/Sunset-Rad/releases/download/1.0.0.1/SUNSET.Rad.dll) |
| Supernova Radiance | [radiantnova](https://www.youtube.com/@radiantnova) | 暂无公开精确下载，请使用自存旧 DLL |
| Ultimatum Radiance | 原作：[AllisonFleischer](https://github.com/AllisonFleischer/hollowknight-ultimatumradiance)；[EarlyHemisphere 的 HK 1.5 分支](https://github.com/EarlyHemisphere/hollowknight-ultimatumradiance) | [v1.0.0 / Ultimatum.Radiance.dll](https://github.com/EarlyHemisphere/hollowknight-ultimatumradiance/releases/download/v1.0.0/Ultimatum.Radiance.dll)；MR v12 会把遗留 ModCommon 调用改到 SFCore |
| Uradiance | [MCXGK3 / HollowKnight-rogue / URadiance](https://github.com/MCXGK3/HollowKnight-rogue/tree/main/ModBosses/URadiance)；当前 DLL 是早期单独内测版 | 暂无公开精确单品下载，请使用自存 DLL |
| RNG Radiance | xieedechunniunai；当前为作者本地自用版 | 暂无公开下载；使用 `1.0.1.4 / D9E247…A9C19` 精确 DLL |
| Abskoth | [AngelSassin](https://github.com/AngelSassin/Abskoth) | [v1.0](https://github.com/AngelSassin/Abskoth/releases/download/v1.0/Abskoth.zip) |

## Forgotten Light 特例

Forgotten Light 来自 Hoo-Knows 的 [Challenge Mode / ForgottenLightU.cs](https://github.com/Hoo-Knows/HollowKnight.ChallengeMode/blob/master/ChallengeMode/Modifiers/ForgottenLightU.cs)。由于完整 Challenge Mode 体量较大，ManyRadiances 把这一项作为特例内嵌并加入了对象池回滚，而不是要求玩家加载整个 Challenge Mode。原实现采用 MIT License，版权与许可全文见 `THIRD-PARTY-NOTICES.md`。

## 使用与安全提示

- 菜单修改通常在离开战斗、经过安全场景并再次进入辐光时生效。
- PURITY、Sunset 等大型替换互斥；Marmalade 与高频光球模块叠加有卡死风险，菜单会显示警告。
- 清理审计失败时会显示污染状态并要求重启，不能强制绕过。
- RadianceSkin 是可选联动，不属于外部 Boss 模块；其皮肤仍在 RadianceSkin 自己的菜单中选择。
- `Cache`、`Settings` 和日志由运行时在本机生成，不属于发行内容。

项目源码、问题追踪和更详细的架构说明见 ManyRadiances 仓库。
