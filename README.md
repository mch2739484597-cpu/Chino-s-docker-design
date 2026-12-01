# Chino Docker design

Windows 桌面 Dock，包含固定应用、多窗口预览、窗口动效、顶部状态栏和桌面恢复功能。

## 使用

从 Windows 发行包运行安装程序，或在便携版的 x64 / x86 文件夹中启动 Chino Docker design.exe。同一目录下的 DLL 和辅助程序需一起保留。可在 Dock 的设置中启用或关闭各项功能。

点击顶部栏的网络、蓝牙或音量图标可以打开控制中心。面板跟随桌面壁纸的主色，已开启的功能用同色高亮。Wi-Fi 联网后会显示网络名，蓝牙连接后会显示设备名。将鼠标移到卡片上可查看完整名称，点击卡片可查看连接列表。

## 接收和发布更新

从 2.2.0 起，只有点击「设置 → 立即检查」并发现可安装的新版时，Dock 才弹出更新确认。选择「更新并重启 Dock」开始更新，选择「暂不更新」或关闭对话框即可继续使用当前版本。自动检查和后台下载可分别在设置中控制。开启自动检查后，Dock 会在启动时和运行期间每 30 分钟在后台检查版本。默认来源为本项目的 GitHub Releases，已选择本地或局域网更新目录的用户可点击「使用 GitHub」切换来源。

发布时将正式版标签设为与安装包相同的版本（例如 `v2.2.0`），将打包脚本生成的 Windows ZIP 原样上传，并将该 Release 设为 Latest。客户端使用 GitHub 的附件摘要和包内更新清单校验安装程序。使用 2.1.27 或更早版本的用户需要先手动升级，之后即可在设置中检查 GitHub 更新。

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
```

work/ 包含桌面程序、原生组件、辅助程序与安装脚本。outputs/ 中的两份 HTML 和 work/tour/ 中的图片是安装器所需的离线指南资源。Windows 发行包和本地更新清单生成在 outputs/。项目版本同时写在 work/LumaDock.cs 和 work/LumaDock.iss 中。

## 许可

© 2026 猫猫占领智乃。原创代码采用 [MIT](LICENSE) 许可证。品牌图形、工具链运行库和安装器的归属见[第三方声明](THIRD-PARTY-NOTICES.md)及 [licenses](licenses)。软件的「设置 → 关于与开源许可」也可以离线查看这些文件。
