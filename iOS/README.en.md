<p align="center"><img src="NHShelf/Resources/Assets.xcassets/PreviewAppIcon.imageset/light.png" width="72" alt="NHshelf"></p>

<h1 align="center">NHshelf for iOS and iPadOS</h1>
<p align="center">Carry your comics with you. Tap the cover for details or the book button to pick up where you left off.</p>
<p align="center"><a href="README.md">简体中文</a> · <b>English</b> · <a href="Docs/GUIDE.en.md">User guide</a> · <a href="Docs/GUIDE.zh-CN.md">使用说明</a> · <a href="https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6">Downloads</a></p>

> [!WARNING]
> **18+ · Adults only.** Online mode may display adult material. Do not view, download, install or use this software if you are under 18 or below a higher local age requirement.

> [!IMPORTANT]
> **Requires iOS 27.0 or later, or iPadOS 27.0 or later.** This is **version 1.5.0, build 6**. The app interface is in Simplified Chinese. The English guide includes the labels you will see on screen.
>
> **The IPA is unsigned. You must re-sign it yourself before sideloading.** It cannot be installed as downloaded. Look for `NHshelf-1.5.0-6-unsigned.ipa` on the [releases page](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6). Read the [installation and upgrade steps](Docs/GUIDE.en.md#install-or-upgrade) first. Back up your library and store the recovery code separately before updating.

## Try it offline

The app opens an offline demo library on first launch. No account is required. Tap the cover of 潮汐来信, preview a different page and close it. Return to Discover (发现) and tap the book button on the right of the same card. You will resume at your previous page. To make a preview page your new reading position, tap 从此页开始阅读.

| Discover · Resume | Explore · Swipe | Me · Find a setting |
|:---:|:---:|:---:|
| ![Continue Reading with a separate book button](Docs/Screens/Discover.png) | ![A single cover with reading and feedback controls](Docs/Screens/Explore.png) | ![Settings search above the demo account and preferences](Docs/Screens/Profile.png) |

These screenshots show the demo library in the simulator. The native app runs independently of the Windows client. Everyday reading does not require a computer.

## Read your own comics

- **Add books.** Open Library → Local (书架 → 本机). Import a CBZ or an image ZIP, or mount a folder or archive for read-only access in place. Organize books by lists, tags, bookmarks and editions.
- **Choose a layout.** Read a single page, a spread or a vertical strip. Adjust reading direction, zoom, margins and panel navigation per book. Jump back after checking another page.
- **Read offline.** Save the whole book or just the pages from here to the end. Check saved ranges and repair missing pages in Downloads. Cloud placeholders need to finish downloading first.
- **Read a translation.** Apple Vision and system translation run on the device. Use 译文对照 to retry missed text, select a region or correct one passage. Language support, downloads and accuracy vary. Image exports keep the original artwork.
- **Protect your library.** Use app lock, private reading, backup checks and a restore preview. Optional device sync exchanges changes in a shared folder through your file provider. The Windows LAN feature uses a separate connection.

## Build from source

Open [NHShelf.xcodeproj](NHShelf.xcodeproj) in Xcode with the iOS 27 SDK. Pick the shared `NHShelf` scheme and a compatible simulator, then press ⌘R. For a physical device, select your team and bundle identifier under Signing & Capabilities. The app uses SwiftUI, UIKit and the system SDK. It ships without third-party translation models.

[Installation and controls](Docs/GUIDE.en.md) · [Build and test](Docs/BUILD.en.md) · [Release details in Chinese](Docs/1.5-阅读与书库.md) · [Report an issue](https://github.com/styxyyc/NHShelf/issues/new/choose)

## Disclaimer

NHshelf is an independent, unofficial reader. It is not affiliated with or endorsed by nHentai. This project does not run the online catalog or produce, host or distribute works from third-party sites. Online data comes from the service you use. Works and trademarks belong to their respective owners. The [demo artwork](Docs/演示画稿.md) was created for this project.

Follow applicable laws, site terms and copyright requirements. Only access, save or share material you have the right to use. The software is provided as is. Third-party service availability, OCR and translation accuracy, signing validity and successful recovery cannot be guaranteed. Protect your credentials and keep backups. The project will never ask for your signing certificate, private key or recovery code.
