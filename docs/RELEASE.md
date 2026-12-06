# 从作者的源码标签生成玩家包

此仓库 `rf4-lens-mod` 是源码和分发的唯一维护入口。OFCM 是只读构建依赖。社区名录仅登记介绍及作者链接。源码快照、开发目录和临时构建目录都不作为另一个发布源。

在 Windows x64 上，从要打包的干净源码标签运行下面的命令。SDK 锁在 [global.json](../global.json)，PowerShell、运行时和 OFCM 提交锁在 [toolchain.json](../release/toolchain.json)。OFCM 也必须是干净的 Git 检出；完整构建使用离线客户端自己的 BepInEx 和 interop。

~~~powershell
$ofcm = Read-Host '官方 OFCM 源码目录'
$game = Read-Host '离线客户端目录'
$tag = git describe --exact-match --tags HEAD
./package.ps1 -SourceTag $tag -OfcmRoot $ofcm -OfflineClient $game
$zip = 'artifacts/releases/RF4-Lens-0.6.4-win-x64.zip'
./release/Verify-Package.ps1 -Zip $zip -SourceRoot .
~~~

输出有三份：玩家 ZIP、SHA-256、外置的 `.manifest.json`。清单记录 tag、commit、工具和依赖版本、引用文件哈希，以及 ZIP 中每个文件的路径、大小和 SHA-256。它不写生成时间和机器路径，不把自己的哈希塞回 ZIP。固定 ZIP 条目顺序、时间、属性和存储方式；换一处目录再从同一标签构建，比较两个 ZIP 和清单的完整 SHA-256。包内说明、许可证也参与比较。

标准宿主单独构建，不装进玩家 ZIP。下列命令只生成参考件或核对已安装的文件：

~~~powershell
./release/Standard-Host.ps1 -OfcmRoot $ofcm -OfflineClient $game -Output artifacts/standard-host
# 将参考件装入自己的测试副本后：
./release/Standard-Host.ps1 -OfcmRoot $ofcm -OfflineClient $game -Output artifacts/standard-host -CheckInstalled
~~~

按[实机验收步骤](ACCEPTANCE.md)测试这一份 ZIP。检查项通过、人工回执关联这份 SHA-256、作者决定发布后，再原样分发验收件。候选标签用 `v版本-rc.序号`；游戏里显示三段数字版本。玩家包使用显式文件清单，保留 Lens MIT 许可及对应运行时的许可、第三方通知。当前分发文件不附 Windows Authenticode 或 OFCM Ed25519 签名；SHA-256 不代替这两种签名。签名会改变实物指纹，将来若签名，应签完再生成清单并验收。
