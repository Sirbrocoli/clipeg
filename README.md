<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.png"><img src="assets/logo.png" alt="CliPeg" width="520"></picture></p>

<p align="center">Hang your screenshots and copies on a garland, and they get lighter on their own, with their quality intact.</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="Download for macOS" src="assets/readme/en/mac.png" width="273" height="64"></a>
  &nbsp;
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/windows-dark.png"><img alt="Download for Windows" src="assets/readme/en/windows.png" width="273" height="64"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="latest" src="https://img.shields.io/github/v/release/Sirbrocoli/clipeg?label=latest&labelColor=F5F3EF&color=F5F3EF&cacheSeconds=3600"></a>
  <a href="https://github.com/Sirbrocoli/clipeg"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Sirbrocoli/clipeg?label=stars&labelColor=F5F3EF&color=F5F3EF"></a>
  <img alt="macOS 14 or later" src="https://img.shields.io/badge/macOS-14%2B-F5F3EF?labelColor=F5F3EF">
  <img alt="Windows 10 and 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-F5F3EF?labelColor=F5F3EF">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-F5F3EF?labelColor=F5F3EF"></a>
</p>

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/demo-dark.gif"><img src="assets/readme/en/demo-light.gif" alt="A screenshot hangs on the garland and shows it got 81% smaller" width="800"></picture></p>

<p align="center"><b>English</b> · <a href="README.ko.md">한국어</a> · <a href="README.ja.md">日本語</a> · <a href="README.zh-Hans.md">简体中文</a> · <a href="README.es.md">Español</a> · <a href="README.fr.md">Français</a> · <a href="README.it.md">Italiano</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.vi.md">Tiếng Việt</a> · <a href="README.hi.md">हिन्दी</a> · <a href="README.el.md">Ελληνικά</a> · <a href="README.az.md">Azərbaycanca</a> · <a href="README.gl.md">Galego</a></p>

CliPeg is a clipboard manager and a file compressor in one app. Take a screenshot or copy an image and it hangs on a garland at the top of the screen, and the moment it hangs, the file gets smaller with its quality intact. No button to press, no compression site to look for: a badge such as "−81%" appears in the corner of the picture right away. It lives in the menu bar on macOS and in the tray on Windows.

## Just hang it, and it gets lighter

A clipboard app keeps what you copy, and a compressor shrinks the files you pick. CliPeg joins the two into one step, so a file is already smaller before you think of compressing it.

- **No second app.** Snapping, hanging and shrinking happen in one go. There is no file to dig out of the Desktop and drop into a compressor.
- **Nothing to choose.** Leave the default strength, Normal, as it is and CliPeg does the rest. In our comparison tests, screenshots got 57% smaller and screen recordings 90%.
- **You see what it saved.** Each picture shows in its corner how much smaller it got, and a batch of files ends with a total such as "−81% · 12 files, 48 MB → 9 MB".
- **Light by the time you send it.** A copied image goes back to the clipboard already compressed, so it is light the moment you paste it into a chat or an email.

## Using it

1. Take a screenshot as you always do.
2. The garland drops from the top of the screen with it, and the corner shows how much smaller it got.
3. Click the picture to copy it, or drag it into another app. Drag it along the garland to change the order.

| | macOS | Windows |
|---|---|---|
| Take a screenshot | Shift+Command+4 (or 3, 5) | Win+Shift+S or Print Screen |
| Bring the garland down or up | Shift+Command+2 | Win+Shift+W |
| Choose a card without the mouse | Hold Shift+Command, press 1 or 2 to move, let go to copy | Hold Win+Shift, press Q or W to move, let go to copy |

## What else it does

- **Screen recordings hang too.** While a recording is being compressed, a ring fills up and shows how far along it is.
- **Text, links and files can hang as well.** Turn on "Hang what you copy" and copied text becomes a note, a link hangs with its site, and files copied in Finder or File Explorer hang where they are. Passwords copied from a password manager are never saved.
- **It compresses files you already have.** Pick images, screen recordings, GIFs or PDFs, or a whole folder.
  - macOS: right-click in Finder › Services at the bottom of the menu › "Compress with CliPeg". You can also drop them on the CliPeg icon in the menu bar.
  - Windows: right-click in File Explorer › "Compress with CliPeg" (on Windows 11, under "Show more options"). It is also in the "Send to" menu.
- **It finds words.** Type in the garland's search and it also finds screenshots by the text they showed. Text is recognised on your computer only.
- **It watches other folders too.** Pick a folder, and new images saved there hang on the garland.
- **Originals are kept for 7 days.** If you don't like the result, right-click the picture and choose "Restore original". After a batch, "Restore the n just compressed" in the menu puts them all back.

Right-click a picture for "Compress more strongly", "Half the width and height", "Convert to WebP" and "Stop compressing". Compressing more strongly, halving and converting start again from the kept original, so quality is never lost twice. In the menu you pick the strength, pause compressing, the size of the garland, and the appearance (same as System Settings, light, dark, or light by day and dark at night).

## Quality intact, files lighter

The default strength, Normal, aims for no difference at normal size. You have to zoom in on both side by side to find one.

| Strength | Screenshot PNG | Photo JPEG | Screen recording |
|---|---|---|---|
| Light | same pixels | same pixels | same quality, rewrapped as MP4 |
| **Normal (default)** | −57% | −34% | −90% |
| Strong | −68% | −79% | −94% |

After compressing, every file is scored against its original, and any file that falls below the mark is compressed losslessly instead.

<details>
<summary>How we measured, and files left alone</summary>

- The numbers come from our own comparison tests. Images are scored with SSIMULACRA2, out of 100: 90 or more looks the same even zoomed in, about 85 is barely visible zoomed in, and about 80 is visible zoomed in. Video is scored with VMAF, where 95 or more is hard to tell apart.
- Normal scores 90 for screenshots, 86.5 for photos and VMAF 96.5 for screen recordings. Strong scores 81.5, 79.4 and 95.4. Files that fall below 80 on Normal or 70 on Strong are compressed losslessly only.
- CliPeg marks the files it compresses and never compresses them again.
- It leaves alone animated PNG, JPEG with HDR data, signed PDF, locked files, and files inside packages such as apps and photo libraries.
- HEIC, the iPhone photo format, becomes JPEG, which opens almost anywhere. Screen recordings (MOV) become MP4 (H.264). A HEIC photo can get a little larger as JPEG, because the quality is kept.
- GPS location and device details are removed. The capture date and colour profile stay.

</details>

## Install

The buttons above open the latest release. Check the version number there, then pick the file.

- **macOS:** open the `.dmg` and drag CliPeg to Applications. Needs an Apple silicon Mac with macOS 14 or later.
- **Windows:** run the `.exe`, and that's it. There is no installer: CliPeg settles into `%LOCALAPPDATA%\CliPeg` on its own and puts an icon in the tray. Runs on Windows 10 and 11.

CliPeg is not signed with a paid developer certificate, so the system stops it the first time.

- **macOS 14:** right-click CliPeg in Applications and choose Open.
- **macOS 15 and later:** open it once, then go to System Settings › Privacy & Security and click Open Anyway.
- **Windows:** when "Windows protected your PC" appears, click More info, then Run anyway.

## FAQ

**Where are the originals?**
Choose "Open originals folder" in the menu. The folder is on macOS in `~/Library/Application Support/CliPeg/Originals`, on Windows in `%LOCALAPPDATA%\CliPeg\Originals`. On macOS, `~` means your home folder, so it is not the Library folder at the top of the disk. Paste the whole path, `~` included, into Go › Go to Folder… in Finder. On Windows, paste it into the address bar of File Explorer. Each one is deleted after 7 days.

**Does CliPeg send anything over the internet?**
Your copies and files are never sent. Everything happens on your computer. "Check for Updates…" only opens the Releases page in your browser. The one exception: when you copy a GIF, WebP or JPEG from a browser that copies only a still picture made anew, such as Chrome, the original is fetched once from its web address, without cookies. Turn off "Fetch web pictures" in the menu to stop this.

**What happens to my screenshot settings when I quit?**
On macOS, CliPeg puts the screenshot location back the way it was when you quit it.

**Which languages does the app have?**
15 languages, following your system's language. English is used when yours is not among them. Outside Korean and English, the text CliPeg added was machine translated, and corrections are welcome.

## Build from source

The macOS app is Swift, and the Windows app is C# on .NET Framework 4.8 (WPF). Build steps and tests are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Credits

The garland started from [Tendedero](https://github.com/alejandrobujan/tendedero) by Alejandro Buján (MIT). Compression is done by pngquant, oxipng, jpegli, jpegoptim, FFmpeg (x264), gifsicle, qpdf and libwebp. Quality is scored with ssimulacra2 from libjxl. Versions and licenses are in [THIRD_PARTY.md](THIRD_PARTY.md).

## License

CliPeg's code is copyright 2026 수박소프트 and released under the [MIT license](LICENSE). If you reuse it, keep the copyright notice. The CliPeg name, the logo and the artwork are not covered: modified versions need their own name and logo. The programs bundled with it keep their own licenses ([THIRD_PARTY.md](THIRD_PARTY.md)).

<p align="center"><img src="assets/side.png" alt="" width="200"></p>
<p align="center">The name joins Clip and Peg (a clothespin).<br>They share one P, so the name is a letter shorter, like the files.</p>
<p align="center"><b>Snap, hang, shrink</b> <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/clipeg-dark.png"><img src="assets/readme/clipeg.png" alt="CliPeg" width="94" height="38" align="absbottom"></picture></p>
