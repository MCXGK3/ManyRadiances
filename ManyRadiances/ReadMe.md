# ManyRadiances Runtime

ManyRadiances 现在从 `Modules/<module-id>/module.json` 发现外部辐光 DLL，并只在安全的 `GG_Radiance` 场景边界切换行为。第三方 DLL 不随本 Mod 分发。

运行目录、manifest schema、兼容性和构建说明见源码仓库根目录 `README.md`。所有模块在精确 SHA-256 和依赖校验通过后才可加载；`Dirty` 状态必须重启游戏。
