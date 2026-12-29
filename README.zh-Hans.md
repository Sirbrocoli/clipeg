<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.png"><img src="assets/logo.png" alt="CliPeg" width="520"></picture></p>

<p align="center">把截图和复制的内容挂上彩带，它们就会自己变轻，画质不变。</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="下载 macOS 版" src="assets/readme/en/mac.png" width="273" height="64"></a>
  &nbsp;
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/windows-dark.png"><img alt="下载 Windows 版" src="assets/readme/en/windows.png" width="273" height="64"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="latest" src="https://img.shields.io/github/v/release/Sirbrocoli/clipeg?label=latest&labelColor=F5F3EF&color=F5F3EF&cacheSeconds=3600"></a>
  <a href="https://github.com/Sirbrocoli/clipeg"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Sirbrocoli/clipeg?label=stars&labelColor=F5F3EF&color=F5F3EF"></a>
  <img alt="macOS 14 及更高版本" src="https://img.shields.io/badge/macOS-14%2B-F5F3EF?labelColor=F5F3EF">
  <img alt="Windows 10 和 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-F5F3EF?labelColor=F5F3EF">
  <a href="LICENSE"><img alt="MIT 许可证" src="https://img.shields.io/badge/license-MIT-F5F3EF?labelColor=F5F3EF"></a>
</p>

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/demo-dark.gif"><img src="assets/readme/en/demo-light.gif" alt="截图挂上彩带，并显示它变小了 81%" width="800"></picture></p>

<p align="center"><a href="README.md">English</a> · <a href="README.ko.md">한국어</a> · <a href="README.ja.md">日本語</a> · <b>简体中文</b> · <a href="README.es.md">Español</a> · <a href="README.fr.md">Français</a> · <a href="README.it.md">Italiano</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.vi.md">Tiếng Việt</a> · <a href="README.hi.md">हिन्दी</a> · <a href="README.el.md">Ελληνικά</a> · <a href="README.az.md">Azərbaycanca</a> · <a href="README.gl.md">Galego</a></p>

CliPeg 是一款把剪贴板管理和文件压缩合二为一的应用。截一张图或复制一张图片，它就会挂到屏幕顶部的彩带上；挂上的那一刻，文件就在保持画质的同时变小了。不用按按钮，也不用去找压缩网站：图片角落会立刻出现“−81%”这样的标记。它在 macOS 上住在菜单栏，在 Windows 上住在托盘。

## 挂上就变轻

剪贴板应用保存你复制的东西，压缩工具缩小你挑出的文件。CliPeg 把这两件事合成一步，所以在你想到要压缩之前，文件就已经变小了。

- **不需要第二个应用。** 截图、挂上、变小一次完成。不必从桌面翻出文件再拖进压缩工具。
- **没有要选的东西。** 保持默认强度“标准”，剩下的交给 CliPeg。在我们自己的对比测试中，截图小了 57%，录屏小了 90%。
- **省了多少，一眼可见。** 每张图片的角落都会显示它小了多少；批量压缩结束时会给出“−81% · 12 个文件，48 MB → 9 MB”这样的合计。
- **发送时已经变轻。** 复制的图片会以压缩后的样子回到剪贴板，粘贴到聊天或邮件里的那一刻就已经很轻。

## 使用方法

1. 像平常一样截图。
2. 彩带带着截图从屏幕顶部降下来，角落显示它小了多少。
3. 点击图片即可复制，也可以把它拖进其他应用。在彩带上拖动可以调整顺序。

| | macOS | Windows |
|---|---|---|
| 截图 | Shift+Command+4（或 3、5） | Win+Shift+S 或 Print Screen |
| 放下或收起彩带 | Shift+Command+2 | Win+Shift+W |
| 不用鼠标选卡片 | 按住 Shift+Command，按 1 或 2 移动，松开即复制 | 按住 Win+Shift，按 Q 或 W 移动，松开即复制 |

## 它还能做什么

- **录屏也会挂上。** 压缩录屏时，一个圆环会逐渐填满，显示进度。
- **文字、链接和文件也能挂。** 打开“挂上复制的内容”，复制的文字会变成便签，链接会连同网站一起挂上，在访达或文件资源管理器中复制的文件会原地挂上。从密码管理器复制的密码不会被保存。
- **也能压缩你已有的文件。** 选择图片、录屏、GIF 或 PDF，也可以选整个文件夹。
  - macOS：在访达中右键 › 菜单底部的“服务” › “用 CliPeg 压缩”。也可以把它们拖到菜单栏的 CliPeg 图标上。
  - Windows：在文件资源管理器中右键 › “用 CliPeg 压缩”（Windows 11 在“显示更多选项”里）。“发送到”菜单里也有。
- **能按文字查找。** 在彩带的搜索框里输入，也能按截图里显示的文字找到截图。文字识别只在你的电脑上进行。
- **还能看着别的文件夹。** 选一个文件夹，保存到那里的新图片会挂到彩带上。
- **原件保留 7 天。** 不满意结果时，右键图片选择“恢复原件”。批量压缩之后，菜单里的“恢复刚压缩的 12 个”这样的项目可以把它们全部恢复。

右键图片可以选择“更强力地压缩”“宽高减半”“转换为 WebP”和“停止压缩”。更强力地压缩、减半和转换都会从保留的原件重新开始，所以画质不会损失两次。在菜单里可以选择强度、暂停压缩、彩带的大小和外观（跟随系统设置、浅色、深色，或白天浅色夜晚深色）。

## 画质不变，文件变轻

默认强度“标准”的目标是在正常大小下看不出差别。要找出差别，得把两张并排放大来看。

| 强度 | 截图 PNG | 照片 JPEG | 录屏 |
|---|---|---|---|
| 轻度 | 像素相同 | 像素相同 | 画质相同，重新封装为 MP4 |
| **标准（默认）** | −57% | −34% | −90% |
| 强 | −68% | −79% | −94% |

压缩后，每个文件都会和原件对比打分，低于标准的文件改用无损压缩。

<details>
<summary>测量方法，以及不处理的文件</summary>

- 数字来自我们自己的对比测试。图片用 SSIMULACRA2 打分，满分 100：90 分以上放大后也几乎一样，85 分左右放大后勉强能看出，80 分左右放大后能看出。视频用 VMAF 打分，95 分以上就很难分辨。
- “标准”下截图 90 分，照片 86.5 分，录屏 VMAF 96.5。“强”下分别为 81.5、79.4 和 95.4。“标准”下低于 80 分、“强”下低于 70 分的文件只做无损压缩。
- CliPeg 会给压缩过的文件做标记，不会再压缩第二次。
- 不处理动态 PNG、带 HDR 数据的 JPEG、已签名的 PDF、已锁定的文件，以及应用和照片图库等包内的文件。
- iPhone 的照片格式 HEIC 会变成几乎到处都能打开的 JPEG。录屏（MOV）会变成 MP4（H.264）。由于要保持画质，HEIC 照片变成 JPEG 后可能会稍微变大。
- GPS 位置和设备信息会被删除。拍摄日期和颜色配置文件会保留。

</details>

## 安装

上面的按钮会打开最新的发布页面。先在那里确认版本号，再选择文件。

- **macOS：** 打开 `.dmg`，把 CliPeg 拖到“应用程序”。需要搭载 Apple 芯片、macOS 14 或更高版本的 Mac。
- **Windows：** 运行 `.exe` 就行。没有安装程序：CliPeg 会自己安顿在 `%LOCALAPPDATA%\CliPeg`，并在托盘放一个图标。支持 Windows 10 和 11。

CliPeg 没有用付费的开发者证书签名，所以系统第一次会拦下它。

- **macOS 14：** 在“应用程序”中右键 CliPeg，选择“打开”。
- **macOS 15 及更高版本：** 先打开一次，然后前往 系统设置 › 隐私与安全性，点击“仍要打开”。
- **Windows：** 出现“Windows 已保护你的电脑”时，点击“更多信息”，再点击“仍要运行”。

## 常见问题

**原件在哪里？**
在菜单中选择“打开原件文件夹”。这个文件夹在 macOS 上位于 `~/Library/Application Support/CliPeg/Originals`，在 Windows 上位于 `%LOCALAPPDATA%\CliPeg\Originals`。在 macOS 上，`~` 指你的个人文件夹，所以它不是磁盘顶层的“资源库”文件夹。把包括 `~` 在内的完整路径粘贴到访达的 前往 › 前往文件夹…。在 Windows 上，把它粘贴到文件资源管理器的地址栏。每个原件 7 天后删除。

**CliPeg 会通过互联网发送任何东西吗？**
你复制的内容和文件绝不会被发送。一切都在你的电脑上完成。“检查更新…”只是在浏览器中打开发布页面。唯一的例外：从 Chrome 这类只复制重新生成的静止图片的浏览器中复制 GIF、WebP 或 JPEG 时，会从该图片的网址获取一次原图，不发送 Cookie。如不需要，请在菜单中关闭“获取网页原图”。

**退出后我的截图设置会怎样？**
在 macOS 上，退出 CliPeg 时会把截图的保存位置恢复原样。

**应用支持哪些语言？**
15 种语言，跟随系统语言。如果你的语言不在其中，就使用英语。除韩语和英语外，CliPeg 新增的文字是机器翻译的，欢迎指正。

## 从源代码构建

macOS 应用用 Swift 编写，Windows 应用是基于 .NET Framework 4.8（WPF）的 C#。构建步骤和测试见 [CONTRIBUTING.md](CONTRIBUTING.md)。

## 致谢

彩带源自 Alejandro Buján 的 [Tendedero](https://github.com/alejandrobujan/tendedero)（MIT）。压缩由 pngquant、oxipng、jpegli、jpegoptim、FFmpeg（x264）、gifsicle、qpdf 和 libwebp 完成。画质用 libjxl 的 ssimulacra2 打分。版本和许可证见 [THIRD_PARTY.md](THIRD_PARTY.md)。

## 许可证

CliPeg 的代码版权归 2026 수박소프트 所有，以 [MIT 许可证](LICENSE) 发布。重新使用时请保留版权声明。CliPeg 的名称、标志和插图不在许可范围内：修改版需要使用自己的名称和标志。随附的程序各自沿用其许可证（[THIRD_PARTY.md](THIRD_PARTY.md)）。

*本 README 由英文版机器翻译而来，欢迎指正。*

<p align="center"><img src="assets/side.png" alt="" width="200"></p>
<p align="center">名字由 Clip（夹、复制）和 Peg（晾衣夹）合成。<br>两个词共用一个 P，所以名字也像文件一样少了一个字母。</p>
<p align="center"><b>截图，挂上，变小</b> <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/clipeg-dark.png"><img src="assets/readme/clipeg.png" alt="CliPeg" width="94" height="38" align="absbottom"></picture></p>
