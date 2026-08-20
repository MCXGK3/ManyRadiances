# Module manifest examples

这里仅保存 manifest、来源和署名，不保存第三方 DLL。

使用方法：

1. 在游戏的 `Managed/Mods/ManyRadiances/Modules` 下新建与 manifest `id` 相同的目录。
2. 复制对应的 `module.json`。
3. 从 manifest 的 `sourceUrl` 或 Lumafly 获取 DLL，并使用 `assemblyFile` 指定的文件名放入同一目录。
4. 核对 DLL SHA-256。任何字节变化都会被拒绝，不能沿用旧版清理规则。
5. 公共依赖由 Modding API 正常安装和启用，不要复制进模块目录。

当前两个样例都只是 `Experimental`。它们代表最小闭环，不代表已经通过游戏内稳定等级验收。
