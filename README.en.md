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

Each platform has its own version numbers. Select a version for release notes. All apps use Simplified Chinese.

| System | Version | Download | Help & verification |
| --- | --- | --- | --- |
| **Windows x64** | [5.6.2](https://github.com/styxyyc/NHShelf/releases/tag/v5.6.2) | [Setup EXE](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64-Setup.exe) · [Portable ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-LAN-Windows-x64.zip) | [Guide](docs/GUIDE.en.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/SHA256SUMS.txt) |
| **iOS / iPadOS 27+** | [1.5.0 (6)](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.5.0-6-r2) | [Unsigned IPA](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/NHshelf-1.5.0-6-unsigned.ipa) | [Guide](iOS/Docs/GUIDE.en.md) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/ios-v1.5.0-6-r2/SHA256SUMS.txt) |
| **Android 14+** | [1.3.13](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.3.13) | [APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13.apk) | [Guide](Android/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.3.13/NHShelf-Android-1.3.13-SHA256SUMS.txt) |
| **HarmonyOS 7 ARM64** | [1.4.0 (10)](https://github.com/styxyyc/NHShelf/releases/tag/harmonyos-v1.4.0-10) | [Unsigned HAP](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/NHshelf-1.4.0-10-HarmonyOS-release-unsigned.hap) | [Guide](HarmonyOS/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/harmonyos-v1.4.0-10/SHA256SUMS.txt) |

Choose the Windows installer or extract the entire portable ZIP. Re-sign the IPA or sign the HAP before installation. HarmonyOS phone and tablet testing is pending.

Windows packages are not code-signed. Check SHA-256 before installation.

<details>
<summary>Android 11–13 and compatibility builds</summary>

| System | Version | Download | Help & verification |
| --- | --- | --- | --- |
| **Android 11–13** | [1.1.0](https://github.com/styxyyc/NHShelf/releases/tag/android-v1.1.0) | [Older debug APK](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-debug.apk) | [Guide](Android/README.md#english) · [SHA-256](https://github.com/styxyyc/NHShelf/releases/download/android-v1.1.0/NHShelf-Android-1.1.0-SHA256SUMS.txt) |

For Android 14+, use the standard APK above. Choose a compatibility build under 我的 → 检查更新 only to retain older features.

</details>

[All releases](https://github.com/styxyyc/NHShelf/releases) · [Windows source ZIP](https://github.com/styxyyc/NHShelf/releases/download/v5.6.2/NHShelf-5.6.2-Source.zip)

[![New arrivals on Windows, Explore on iPad and book details on iPhone](docs/images/showcase-devices.png)](docs/images/showcase-devices.png)

Selected covers, titles and progress indicators have been adapted for display. Chart positions are illustrative.

## From shelf to reader

Open a CBZ or image ZIP, browse by cover and resume at your last page. On Windows, press `M` to switch reading modes and `T` for thumbnails. On iPhone and iPad, hide the reading view in the app switcher.

<p align="center"><a href="docs/images/showcase-discover.jpg">Windows</a> · <a href="docs/images/showcase-sidebar.jpg">iPad</a> · <a href="docs/images/showcase-detail.jpg">iPhone</a> · <a href="docs/Gallery.md">Full gallery</a></p>

Try the offline Windows library with `Demo.cmd`. Back up your library and original files before upgrading. Keep recovery codes separate and retain the mobile app ID and compatible signing identity.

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

On iPhone and iPad, the guest and account libraries are separate. Keep backups and recovery codes private. [Mobile guide](iOS/Docs/GUIDE.en.md)

## Development and feedback

[Contributing](CONTRIBUTING.md) · [Windows](docs/BUILD.md) · [iOS / iPadOS](iOS/README.en.md) · [Android](Android/README.md#english) · [HarmonyOS](HarmonyOS/README.md#english)

[Security](SECURITY.md) · [Third-party notices](docs/THIRD-PARTY.md) · [CHANGELOG](CHANGELOG.md) · [Windows themes](docs/BUILD.md#gallery) · [Rust notices](Native/NOTICE.md)
