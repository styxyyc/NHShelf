<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center"><strong>Windows、iPhone、iPad、Android、HarmonyOS で漫画を整理し、前回の続きから読めます。</strong></p>
<p align="center"><a href="README.md">简体中文</a> · <a href="README.en.md">English</a> · <b>日本語</b></p>
<p align="center"><a href="#os-別ダウンロード">ダウンロード</a> · <a href="COMPATIBILITY.md">機能比較</a> · <a href="PRIVACY.md">プライバシー</a> · <a href="https://github.com/styxyyc/NHShelf/issues/new/choose">問題を報告</a></p>

> **18 歳以上の成人向けです。** オンラインカタログには成人向けコンテンツが含まれる場合があります。18 歳未満の方、またはお住まいの地域で定められた年齢に達していない方は、プレビューの閲覧、ダウンロード、インストール、利用をお控えください。

## OS 別ダウンロード

アプリの表示言語は簡体字中国語です。OS ごとにバージョンが異なります。ガイドは英語です。

| 対応 OS | バージョン | ダウンロード | 操作方法・検証 |
| --- | --- | --- | --- |
| **Windows x64** | [5.6.2](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [インストーラー EXE](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe) · [ポータブル ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip) | [ガイド](docs/GUIDE.en.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt) |
| **iOS / iPadOS 27+** | [1.5.0 (6)](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6-r2) | [未署名 IPA](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/NHshelf-1.5.0-6-unsigned.ipa) | [ガイド](iOS/Docs/GUIDE.en.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/SHA256SUMS.txt) |
| **Android 14+** | [1.3.13](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.3.13) | [APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13.apk) | [ガイド](Android/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13-SHA256SUMS.txt) |
| **HarmonyOS 7 ARM64** | [1.4.0 (10)](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.4.0-10) | [未署名 HAP](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/NHshelf-1.4.0-10-HarmonyOS-release-unsigned.hap) | [ガイド](HarmonyOS/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/SHA256SUMS.txt) |

Windows は通常 EXE を選び、ポータブル版は ZIP をすべて展開します。IPA は再署名、HAP は署名が必要です。HarmonyOS のスマートフォンとタブレットは実機での再検証が必要です。

Windows 配布版はコード署名されていません。インストール前に SHA-256 を確認してください。

<details>
<summary>Android 11～13 と互換版</summary>

| 対応 OS | バージョン | ダウンロード | 操作方法・検証 |
| --- | --- | --- | --- |
| **Android 11–13** | [1.1.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) | [旧テスト版 APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-debug.apk) | [ガイド](Android/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-SHA256SUMS.txt) |

Android 14 以降では通常、上の標準 APK を選びます。旧機能が必要な場合のみ「我的 → 检查更新」から互換版を選んでください。

</details>

[すべてのリリース](https://github.com/styxyyc/NHShelf/releases) · [Windows ソースコード ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip)

[![Windows の新着一覧、iPad の探索画面、iPhone の作品詳細](docs/images/showcase-devices.png)](docs/images/showcase-devices.png)

公開用に一部の表紙、書名、読書の進捗を変更しています。ランキングは画面構成を示すための例です。

## 本棚から読書へ

CBZ や画像 ZIP を開き、表紙から探して前回のページに戻れます。Windows では `M` で表示切替、`T` でページ一覧を開きます。iPhone と iPad ではアプリ切り替え時に読書画面を隠せます。

<p align="center"><a href="docs/images/showcase-discover.jpg">Windows</a> · <a href="docs/images/showcase-sidebar.jpg">iPad</a> · <a href="docs/images/showcase-detail.jpg">iPhone</a> · <a href="docs/Gallery.md">スクリーンショット一覧</a></p>

Windows のオフラインデモは `Demo.cmd` から起動できます。更新前に本棚と原本を保存し、復旧コードは別に保管してください。モバイル版の上書きには同じアプリ ID と互換性のある署名が必要です。

## コンテンツの提供元と利用上の注意

**NHShelf は閲覧とライブラリ管理のための非公式クライアントです。** nHentai の運営、作品の制作、投稿、審査、配信には関与していません。サイトや作者を代表するものではなく、提携関係もありません。

- **ローカル閲覧**　手元の CBZ や画像 ZIP を直接開けます。Windows 配布版に外部サイトの作品は含まれません。デモにはプログラムで生成したサンプル画像を使用しています。
- **オンライン閲覧**　操作や設定に応じて nHentai にデータを要求します。カタログ、作品、表紙、コメントは外部サイトが管理しています。本プロジェクトは公開ライブラリやミラーサイトを運営していません。
- **家庭内ネットワーク**　共有を有効にした場合に限り、ペアリングした端末から PC のライブラリにアクセスできます。

作品と商標の権利は各権利者に帰属します。スクリーンショットは操作説明用です。地域の法令、サイトの規約、著作権を守り、権限のある範囲でのみ閲覧、保存、共有してください。本ソフトウェアは現状のまま提供されます。外部サービスの継続やデータの完全性は保証されません。重要なファイルはバックアップしてください。

## データの保存と通信

- Windows の通常のライブラリは `%LOCALAPPDATA%\NHShelf` にあります。スナップショットには履歴とパスが含まれます。漫画の原本は別途バックアップしてください。データフォルダー、スナップショット、鍵を Issues に投稿しないでください。
- 公開カタログの閲覧と読書にはゲストモードを利用できます。サイトのお気に入りや一括ダウンロードにはご自身の API キーが必要です。保存したキーは現在の Windows ユーザーの DPAPI で保護されます。検索、作品、画像のリクエストはサイトに送信されます。
- 「手机访问」は初期設定では無効です。ペアリングした端末から PC のライブラリを操作できます。**通信には暗号化されていない HTTP を使用します。** 信頼できる家庭内ネットワークでのみ使用し、インターネットにポートを公開しないでください。
- iPhone と iPad ではゲスト、各アカウントのライブラリを別々に保存します。バックアップや復旧コードを公開しないでください。[データとバックアップ（英語）](iOS/Docs/GUIDE.en.md)

## 開発とフィードバック

[貢献ガイド](CONTRIBUTING.md) · [Windows](docs/BUILD.md) · [iOS / iPadOS](iOS/README.en.md) · [Android](Android/README.md#english) · [HarmonyOS](HarmonyOS/README.md#english)

[セキュリティ](SECURITY.md) · [第三者コンポーネント](docs/THIRD-PARTY.md) · [更新履歴](CHANGELOG.md) · [テーマと表紙の比較](docs/BUILD.md#gallery) · [Rust コンポーネントの表記](Native/NOTICE.md)
