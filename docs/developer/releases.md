# 自动发布流程

更新：2026-11-15。主仓库为 [noobdawn/gakumas-story-studio](https://github.com/noobdawn/gakumas-story-studio)，简称 GSS。文档改为 Sites 托管，保留独立本地源码。

## 程序

普通 push/PR 在 GitHub 托管 Windows runner 做源码与逻辑检查。版本标签 `v*` 触发单独的 Release workflow，构建使用已安装 Unity 6000.3.24f1 且许可可用的专用 Windows runner，标签包括 `self-hosted, Windows, X64, gss-release`。不给 PR 配置此 runner。

在仓库建立 release environment，配置变量 GSS_UNITY（Unity.exe）及 GSS_TOOLS（ffmpeg.exe、ffprobe.exe、vgmstream-cli.exe、所需 DLL 和 THIRD_PARTY_NOTICES.txt 所在目录）。为发布分支／标签及 environment 设置维护者保护。源码版本与标签必须一致。

顺序：依赖安装 → Node／Python 检查 → Unity 人工 GPU 检查与构建 → 便携 Python 准备 → Electron/Player/Python/工具/预设组包 → 哈希清单 → 上传 artifact → 托管 runner 使用最小 contents:write 权限创建 Release。只有成功构建才进入发布；带连字符的版本标为 prerelease。失败不上传半成品 Release，不覆盖同名已发布版本。

当前 release-policy.json 保持关闭：代码许可证、制作人图片的公开再分发依据、具体媒体工具构建的分发材料待确认。分别更新 projectLicense、commonAssetsRedistribution、runtimeToolsRedistribution 后再启用 releaseEnabled。CI 脚本已准备。源码同步使用 main 分支，仅触发普通 Checks；不创建版本标签，不开启 release-policy.json。专用 runner、release environment 与首次远程 Release 仍待配置和验证。

## 本地组包

日常只保留 `build/`，使用 [单 build 工作流](local-builds.md)；`--no-archive` 不生成重复 ZIP。发布工作流仍输出 ZIP 与 SHA-256 供 GitHub Release 下载。

使用 scripts/prepare-python.py 准备新的便携 Python 目录。scripts/package.py 通过 --python、--tools、--player 指向明确运行时输入，--output 必须为新目录。输出包含 GSS.exe、运行时、通用预设、源码与哈希；不包含用户库、密钥、游戏资源或 Unity Library。

本地候选工具输入已保留 FFmpeg 6.0（Gyan full build）的 GPL v3 文件与构建 README，以及 vgmstream r2168 的 COPYING、README、USAGE。当前仅用于本机候选验证，公开版本还需确定工具构建及其完整分发材料；不要仅凭文件名 THIRD_PARTY_NOTICES.txt 判断已经审核完毕。

源码包含带修订与哈希的翻译提示词、180 条发音替换词以及完整声音下载清单；引擎和声库由用户向导安装到数据目录，不默认占用下载包体积。新版本预设使用稳定 ID 和修订标记，已有用户修改不被覆盖。

### 组包前卫生检查

以下问题在 2026-12-09 那次本地发布中实际踩到，组包前逐条过一遍。

1. **源码树里的备份文件会被打进包。** `scripts/package.py` 的 `ignore` 只排除 `node_modules`、`tests`、`__pycache__`、`test_*` 和 `*.pyc`，**不排除 `.bak`、`.orig`、`*~`**。2026-12-09 那次就把 `services/host/ui_transition_graph_cache.py.bak-20261206T193109` 带进了 `build/`。组包前先清掉源码树里的临时备份，或给 `package.py` 补排除规则。改动过的文件想留底，放 `.local/` 而不是源码目录。
2. **`debug.log` 与 `services/host/__pycache__/*.pyc` 是运行残留，不是打包产物。** `debug.log` 由 Electron crashpad 在运行时写出；`.pyc` 由 GSS 启动后 Python 导入模块时生成（`package.py` 本身已排除 `__pycache__`）。跑过 GSS 或 player 之后再执行 `verify-package.py build`，必然因 `debug.log` 报 `Unexpected package contents`。**正确做法是删掉 `build/debug.log` 后重跑校验，不要去放宽 `verify-package.py` 的白名单。**
3. **替换前确认没有残留进程占着目录。** `build` → `previous` 的原子替换会因 `CreatorPlayer.exe` 或 `GSS.exe` 还开着而报 `对路径的访问被拒绝`。抓帧脚本跑完、GSS 关掉之后再替换。
4. **`build-player.ps1` 必须带 `-GpuExportPrototype`。** 否则 `package.py` 以 `Player lacks production GPU export` 拒绝，产物缺 `creator-production-gpu-v1` 和 `GSSGpuExport.dll`。
5. **不要用 `GSS.exe` 或 `CreatorPlayer.exe` 的哈希判断版本。** 这两者只是启动外壳，跨版本字节完全一致（2026-12-09 那版两者 md5 与新 build 相同）。判断版本看 `runtime/player/CreatorPlayer_Data/Managed/Assembly-CSharp.dll` 或 `manifest-sha256.json`。

## 独立文档站

documentation 保留 content/*.json、assets 和 Python 静态构建器；由 Sites 保存源码及托管，不放到 GitHub。site.json 已配置主仓库与 Releases 链接。运行 python scripts/build.py 校验本地链接后，使用 Sites 发布同一源码版本。

## 官方依据

- [GitHub Release CLI](https://cli.github.com/manual/gh_release_create)：标签校验、自动发行说明和 prerelease。
- [GitHub Pages 自定义工作流](https://docs.github.com/en/pages/getting-started-with-github-pages/using-custom-workflows-with-github-pages)：Pages artifact、部署权限与 environment。
- [Unity 6000.3 命令行构建](https://docs.unity.com/en-us/engine/6000.3/manual/building-and-publishing/build-command-line)：批处理显式选择目标平台与工程。
- [VOICEVOX Core 使用方式](https://github.com/VOICEVOX/voicevox_core/blob/main/docs/guide/user/usage.md)：Core、ONNX Runtime、词典与 VVM 依赖分工。

## 维护边界

软件包自动发布与应用内自动更新是不同能力；本轮只实现前者的工作流，没有后台自动下载并替换正在运行的创作器。可见预览、真实桌面拖放和导出仍按用户手动验收结果记录。
