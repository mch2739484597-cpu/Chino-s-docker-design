# Chino Docker design

Chino Docker design 为 Windows 10 和 Windows 11 提供桌面 Dock、窗口预览和顶部控制中心。把常用应用固定在 Dock 上，悬停预览同一应用的多个窗口，也可以从顶部栏查看 Wi-Fi、蓝牙和声音输出。控制中心随壁纸配色。

## 使用

从 Windows 发行包运行安装程序，或在便携版的 x64 / x86 文件夹中启动 Chino Docker design.exe。同一目录下的 DLL 和辅助程序需一起保留。可在 Dock 的设置中启用或关闭各项功能。

在开始菜单、启动台或两者的搜索结果中右键单击应用，可以固定到 Dock、以管理员身份运行、打开文件位置或卸载。灰色选项表示该应用没有对应的 Windows 操作。卸载前会显示应用名称，请确认后继续。

点击顶部栏的网络、蓝牙或音量图标可以打开控制中心。面板跟随桌面壁纸的主色，已开启的功能用同色高亮。Wi-Fi 联网后会显示网络名，蓝牙连接后会显示设备名。将鼠标移到卡片上可查看完整名称，点击卡片可查看连接列表。

如果切换到某个应用时窗口出现彩色细边，或整条标题栏都变成同一种颜色，请打开「设置 → 桌面与窗口」，关闭「标题栏和窗口边框使用强调色」。此开关对应当前 Windows 账户的「个性化 → 颜色」设置。再次开启即可恢复强调色。

## 接收和发布更新

从 2.2.0 起，只有点击「设置 → 立即检查」并发现可安装的新版时，Dock 才弹出更新确认。选择「更新并重启 Dock」开始更新，选择「暂不更新」或关闭对话框即可继续使用当前版本。自动检查和后台下载可分别在设置中控制。开启自动检查后，Dock 会在启动时和运行期间每 30 分钟在后台检查版本。默认来源为本项目的 GitHub Releases，已选择本地或局域网更新目录的用户可点击「使用 GitHub」切换来源。

v2.2.2 默认开启「自动选择 GitHub 下载加速线路」。需要下载时，Dock 会读取同一更新包的小片段，比较 GitHub、GH-Proxy 和 GHFast 的速度。支持分段的线路可使用最多四个连接，设置页显示线路、进度和下载速度。文件中断或摘要不一致时会重试。速度取决于运营商、线路负载和发布端。

如果检查版本或获取附件失败，打开「设置 → 自动更新」，点击「一键修复 GitHub 直连」。Dock 会读取正式版信息并试取 Windows ZIP 的实际内容，在本应用内保存可用的官方连接方式。检测涵盖免代理直连、Windows 当前网络设置、GitHub Releases 和附件 API。修复结果会显示在按钮下方。旧版本如果无法联网更新，可以从发行包手动升级到 v2.2.2，后续版本即可使用加速功能。

发布时先构建 Windows ZIP，打包脚本会同时生成 `updates/release.json`。把源码和这份清单提交到仓库，在该提交上创建正式版标签（如 `v2.2.4`），将 Windows ZIP 原样上传到 Release 的 Assets，并设为 Latest。GitHub API 可用时，客户端直接使用其附件摘要。通过公共加速线路查询版本时，客户端还会读取同标签的仓库清单进行核对，依次尝试 GitHub Raw 与 jsDelivr。下载完毕后继续校验 ZIP 的 SHA-256、包内清单、安装程序摘要及版本。

## 报告问题

在「设置」勾选「记录运行日志」，重现问题，然后点击「导出日志报告…」。如果 Dock 异常退出或被强制结束，重新打开后也能导出已有日志。在 GitHub Issue 中说明出现问题的大致时间、操作步骤和预期表现，并附上检查过的 .log 文件。

日志默认关闭。记录文件位于 %LOCALAPPDATA%\LumaDock\Logs，按大小轮换，保留最近五份。导出的单个 UTF-8 报告按先后顺序合并这些记录，时间使用 UTC。日志可包含软件与系统版本、进程号、功能开关、状态变化、异常类型和结果码。报告只保存到你选择的位置。

## 从源码构建

在 Windows 上使用 64 位 PowerShell，从仓库根目录执行。需要 .NET Framework 4.8、Windows 10/11 的系统 WinMetadata 和 Zig 0.13.0。打安装包时需要 Inno Setup 7.1.1 及其 ChineseSimplified.isl 语言文件。构建脚本使用系统自带的 .NET Framework C# 编译器。

```powershell
# zig.exe 在 PATH 上时无需设置此变量
$env:LUMA_ZIG = 'C:\Tools\zig\zig.exe'
.\work\build.ps1 -Architecture x64
.\work\build.ps1 -Architecture x86
# 用已安装的 Inno Setup 编译器编译，或将它加入 PATH 后执行
ISCC.exe .\work\LumaDock.iss
.\work\package-release.ps1
python .\work\package-source.py
```

work/ 包含桌面程序、原生组件、辅助程序与安装脚本。outputs/ 中的两份 HTML 和 work/tour/ 中的图片是安装器所需的离线指南资源。Windows 发行包和本地更新清单生成在 outputs/。项目版本同时写在 work/LumaDock.cs 和 work/LumaDock.iss 中。

## 许可

© 2026 猫猫占领智乃。原创代码采用 [MIT](LICENSE) 许可证。品牌图形、工具链运行库和安装器的归属见[第三方声明](THIRD-PARTY-NOTICES.md)及 [licenses](licenses)。软件的「设置 → 关于与开源许可」也可以离线查看这些文件。
