<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="App/Branding/mark-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="App/Branding/mark-light.png">
    <img src="App/Branding/mark-light.png" width="76" height="76" alt="NHShelf">
  </picture>
</p>

<h1 align="center">NHShelf</h1>
<p align="center"><strong>Organize comics and pick up where you left off on Windows, iPhone, iPad, Android and HarmonyOS.</strong></p>
<p align="center"><a href="README.md">简体中文</a> · <b>English</b> · <a href="README.ja.md">日本語</a></p>
<p align="center"><a href="#downloads-by-platform">Downloads</a> · <a href="COMPATIBILITY.md">Compare platforms</a> · <a href="PRIVACY.md">Privacy</a> · <a href="https://github.com/styxyyc/NHShelf/issues/new/choose">Report an issue</a></p>

> **18+ · Adults only.** Online catalogs may contain adult material. Do not view previews, download, install or use the app if you are under 18 or below the higher local minimum age.

## Downloads by platform

**[Latest release](https://github.com/styxyyc/NHShelf/releases/latest) · [Browse all releases](https://github.com/styxyyc/NHShelf/releases)**

Platforms ship independently. Select a version to open its release page and choose a file under **Assets**. All apps use Simplified Chinese. [Compatibility matrix](COMPATIBILITY.md) · [JSON](versions.json)

| System | Version | Choose in Assets | Guide |
| --- | --- | --- | --- |
| **Windows x64** | [6.1.2](https://github.com/styxyyc/NHShelf/releases/tag/v6.1.2) | `Setup.exe` / `Windows-x64.zip` | [Guide](docs/Windows6.md) |
| **iOS / iPadOS 27+** | [1.7.0](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.0) | `unsigned.ipa` | [Guide](iOS/Docs/GUIDE.en.md) |
| **Android 14+** | [1.5.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.5.0) | APK without `compat` | [Guide](Android/README.md#english) |
| **HarmonyOS 7 ARM64** | [1.6.0](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.6.0) | `unsigned.hap` | [Guide](HarmonyOS/README.md#english) |

**Find your next read.** All four apps share a recommendation engine that uses favorites and recent interests to mix familiar creators with new themes. When your settings and connection allow, the apps prepare covers, the next results page and upcoming picks as you browse.

Windows 6.1.2 adds transitions from related covers to book details and from previews to the reader. Compared with 6.1.1, returning now takes you back to the current thumbnail when visible. The setup and uninstall wizards have updated icons and colors. Creating a Start menu shortcut is optional. Right-click it to pin it manually.

Windows 6.1.0 lets you save filters as smart shelves and track each edition separately. Sign in to sync your shelf manually over WebDAV from Settings. Back up your comic files separately.

**Continue across devices.** Clearing your progress now resets the furthest page when records merge. Flipping back still preserves it. Update all devices and use a [full exchange](docs/CORE.md) the first time or after missing an update. Pair with Windows only on trusted LANs. Android foreground sync is optional.

Choose the Windows installer or extract the entire portable ZIP. Re-sign the IPA or sign the HAP before installation. HarmonyOS phone and tablet testing is pending.
Windows packages are unsigned. Before installing or re-signing, verify the original file against the matching entry in the file ending in `SHA256SUMS.txt` on the same release page. Skip the Source code archives.

<details>
<summary>Android 11–13 and compatibility builds</summary>

| System | Version | Choose in Assets | Guide |
| --- | --- | --- | --- |
| **Android 11–13** | [1.1.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) | `debug.apk` | [Guide](Android/README.md#english) |

For Android 14+, use the standard APK above. Older 1.3.13 compatibility builds cannot replace 1.5.0 in place.

</details>

[Contributing](CONTRIBUTING.md) · [Good first issues](https://github.com/styxyyc/NHShelf/labels/good%20first%20issue)

[![New arrivals on Windows, Explore on iPad and book details on iPhone](docs/images/showcase-devices.png)](docs/images/showcase-devices.png)

Selected covers, titles and progress indicators have been adapted for display. Chart positions are illustrative.

## From shelf to reader

Open a CBZ or image ZIP, browse by cover and resume at your last page. On Windows, press `M` to switch reading modes and `T` for thumbnails. On iPhone and iPad, hide the reading view in the app switcher.

<p align="center"><a href="docs/images/showcase-discover.jpg">Windows</a> · <a href="docs/images/showcase-sidebar.jpg">iPad</a> · <a href="docs/images/showcase-detail.jpg">iPhone</a> · <a href="docs/Gallery.md">Full gallery</a></p>

| Explore | Book details |
| --- | --- |
| [![Explore](docs/images/showcase-windows-explore.jpg)](docs/images/showcase-windows-explore.jpg) | [![Book details](docs/images/showcase-windows-detail.png)](docs/images/showcase-windows-detail.png) |
| Browse recommendations one at a time in Explore and start reading when a cover catches your eye. | Check the author and tags, then select a preview to start reading from that page. |

*The Windows 6.1.0 Discover and Explore screenshots use sample data. The detail view shows an actual listing.*

Back up your library and original files before upgrading. Keep recovery codes separate and retain the mobile app ID and compatible signing identity.

## What the software does and where content comes from

**NHShelf is an independent reading and library management tool. The project does not operate nHentai, create, upload, moderate or publish its works, or represent the website or its creators.**

- **Local reading**  Open your own CBZ and image ZIP files. The Windows package contains no works from third-party sites.
- **Online browsing**  As an unofficial client, NHShelf requests data from nHentai according to user actions and settings. The third-party site provides and manages its catalog, works, covers and comments. This project runs no public comic library or mirror.
- **LAN access**  When explicitly enabled, the user's own PC serves the library to paired devices.

**Disclaimer**  NHShelf is unaffiliated with nHentai. Works and trademarks belong to their respective owners. Screenshots illustrate software features only. Follow applicable laws, site terms and copyright requirements. Access, save or share only material you have the right to use. The software is provided as is, with no guarantee of service availability or data integrity. Back up important files.

The **interface is in Simplified Chinese**. The English guide includes the Chinese labels you'll see on screen.

## Storage and connections

- The main profile lives in `%LOCALAPPDATA%\NHShelf`. Snapshots include history and paths. Back up comic files separately. Keep profiles, snapshots and keys out of public issues.
- Guests can browse and read public works. Site favorites and official full-archive downloads need your own API key. Windows DPAPI protects the stored key for the current user. When online, searches and requests for titles and images reach the service.
- Phone access is off by default. Paired devices can interact with the PC library. The connection uses **unencrypted HTTP**. Use a trusted home network only and never forward the port to the internet.

On iPhone and iPad, the guest and account libraries are separate. Keep backups and recovery codes private. [Mobile guide](iOS/Docs/GUIDE.en.md)

## Development and feedback

[Contributing](CONTRIBUTING.md) · [Windows](docs/BUILD.md) · [iOS / iPadOS](iOS/README.en.md) · [Android](Android/README.md#english) · [HarmonyOS](HarmonyOS/README.md#english)

[Security](SECURITY.md) · [Third-party notices](docs/THIRD-PARTY.md) · [CHANGELOG](CHANGELOG.md) · [Windows themes](docs/BUILD.md#gallery) · [Rust notices](Native/NOTICE.md)

Original code is licensed under [Apache-2.0](LICENSE). See [third-party terms](docs/THIRD-PARTY.md) for bundled dependencies and assets.
