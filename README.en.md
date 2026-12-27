<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center">Open CBZ and image ZIP files, organize your comics and pick up where you left off on Windows, iPhone and iPad.</p>
<p align="center"><a href="README.md">简体中文</a> · <b>English</b> · <a href="docs/GUIDE.en.md">Windows guide</a> · <a href="iOS/Docs/GUIDE.en.md">iOS guide</a></p>

> **18+ · Adults only.** Online catalogs may contain adult material. Do not view previews, download, install or use the app if you are under 18 or below the higher local minimum age.

<p align="center"><strong>Download · <a href="https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2">Windows x64</a> · <a href="https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe?download=1">Installer</a> · <a href="https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip?download=1">Portable ZIP</a> · <a href="https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6">iOS / iPadOS 27+</a></strong><br>Re-sign the unsigned IPA before sideloading.</p>

[![Windows 5.6.2 showing twelve selected titles at standard cover size](docs/images/guest-selected-grid.png)](docs/images/guest-selected-grid.png)

<p align="center"><a href="docs/images/guest-selected-grid.png">Windows</a>　·　<a href="docs/images/guest-ipad.webp">iPad</a>　·　<a href="docs/images/guest-detail.webp">iPhone</a>　·　<a href="docs/Gallery.md">Gallery</a></p>

These twelve titles use cached thumbnails from nHentai.net. Some show the first page as the cover. [Compare Windows, iPad and iPhone](docs/images/guest-devices.webp).

## Scan the covers, then compare editions

Press `Ctrl+K` on Windows to search, select titles, then open 已选清单 (Selected). Switch from the cover grid to a list for language, page count and a reading shortcut. Middle-click to open a title in a new tab without losing your results.

![Windows selection in list view with reading shortcuts](docs/images/guest-selected-list.png)

## One search on two screens

Switch to the online library under 我的 on iPhone or iPad and browse as a guest. Tap a cover for details or hold it for more actions. Each device runs its own search without a PC.

<p align="center"><img src="docs/images/guest-ipad.webp" width="54%" alt="Guest results on iPad">　<img src="docs/images/guest-phone.webp" width="35%" alt="Guest results on iPhone"></p>

## Preview before you read

Open METAL SHOT TRY 4 to check the language and page count. Tap 展开全部 to browse the thumbnails or 阅读 to open the reader.

<p align="center"><img src="docs/images/guest-detail.webp" width="290" alt="METAL SHOT TRY 4 with its reading button and preview strip"></p>

### Pages and bookmarks

Press `T` for the page overview on Windows or `M` to switch between single pages, spreads and continuous scrolling. Hold `Ctrl` and scroll to resize covers. Press `Ctrl+0` to reset.

On iPhone and iPad, tap the page number to jump and hold a thumbnail to bookmark it. In 书架 → 本机, import your own CBZ or image ZIP files or mount a folder read-only.

## Choose a version

| Platform | Releases and downloads | Guides |
| --- | --- | --- |
| Windows x64 | [v5.6.2 · Installer and portable ZIP](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [User guide](docs/GUIDE.en.md) · [Build](docs/BUILD.md) |
| iOS and iPadOS | [1.5.0 (6) · Unsigned IPA](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6) | [Overview and screenshots](iOS/README.en.md) · [Signing, upgrades and controls](iOS/Docs/GUIDE.en.md) · [Build](iOS/Docs/BUILD.en.md) |

Both apps use Simplified Chinese. The native app requires iOS or iPadOS 27.0 or later and starts with its own offline demo. Windows phone access uses a paired browser. Re-sign unsigned IPAs before sideloading. Back up your library and save the recovery code separately. Keep the bundle ID and a compatible signing identity when updating.

**iPhone / iPad** · [1.5.0 (6) · Unsigned IPA](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6/NHshelf-1.5.0-6-unsigned.ipa) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6/SHA256SUMS.txt)

## Windows x64 downloads

**NHShelf 5.6.2** · [**Download Setup**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe?download=1) · [**Download portable ZIP**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip?download=1) · [Source ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip?download=1) · [SHA-256 checksums](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt?download=1)

[Release notes](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) · [All releases](https://github.com/styxyyc/NHShelf/releases) · [Build from source](docs/BUILD.md)

Both packages include .NET and use the same main library for your Windows account. Setup creates Start menu shortcuts and offers a desktop shortcut. For the portable version, extract the entire ZIP. Before upgrading, back up your library and choose 退出并保存 in the system tray.

## Get started on Windows

1. Use the installer or extract the entire ZIP. Both packages include .NET and work without WebView2.
2. Run **`Demo.cmd`** to try the sample library. It has a separate profile and simulates favorites and downloads locally.
3. Exit the demo and launch **`NHShelf.exe`**. Press `Ctrl+O` to open a file or `Ctrl+K` to search the catalog. If upgrading, exit the old copy from the system tray and back up your library first.

The executable is unsigned. See the [user guide](docs/GUIDE.en.md) for checksum verification.

## Startup and page turns in Windows 5.6.2

- Extract the full portable ZIP. Keep the DLLs, icons and licenses with the executable. The runtime loads from the folder without unpacking at launch.
- In single and spread views, local CBZ and image ZIP files preload in the reading direction and keep one page ready for a quick reversal. Adjust 阅读预载页数 in Settings. Online preloading keeps the same delay and concurrency.
- Large images use a decoder suited to the format. Eligible full-size 8-bit RGB PNG and WebP pages decode into the reader bitmap. Other files and failed attempts use the original reader.
- Sea Mist retains real-time refraction. It reuses unchanged pixels near the pointer and combines layout updates during resizing.

## Windows shortcuts

| Task | How it works |
| --- | --- |
| Preview a title | Hover over a cover to sample three pages. Move across it to choose a section. Middle-click to open a background tab. |
| Read without distractions | Use `M` for single, double or continuous pages, `T` for thumbnails and `F11` for focus mode. |
| Keep local books in place | Index CBZ and image ZIP files at their current paths. Check archives, locate them in Explorer and resume at the saved page. |
| Organize a collection | Follow artists, compare editions, review missing volumes and select books across pages before starting a download. |
| Continue on a phone | Pair a browser on a trusted home network. Share reading progress with the PC or save a separate copy on the device. |

## What the software does and where content comes from

**NHShelf is an independent reading and library management tool. The project does not operate nHentai, create, upload, moderate or publish its works, or represent the website or its creators.**

- **Local reading**  Open your own CBZ and image ZIP files. The Windows package contains no works from third-party sites. The app generates the offline demo illustrations locally.
- **Online browsing**  As an unofficial client, NHShelf requests data from nHentai according to user actions and settings. The third-party site provides and manages its catalog, works, covers and comments. This project runs no public comic library or mirror.
- **LAN access**  When explicitly enabled, the user's own PC serves the library to paired devices.

**Disclaimer**  NHShelf is unaffiliated with nHentai. Works and trademarks belong to their respective owners. Screenshots illustrate software features only. Follow applicable laws, site terms and copyright requirements. Access, save or share only material you have the right to use. The software is provided as is, with no guarantee of service availability or data integrity. Back up important files.

The **interface is in Simplified Chinese**. The English guide includes the Chinese labels you'll see on screen.

## Storage and connections

- The main profile lives in `%LOCALAPPDATA%\NHShelf`. Snapshots include history and paths. Back up comic files separately. Keep profiles, snapshots and keys out of public issues.
- Guests can browse and read public works. Site favorites and official full-archive downloads need your own API key. Windows DPAPI protects the stored key for the current user. When online, searches and requests for titles and images reach the service.
- Phone access is off by default. Paired devices can interact with the PC library. The connection uses **unencrypted HTTP**. Use a trusted home network only and never forward the port to the internet.

On iPhone and iPad, the demo, guest and account libraries are separate. Keep backups and recovery codes private. [Mobile guide](iOS/Docs/GUIDE.en.md)

## Development and feedback

Windows x64 · .NET 10 WPF · Windows SQLite · Rust · Go / esbuild. Follow the [build guide](docs/BUILD.md), then run `pwsh -File .\Build.ps1` in the repository root.

When [reporting an issue](https://github.com/styxyyc/NHShelf/issues/new/choose), try the demo first. Include the version, steps and expected result. [Privacy and security](SECURITY.md) · [Third-party components](docs/THIRD-PARTY.md)

The mobile app uses SwiftUI, UIKit and Apple SDKs. [Xcode project](iOS/NHShelf.xcodeproj) · [Mobile changes (Chinese)](iOS/Docs/1.5-阅读与书库.md)

[CHANGELOG](CHANGELOG.md) · [Windows themes](docs/BUILD.md#gallery) · [Rust notices](Native/NOTICE.md)
