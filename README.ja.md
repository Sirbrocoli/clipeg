<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.png"><img src="assets/logo.png" alt="CliPeg" width="520"></picture></p>

<p align="center">スクリーンショットやコピーしたものをガーランドに吊るすと、画質はそのままに、ひとりでに軽くなります。</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="macOS 版をダウンロード" src="assets/readme/en/mac.png" width="273" height="64"></a>
  &nbsp;
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/windows-dark.png"><img alt="Windows 版をダウンロード" src="assets/readme/en/windows.png" width="273" height="64"></picture></a>
</p>

<p align="center">
  <a href="https://github.com/Sirbrocoli/clipeg/releases/latest"><img alt="latest" src="https://img.shields.io/github/v/release/Sirbrocoli/clipeg?label=latest&labelColor=F5F3EF&color=F5F3EF&cacheSeconds=3600"></a>
  <a href="https://github.com/Sirbrocoli/clipeg"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Sirbrocoli/clipeg?label=stars&labelColor=F5F3EF&color=F5F3EF"></a>
  <img alt="macOS 14 以降" src="https://img.shields.io/badge/macOS-14%2B-F5F3EF?labelColor=F5F3EF">
  <img alt="Windows 10・11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-F5F3EF?labelColor=F5F3EF">
  <a href="LICENSE"><img alt="MIT ライセンス" src="https://img.shields.io/badge/license-MIT-F5F3EF?labelColor=F5F3EF"></a>
</p>

<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/en/demo-dark.gif"><img src="assets/readme/en/demo-light.gif" alt="スクリーンショットがガーランドに吊るされ、81% 小さくなったことが表示されます" width="800"></picture></p>

<p align="center"><a href="README.md">English</a> · <a href="README.ko.md">한국어</a> · <b>日本語</b> · <a href="README.zh-Hans.md">简体中文</a> · <a href="README.es.md">Español</a> · <a href="README.fr.md">Français</a> · <a href="README.it.md">Italiano</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.vi.md">Tiếng Việt</a> · <a href="README.hi.md">हिन्दी</a> · <a href="README.el.md">Ελληνικά</a> · <a href="README.az.md">Azərbaycanca</a> · <a href="README.gl.md">Galego</a></p>

CliPeg は、クリップボード管理とファイル圧縮をひとつにしたアプリです。スクリーンショットを撮るか画像をコピーすると、画面上部のガーランドに吊るされ、吊るされた瞬間に画質を保ったままファイルが小さくなります。押すボタンも、探す圧縮サイトもありません。画像の隅にはすぐに「−81%」のようなバッジが表示されます。macOS ではメニューバー、Windows ではタスクトレイに常駐します。

## 吊るすだけで軽くなる

クリップボードアプリはコピーしたものを残し、圧縮ツールは選んだファイルを小さくします。CliPeg はこのふたつをひとつの流れにまとめたので、圧縮しようと思う前にファイルはもう小さくなっています。

- **別のアプリはいりません。** 撮る、吊るす、小さくするが一度に済みます。デスクトップからファイルを探して圧縮ツールに入れる手間はありません。
- **選ぶものはありません。** 既定の強さ「標準」のままにしておけば、あとは CliPeg がやります。自社の比較テストでは、スクリーンショットが 57%、画面収録が 90% 小さくなりました。
- **どれだけ減ったかが見えます。** 画像の隅にどれだけ小さくなったかが表示され、まとめて圧縮したときは最後に「−81% · 12個、48 MB → 9 MB」のような合計が出ます。
- **送るときにはもう軽くなっています。** コピーした画像は圧縮済みでクリップボードに戻るので、チャットやメールに貼り付けた時点で軽くなっています。

## 使い方

1. いつもどおりスクリーンショットを撮ります。
2. 画面上部からガーランドが下りてきて吊るされ、隅にどれだけ小さくなったかが表示されます。
3. 画像をクリックするとコピーされ、ほかのアプリへドラッグすることもできます。ガーランドの上でドラッグすると順番を入れ替えられます。

| | macOS | Windows |
|---|---|---|
| スクリーンショットを撮る | Shift+Command+4（または 3、5） | Win+Shift+S または Print Screen |
| ガーランドを下ろす・上げる | Shift+Command+2 | Win+Shift+W |
| マウスを使わずにカードを選ぶ | Shift+Command を押したまま 1 または 2 で移動し、離すとコピー | Win+Shift を押したまま Q または W で移動し、離すとコピー |

## ほかにできること

- **画面収録も吊るされます。** 圧縮中は輪が満ちていき、どこまで進んだかがわかります。
- **テキスト、リンク、ファイルも吊るせます。** 「コピーしたものを吊るす」をオンにすると、コピーしたテキストはメモに、リンクはサイトとともに吊るされ、Finder やエクスプローラーでコピーしたファイルはそのままの場所で吊るされます。パスワード管理アプリからコピーしたパスワードは保存されません。
- **手持ちのファイルも圧縮できます。** 画像、画面収録、GIF、PDF、またはフォルダごと選びます。
  - macOS: Finder で右クリック › メニュー下部の「サービス」›「CliPegで圧縮」。メニューバーの CliPeg アイコンにドロップしても圧縮できます。
  - Windows: エクスプローラーで右クリック ›「CliPegで圧縮」（Windows 11 では「その他のオプションを確認」の中）。「送る」メニューにもあります。
- **文字で探せます。** ガーランドの検索に入力すると、スクリーンショットに写っていた文字からも見つかります。文字の読み取りはお使いのコンピュータの中だけで行われます。
- **ほかのフォルダも見守ります。** フォルダを選ぶと、そこに保存された新しい画像がガーランドに吊るされます。
- **元のファイルは 7 日間保管されます。** 結果が気に入らなければ、画像を右クリックして「元に戻す」を選びます。まとめて圧縮した後は、メニューの「圧縮した12個を元に戻す」のような項目ですべて戻せます。

画像を右クリックすると「さらに強く圧縮」「縦横を半分に」「WebPに変換」「圧縮を停止」が選べます。さらに強く圧縮、半分にする、変換するの三つは保管してある元のファイルからやり直すので、画質が二重に落ちることはありません。メニューでは、強さ、圧縮の一時停止、ガーランドの大きさ、外観モード（システム設定に合わせる、ライト、ダーク、昼はライトで夜はダーク）を選べます。

## 画質はそのまま、ファイルは軽く

既定の強さ「標準」は、ふつうの大きさで見て違いがないことを目指しています。違いを見つけるには、両方を並べて拡大する必要があります。

| 強さ | スクリーンショット PNG | 写真 JPEG | 画面収録 |
|---|---|---|---|
| 軽め | ピクセルは同じ | ピクセルは同じ | 画質は同じまま MP4 に詰め直し |
| **標準（既定）** | −57% | −34% | −90% |
| 強め | −68% | −79% | −94% |

圧縮のあと、すべてのファイルを元のファイルと比べて採点し、基準を下回ったファイルは代わりに可逆圧縮します。

<details>
<summary>測り方と、手を付けないファイル</summary>

- 数値は自社の比較テストで測定しました。画像は SSIMULACRA2 で 100 点満点で採点します。90 点以上は拡大してもほぼ同じ、85 点前後は拡大するとかろうじて見え、80 点前後は拡大すると見えます。動画は VMAF で採点し、95 点以上なら見分けるのは困難です。
- 標準はスクリーンショット 90 点、写真 86.5 点、画面収録 VMAF 96.5 です。強めは 81.5、79.4、95.4 です。標準で 80 点、強めで 70 点を下回るファイルは可逆圧縮のみ行います。
- CliPeg は圧縮したファイルに印を付け、二度と圧縮しません。
- アニメーション PNG、HDR データを含む JPEG、署名付き PDF、ロックされたファイル、アプリや写真ライブラリなどのパッケージ内のファイルには手を付けません。
- iPhone の写真形式 HEIC は、ほとんどどこでも開ける JPEG になります。画面収録（MOV）は MP4（H.264）になります。HEIC の写真は画質を保つため、JPEG にすると少し大きくなることがあります。
- GPS の位置情報と機器の情報は取り除きます。撮影日時とカラープロファイルは残ります。

</details>

## インストール

上のボタンを押すと最新のリリースが開きます。そこでバージョン番号を確かめてから、ファイルを選んでください。

- **macOS:** `.dmg` を開き、CliPeg を「アプリケーション」へドラッグします。macOS 14 以降の Apple シリコン搭載 Mac が必要です。
- **Windows:** `.exe` を実行するだけです。インストーラーはありません。CliPeg は自分で `%LOCALAPPDATA%\CliPeg` に収まり、タスクトレイにアイコンを置きます。Windows 10 と 11 で動きます。

CliPeg は有料の開発者証明書で署名していないため、初回はシステムが起動を止めます。

- **macOS 14:** 「アプリケーション」の CliPeg を右クリックし、「開く」を選びます。
- **macOS 15 以降:** 一度開いてから、システム設定 › プライバシーとセキュリティ で「このまま開く」をクリックします。
- **Windows:** 「Windows によって PC が保護されました」と出たら、「詳細情報」をクリックし、「実行」をクリックします。

## よくある質問

**元のファイルはどこにありますか？**
メニューの「元のファイルのフォルダを開く」を選びます。フォルダの場所は、macOS では `~/Library/Application Support/CliPeg/Originals`、Windows では `%LOCALAPPDATA%\CliPeg\Originals` です。macOS の `~` はホームフォルダのことなので、ディスクのいちばん上にある「ライブラリ」とは別の場所です。`~` も含めたパス全体を、Finder の 移動 › フォルダへ移動… に貼り付けてください。Windows ではエクスプローラーのアドレスバーに貼り付けます。どれも 7 日後に削除されます。

**CliPeg はインターネットに何か送りますか？**
コピーした内容やファイルが送信されることはありません。すべてお使いのコンピュータの中で行われます。「アップデートを確認…」はブラウザでリリースのページを開くだけです。例外は次の場合だけです。Chrome のように、作り直した静止画しかコピーしないブラウザで GIF・WebP・JPEG をコピーすると、その Web アドレスから元のファイルを一度だけ取得します。Cookie は送信しません。取得しないようにするには、メニューの「Web の画像の元ファイルを取得」をオフにしてください。

**終了するとスクリーンショットの設定はどうなりますか？**
macOS では、CliPeg を終了するとスクリーンショットの保存場所を元に戻します。

**アプリはどの言語に対応していますか？**
15 の言語に対応し、システムの言語に合わせます。お使いの言語がない場合は英語になります。韓国語と英語以外では、CliPeg が加えた文言は機械翻訳です。修正を歓迎します。

## ソースからビルド

macOS アプリは Swift、Windows アプリは .NET Framework 4.8（WPF）上の C# です。ビルド手順とテストは [CONTRIBUTING.md](CONTRIBUTING.md) にあります。

## クレジット

ガーランドは Alejandro Buján さんの [Tendedero](https://github.com/alejandrobujan/tendedero)（MIT）から始まりました。圧縮は pngquant、oxipng、jpegli、jpegoptim、FFmpeg（x264）、gifsicle、qpdf、libwebp が行います。画質の採点には libjxl の ssimulacra2 を使います。バージョンとライセンスは [THIRD_PARTY.md](THIRD_PARTY.md) にあります。

## ライセンス

CliPeg のコードの著作権は 2026 수박소프트 にあり、[MIT ライセンス](LICENSE) で公開しています。再利用するときは著作権表示を残してください。CliPeg の名前、ロゴ、イラストは対象外です。改変版には独自の名前とロゴが必要です。同梱のプログラムはそれぞれのライセンスに従います（[THIRD_PARTY.md](THIRD_PARTY.md)）。

*この README は英語版を機械翻訳したものです。修正を歓迎します。*

<p align="center"><img src="assets/side.png" alt="" width="200"></p>
<p align="center">名前は Clip（クリップ）と Peg（洗濯ばさみ）を合わせたものです。<br>ふたつの語に共通する P をひとつにして、ファイルと同じように名前も一文字軽くしました。</p>
<p align="center"><b>撮って、吊るして、軽く</b> <picture><source media="(prefers-color-scheme: dark)" srcset="assets/readme/clipeg-dark.png"><img src="assets/readme/clipeg.png" alt="CliPeg" width="94" height="38" align="absbottom"></picture></p>
