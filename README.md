# RF4 Lens

在 RF4 的离线地图里按 **F8**，看场景对象挂了哪些组件；点一个组件，就能看它的类型、字段和方法。也可以从类型反查当前快照里哪些对象用到了它。工作台是独立窗口，游戏里没有遮住画面的面板。

## 玩家怎么装

**已装好 OFCM 并能进本地地图：关游戏，把 Windows x64 玩家 ZIP 解压到游戏程序所在目录，照常进地图，按 F8。** 解压时合并同名文件夹。不要在游戏目录里再套一层压缩包同名文件夹。

分发文件名为 `RF4-Lens-0.6.3-win-x64.zip`。选择这个文件，不是 GitHub 自动生成的 Source code。桌面运行时已经装在包里，不用再装 .NET、敲命令或修改配置。服务端不用装 Lens。

已核对的组合：RF4 4.0.25034、Windows x64、BepInEx 6 IL2CPP 和包含 [Guid 修复 #3](https://github.com/OpenFisherCommunity/OFCM/pull/3) 的 OFCM 宿主。还没装 OFCM 的人先看[官方安装说明](https://github.com/OpenFisherCommunity/OFCM/blob/main/docs/INSTALL.md)。只用你已经隔离并能正常启动的本地副本。Lens 不会更改启动器、hosts 或游戏的联网方式。

## 怎么知道装好了

进本地地图，按 F8，看到「类型与成员 / 场景对象」就装好了。第一次打开需要解开自带的桌面运行时。再按 F8 回游戏。游戏退出时，由 F8 打开的窗口跟着退出；手动双击桌面程序打开的窗口可以单独翻历史。

如果 F8 没反应，先核对游戏目录里有没有下面三个位置。若有，查看 `BepInEx/LogOutput.log` 里的 `Lens F8 ready`。还没进私服会话不会启用 F8。若曾手动关闭 OFCM 的游戏状态读取（`EnableGameProbe`），或设置过 `RF4_LENS_OFFLINE=0`，也会保持停用。

| 游戏目录内的位置 | 用途 |
| --- | --- |
| `Mods/OFCM/community.privateliang.rf4lens/mod.json` | 让 OFCM 加载 Lens。 |
| `BepInEx/plugins/RF4Lens.Scene/RF4Lens.Scene.dll` | 读取场景、响应快捷键。 |
| `Tools/RF4Lens/RF4Lens.exe` | 显示桌面工作台。 |

从早期试用版升级时，先关游戏，移走旧目录 `Mods/OFCM/research.rf4lens/`，避免两份 Mod 同时注册。卸载只移除上表中的三个 Lens 子目录。本机快照和收藏保留。

## 数据留在哪里

进地图、切图时各采一次，之后默认每隔 120–300 秒再采。单批最多 20,000 个对象；标记「部分」的批次没有收全。可在「场景对象 → 采集设置」暂停或调低采集量。默认留存 24 小时，每个对象最多 50 条快照。快照和导航记录保存在本机的 `%LOCALAPPDATA%/RF4Lens`。

Lens 读取层级、名称、激活状态和组件类型。类型页读的是你本机的程序集声明，不是某个对象此刻的字段值。安装包不带客户端程序集、游戏资源或类型目录。

## 维护者怎么打包

源码、安装包和版本说明由作者仓库维护。社区名录只需指向作者的发布页。Mod ID 为 `community.privateliang.rf4lens`，许可证见 [MIT](LICENSE)。

准备 Windows x64、PowerShell 7.2+、.NET 10 SDK、官方 OFCM 源码（已验基线 `c912d22`），以及已生成 BepInEx interop 的本地离线副本。OFCM 和游戏目录都只作为输入。从本仓库运行：

```powershell
$ofcm = Read-Host '官方 OFCM 源码目录'
$game = Read-Host '离线 RF4 客户端目录'
./package.ps1 -OfcmRoot $ofcm -OfflineClient $game
```

产物是 `artifacts/releases/` 下的玩家 ZIP 和同名 `.sha256` 文件。脚本先把 ZIP 解到一个空目录，校验包清单，测试 OFCM 加载、私服会话、窗口唤起和退出，还会检查窗口实际加载的是包里的运行时。通过后才输出分发文件，已有的同名文件不会被覆盖。复验同一版本可传入新的 `-Destination`。本脚本只在本机打包，不会上传。

日常开发可运行 `./build.ps1 -OfcmRoot $ofcm -Check`，这一项不需要游戏文件。要检查 ZIP 本身，请用上面的 `package.ps1`。
