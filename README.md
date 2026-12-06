# RF4 Lens

在自己的 RF4 离线地图里按 **F8**，可以看一个场景对象挂了哪些组件，也可以从组件跳到本机程序集里的类型声明。同一个窗口里就能回到原对象。

## 安装与使用

已有能正常进入本地地图的 OFCM 客户端：**关游戏，把 `RF4-Lens-0.6.4-win-x64.zip` 解压到游戏程序所在目录，合并同名文件夹。照常进地图，按 F8。** 不要多套一层 ZIP 同名目录。再次按 F8 回到游戏；游戏退出时，由它打开的窗口也会退出。

当前目标是 Windows x64、RF4 4.0.25034、BepInEx 6 IL2CPP 和包含 [Guid 修复](https://github.com/OpenFisherCommunity/OFCM/pull/3)的 OFCM。没装宿主请先看[官方安装说明](https://github.com/OpenFisherCommunity/OFCM/blob/c912d223053812917f7c4a461288c8db8cd8e853/docs/INSTALL.md)。服务端无需安装 Lens。只装到已经隔离的本地客户端，Lens 不会帮你改 hosts 或切服。

分发由 **rf4-lens-mod** 的作者维护。请从作者发布页选玩家 ZIP，不要选 GitHub 自动生成的 Source code。桌面程序自带 .NET，首次打开会解开运行时。本候选版未做 Windows 程序签名或 OFCM 包签名，Windows 首次运行可能提示未知发布者。核对来源及同版 `.sha256` 后再决定是否运行，保留系统防护。校验和用来确认文件相同，不能证明发布者身份。

## 采集开关和限制

进入本地地图后会自动采集，**即使没按 F8**。切图也触发一次，以后默认每隔 120–300 秒再采。要暂停：**场景对象 → 采集设置 → 取消「在已隔离的本地会话自动采集」→ 保存设置**。默认每 5 秒读一次设置。关闭工作台本身不会暂停采集。

每批最多 20,000 个对象。每帧默认最多走 100 个遍历步骤，目标预算 3 毫秒；单次 Unity 调用不能中途停下，大地图仍可能卡顿。默认历史保留 24 小时，每对象最多 50 条，数据留在当前用户的本机。两次采样之间出现又消失的对象可能漏掉。类型页展示字段、属性和方法的声明，不展示对象此刻的字段值。[对象范围与读取边界](docs/DESIGN.md)

## 升级、卸载与排查

早期试用版用过 `research.rf4lens`：先关游戏和工作台，移走 `Mods/OFCM/research.rf4lens/`，再解压新包。普通同 ID 升级直接合并同名目录。卸载也先关闭两者，只删以下三个 **Lens 子目录**；本机收藏和快照会保留。

| 游戏内路径 | 用途 |
|---|---|
| `Mods/OFCM/community.privateliang.rf4lens/` | OFCM 清单和 managed Mod |
| `BepInEx/plugins/RF4Lens.Scene/` | F8 与场景采集插件 |
| `Tools/RF4Lens/` | 桌面工作台、说明和许可证 |

若 F8 没反应，先进本地地图并点回游戏，检查 `BepInEx/LogOutput.log` 是否有 `Lens F8 ready`，以及 `Tools/RF4Lens/RF4Lens.exe` 是否在位。曾显式设置 `RF4_LENS_OFFLINE=0` 或关闭宿主游戏探针的客户端需要恢复原本的离线设置。

[设计与能力声明](docs/DESIGN.md) · [验收记录与复验方法](docs/ACCEPTANCE.md) · [从标签构建和核对分发文件](docs/RELEASE.md) · [MIT 许可证](LICENSE)
