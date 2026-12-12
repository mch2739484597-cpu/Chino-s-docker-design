# 第三方组件与素材

Chino Docker design 的原创代码采用仓库根目录 LICENSE 中的 MIT 许可证。下列组件和品牌素材保留各自的声明。第三方商标及产品名称属于相应权利人。可在软件的「设置 → 关于与开源许可」中离线查看随附文本。

## 品牌图形

硬件品牌图形按厂商识别结果显示。work/BrandMarks.xml 保存了图形和逐项来源。Acer、Alienware、Apple、ASUS、Dell、Framework、Fujitsu、Honor、HP、Huawei、Intel、Lenovo、LG、MSI、NZXT、Panasonic、Razer、Samsung、Sony、Supermicro、System76、Toshiba 和 Xiaomi 的路径来自 Simple Icons 13.21.0。该项目按 CC0 1.0 发布其贡献，品牌所有者的权利和各自使用指南仍然适用。随附许可证与免责声明位于 licenses/Simple-Icons-CC0.txt 和 licenses/Simple-Icons-DISCLAIMER.md。[Simple Icons 13.21.0](https://github.com/simple-icons/simple-icons/tree/13.21.0)

ASRock 和 ZOTAC 使用 Wikimedia Commons 所列的品牌字标。版权与商标说明见各自文件页。Microsoft 四方图形用于识别该制造商。[ASRock 文件页](https://commons.wikimedia.org/wiki/File:ASRock_logo.svg) · [ZOTAC 文件页](https://commons.wikimedia.org/wiki/File:Logo_of_Zotac_International.svg) · [Microsoft 商标指南](https://www.microsoft.com/en-us/legal/intellectualproperty/trademarks)

## 原生运行库和安装程序

- 可选的 AI 官方网页会话使用 [Microsoft.Web.WebView2 1.0.3405.78](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3405.78) 的 .NET 包装器和加载器。版权归 Microsoft Corporation，随附许可见 licenses/WebView2-LICENSE.txt。浏览器运行时由 Windows 环境提供。

- LumaGenie.dll 由 Zig 0.13.0 的 Windows GNU 工具链静态链接。Zig 项目声明见 licenses/Zig-MIT.txt。LLVM 的 libc++、libc++abi 和 libunwind 的完整许可证及例外条款见 licenses/LLVM-*.txt。这些文件同时保留上游收录的历史声明。[Zig 0.13.0](https://github.com/ziglang/zig/tree/0.13.0) · [LLVM 项目](https://llvm.org/)
- Windows GNU 运行库来自 mingw-w64。发行版随附的版权与许可说明见 licenses/MinGW-w64-COPYING.txt。[mingw-w64](https://www.mingw-w64.org/)
- Windows 安装器由 Inno Setup 7.1.1 生成。版权归 Jordan Russell、Martijn Laan 及相应贡献者，许可证原文见 licenses/Inno-Setup.txt。[Inno Setup](https://jrsoftware.org/isinfo.php)

## 天气和城市地名

天气预报由 [Open-Meteo](https://open-meteo.com/) 提供，在线城市查找使用其 [地名服务](https://open-meteo.com/en/docs/geocoding-api)。地名与附近城市索引数据来自 [GeoNames](https://www.geonames.org/)，按 [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) 许可使用。随程序分发的离线索引经过筛选、名称整理与压缩，仅用于提示附近地名。该数据沿用原许可。

## 系统提供的组件

程序调用 Windows 提供的 .NET Framework、WPF、Windows Shell、Direct3D 和其他系统 API。应用图标、OEM 图形、媒体封面及壁纸可在运行时由对应应用或操作系统提供。项目的 MIT 许可适用于项目作者有权许可的内容。
