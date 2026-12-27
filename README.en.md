<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center"><strong>Native comic readers for Windows, iOS and iPadOS</strong><br>Find a title, organize a series and pick up where you left off.</p>
<p align="center"><a href="README.md">简体中文</a> · <b>English</b> · <a href="docs/GUIDE.en.md">Windows guide</a> · <a href="https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/GUIDE.en.md">iOS guide</a></p>

> [!WARNING]
> **18+ · Only adults aged 18 or older may use this software or view its content.**
> This project can access adult material. Anyone under 18 must leave this page and must not download, install or use the software, view the previews or access related content. If your jurisdiction sets a higher minimum age, that minimum applies.

## Choose a version

| Platform | Releases and downloads | Guides |
| --- | --- | --- |
| Windows x64 | [v5.6.2 · Installer and portable ZIP](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [User guide](docs/GUIDE.en.md) · [Build](docs/BUILD.md) |
| iOS and iPadOS | [1.5.0 (6) · Unsigned IPA](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6) | [Overview and screenshots](https://github.com/styxyyc/NHShelf/blob/main/iOS/README.en.md) · [Signing, upgrades and controls](https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/GUIDE.en.md) · [Build](https://github.com/styxyyc/NHShelf/blob/main/iOS/Docs/BUILD.en.md) |

**Requires iOS 27.0 or later, or iPadOS 27.0 or later. The IPA is unsigned. You must re-sign it yourself before sideloading.** Back up your library and save the recovery code separately. To keep your data, update in place with the same bundle identifier and a compatible signing identity.

The native mobile app runs independently and opens an offline demo library on first launch. The Windows phone access feature pairs a browser with your PC. Both apps use Simplified Chinese. The rest of this page covers Windows. See [the iOS quick start](https://github.com/styxyyc/NHShelf/blob/main/iOS/README.en.md) for the mobile app.

## What the software does and where content comes from

**NHShelf is an independent reading and library management tool. The project does not operate nHentai, create, upload, moderate or publish its works, or represent the website or its creators.**

- **Local reading**  Open your own CBZ and image ZIP files. The Windows package contains no works from third-party sites. The app generates the offline demo illustrations locally.
- **Online browsing**  As an unofficial client, NHShelf requests data from nHentai according to user actions and settings. The third-party site provides and manages its catalog, works, covers and comments. This project runs no public comic library or mirror.
- **LAN access**  When explicitly enabled, the user's own PC serves the library to paired devices.

**Disclaimer**  NHShelf is unaffiliated with nHentai. Works and trademarks belong to their respective owners. Screenshots illustrate software features only. Follow applicable laws, site terms and copyright requirements. Access, save or share only material you have the right to use. The software is provided as is, with no guarantee of service availability or data integrity. Back up important files.

The **interface is in Simplified Chinese**. The English guide includes the Chinese labels you'll see on screen.

## Windows x64 downloads

**NHShelf 5.6.2** · [**Download Setup**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe) · [**Download portable ZIP**](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip) · [Source ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip) · [SHA-256 checksums](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt)

[Release notes](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) · [All releases](https://github.com/styxyyc/NHShelf/releases) · [Build from source](docs/BUILD.md)

Both packages include .NET and use the same main library for your Windows account. Setup creates Start menu shortcuts and offers a desktop shortcut. For the portable version, extract the entire ZIP. Before upgrading, back up your library and choose 退出并保存 in the system tray.

## 5.6.2 · Startup and page turns

- Extract the full portable ZIP. Keep the DLLs, icons and licenses with the executable. The runtime loads from the folder without unpacking at launch.
- In single and spread views, local CBZ and image ZIP files preload in the reading direction and keep one page ready for a quick reversal. Adjust 阅读预载页数 in Settings. Online preloading keeps the same delay and concurrency.
- Large images use a decoder suited to the format. Eligible full-size 8-bit RGB PNG and WebP pages decode into the reader bitmap. Other files and failed attempts use the original reader.
- Sea Mist retains real-time refraction. It reuses unchanged pixels near the pointer and combines layout updates during resizing.

## Cover size and themes

Drag the 封面 slider above the catalog or use `Ctrl+wheel` to choose one of five sizes. Click the size name or press `Ctrl+0` to reset. Both the grid and the list resize in place and retain the filter and current book where possible. Aurora now aligns every cover to a uniform grid.

[Compare the five Aurora cover sizes](docs/images/cover-sizes.png)

Run `Demo.cmd` for an isolated sample library. Open 设置 → 主题外观, select a preview and click 查看首页. Each theme controls navigation, card layout, the home page, reader tools and motion. Light, dark and system mode remain available.

经典 keeps the original shelf, 漫刊 arranges covers as comic panels, 夜航 features a cinematic panorama, 海雾 floats glass controls over lake and coastal photography, 极光 pairs stacked recommendations with a uniform cover grid and 墨线 adds a lockable inspector. See the [appearance guide](docs/GUIDE.en.md) and [photo credits](docs/THIRD-PARTY.md).

[![Six native home screens captured in the offline demo](docs/images/themes.png)](docs/images/themes.png)

[View theme settings](docs/images/theme-settings.png) · [Build the local comparison and replay page](docs/BUILD.md#gallery)

<p align="center"><a href="https://github.com/styxyyc/NHShelf/releases/latest"><strong>Public releases</strong></a> · <a href="CHANGELOG.md">Release notes</a> · <a href="docs/BUILD.md">Build from source</a></p>

<details>
<summary>18+ · Real catalog covers and search results (guest mode, grid and list)</summary>

These screenshots come from an isolated NHShelf guest session. The six thumbnails were individually reviewed and come from public nHentai entries tagged <code>non-h</code>. Some titles use the first page as the thumbnail. The screenshots illustrate the interface. Rights to the works remain with their respective owners.

![Four-column guest search with thumbnails, titles, languages and page counts](docs/images/guest-grid.png)

![Guest list view with smaller covers, title information and reading controls](docs/images/guest-list.png)

</details>

<details>
<summary>18+ · Dark theme and reading progress (offline demo)</summary>

![Dark library with a reading progress strip and a grid of generated books](docs/images/dark.png)

</details>

## Get started

1. Use the installer or extract the entire ZIP. Both packages include .NET and work without WebView2.
2. Run **`Demo.cmd`** to try the sample library. It has a separate profile and simulates favorites and downloads locally.
3. Exit the demo and launch **`NHShelf.exe`**. Press `Ctrl+O` to open a file or `Ctrl+K` to search the catalog. If upgrading, exit the old copy from the system tray and back up your library first.

The executable is unsigned. See the [user guide](docs/GUIDE.en.md) for checksum verification.

## What you can do

| Task | How it works |
| --- | --- |
| Preview a title | Hover over a cover to sample three pages. Move across it to choose a section. Middle-click to open a background tab. |
| Read without distractions | Use `M` for single, double or continuous pages, `T` for thumbnails and `F11` for focus mode. |
| Keep local books in place | Index CBZ and image ZIP files at their current paths. Check archives, locate them in Explorer and resume at the saved page. |
| Organize a collection | Follow artists, compare editions, review missing volumes and select books across pages before starting a download. |
| Continue on a phone | Pair a browser on a trusted home network. Share reading progress with the PC or save a separate copy on the device. |

<details>
<summary>18+ · Light theme and page overview (offline demo)</summary>

![Light theme with a grid of sample covers](docs/images/catalog.png)

![Reader with the page overview open on the right](docs/images/overview.png)

</details>

## Storage and connections

- The main profile lives in `%LOCALAPPDATA%\NHShelf`. Snapshots include history and paths. Back up comic files separately. Keep profiles, snapshots and keys out of public issues.
- Guests can browse and read public works. Site favorites and official full-archive downloads need your own API key. Windows DPAPI protects the stored key for the current user. When online, searches and requests for titles and images reach the service.
- Phone access is off by default. Paired devices can interact with the PC library. The connection uses **unencrypted HTTP**. Use a trusted home network only and never forward the port to the internet.

## Development and feedback

Windows x64 · .NET 10 WPF · Windows SQLite · Go / esbuild. Follow the [build guide](docs/BUILD.md), then run `pwsh -File .\Build.ps1` in the repository root.

When [reporting an issue](https://github.com/styxyyc/NHShelf/issues/new/choose), try the demo first. Include the version, steps and expected result. [Privacy and security](SECURITY.md) · [Third-party components](docs/THIRD-PARTY.md)
