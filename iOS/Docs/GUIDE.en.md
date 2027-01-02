# NHshelf 1.7.1 · User guide

[Project](../README.en.md) · [简体中文](GUIDE.zh-CN.md) · [Build and test](BUILD.en.md) · [Releases](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.1)

> [!WARNING]
> **18+ · Adults only.** Online mode may display adult material. Do not view, download, install or use this software if you are under 18 or below a higher local age requirement.

## Book details on iPad

Tap a cover to open details across the content area. Tap Back or swipe right from the left edge to return to your place in the list. If you set covers to open the reader directly, tapping a cover still starts reading.

## Install or upgrade

**Only iOS 27.0 or later and iPadOS 27.0 or later are supported. The IPA is unsigned. You must re-sign it yourself before sideloading.** The downloaded IPA cannot be installed directly. This project supplies no accounts, certificates, provisioning profiles or signing service. The interface is in Simplified Chinese.

### Keep your existing library

Skip to the next section for a first install. If you have an older or preview build, open Me → Library & Account → Backup & Restore (我的 → 书库与账号 → 备份与恢复). Choose a separate folder outside the app for each library. Tap 立即备份, verify the backup and save the recovery code separately. Let cloud files download. Check for `用户数据.nhbackup` and the archives in `导入作品`. Keep independent copies of mounted originals.

Install the update over the current app with the same effective bundle identifier and a compatible signing team. **Keep the old app installed while you check this.** A change of team or identifier can prevent an update, create a separate library or break access to Keychain items. If you see an empty library, check the selected guest or account library before reconnecting the backup folder.

### If you have the IPA

1. Open the [iOS 1.7.1 release](https://github.com/styxyyc/NHShelf/releases/tag/ios-v1.7.1). Download `NHshelf-1.7.1-unsigned.ipa` and the checksum file from that release. In the download directory on your Mac, run the following command. Compare the SHA-256 value **before** signing. If it differs, stop and download a fresh copy.

   ```sh
   shasum -a 256 NHshelf-1.7.1-unsigned.ipa
   ```

2. Import the original IPA into a local signing tool you trust. Select a signing identity you are authorized to use, an app identifier available to that team and a matching provisioning profile covering the intended device and distribution method. See [Apple’s Ad Hoc requirements](https://developer.apple.com/help/account/provisioning-profiles/create-an-ad-hoc-provisioning-profile/) for registered devices. Keep private keys, account passwords and recovery codes away from untrusted services.
3. Have the tool re-sign the app and install the signed copy on your authorized device. Follow system prompts for pairing, trust and [Developer Mode](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device) where applicable. If the signature, profile or device authorization expires, renew it and sign again. Renaming the IPA does not sign it.
4. Launch the app and import a local book. After an upgrade, check reading positions, favorites, bookmarks, downloads, mounts and per-book settings. Open an offline book and reopen it after quitting. If your signing tool is unsuitable, you can build directly from source.

### With Xcode

Open [NHShelf.xcodeproj](../NHShelf.xcodeproj) on a Mac with Xcode and the iOS 27 SDK. In a checkout of the entire repository, the project is under `iOS/`. Select the shared `NHShelf` scheme, choose a compatible simulator and press ⌘R. For a real device, sign in under Xcode → Settings → Apple Accounts. Enable automatic signing on the app target, choose your Team and bundle identifier under Signing & Capabilities and run on the paired device. See [Apple’s device guide](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices) and [Personal Team limits](https://developer.apple.com/help/account/basics/about-your-developer-account/).

## First read

Open Discover (发现). In Continue Reading (继续阅读), tap the cover, title, progress bar or empty space on a card. Open a thumbnail in Preview (预览), swipe to another page and close it. Go back to Discover and tap the **book icon on the right** of that card. You should resume at the previous reading position. Tap 从此页开始阅读 in a preview to start reading at that page. Previewing the final page alone does not mark the book finished.

| Tab | What to try |
|---|---|
| Discover 发现 | Tap the tag button for the directory or the trophy for daily, weekly, monthly and all-time rankings. Filter loaded tags, follow or exclude them, or search by title, keyword, number or link. The 关注 segment appears when you have follow rules. |
| Explore 探索 | Swipe across the cover or empty space to change books. Tap the cover for details, hold it for a preview and tap 阅读 to read. 选书 lets you choose a starting book. Tap the source name for other feeds, including 根据收藏. Each feed keeps its own position. |
| Library 书架 | Tap or swipe between Reading 在读, Favorites 收藏, Read Later 待读, Local 本机, Bookmarks 书签 and History 历史. Each section keeps its own settings. Multi-selection locks the current section. Use the display menu for book lists. |
| Downloads 下载 | Check saved ranges, find missing pages and complete a partial book. Hold a queue item to change priority. You can pause, resume and retry failed items. |
| Me 我的 | Type 面容, 预载 or 备份 in the search field to find authentication, preloading or backup controls. Tap the field to revisit recent settings. |

## Discover more

Favorites, feedback and permitted reading history shape your picks. When enabled and the connection allows, Discover, charts and search prepare covers and the next page. Prefetching alone never adds a history entry or counts as a recommendation view.

## Bring your own books

- **Import a copy.** In 书架 → 本机, tap 导入文件 and select a CBZ or an image ZIP. You can also open a CBZ from Files. The source file stays in place. An independent imported archive may remain in Files after its shelf entry is removed.
- **Read in place.** Open 我的 → 挂载文件夹. Enter a folder in the system picker and tap 打开, or choose a single CBZ or ZIP. Use the row menu to refresh, grant access again or unmount. If another app’s shared directory sends you back to its parent, copy the archive to an ordinary local folder and choose that copy. Keep the original.
- **Find related editions.** Tap an author, language or tag on a detail page. The app reads `ComicInfo.xml` from supported local files. In online mode, a local tag or a local starting book can send a tag or identifier query to the site. Use 本机 for local results.
- **Organize and explore.** Hold a Continue Reading card to pin or hide it. Restore it from 在读. Link matching editions and align their pages if page counts differ. 少看 lets you adjust recommendations by title, similarity, language or tags. Swiping alone does not lower a book’s ranking. Review preferences under 我的 → 探索与推荐.

## Reader controls

Tap the center to hide or show the toolbar. Tap a side or swipe to turn a page. Pinch to zoom. Pull down from the top to exit, first returning to normal zoom if necessary. No external keyboard is required.

Tap the page number to type a destination or drag the progress slider. Jump back to return. To keep the new position, tap 从此页继续 or continue reading there. After reading to the end normally, go forward once more to see what comes next.

Hold a page or use the page menu to add a bookmark, set a cover, adjust pairing, copy text, share or save the original. In a spread, hold the page you want. Use 画面与阅读辅助 to adjust cropping, panels, night effects and rest reminders. With panel navigation enabled, double-tap a detected panel to enter it and double-tap again to return. Irregular frames may need manual zoom. Per-book settings override defaults until reset.

Choose colors and icons under 我的 → 外观与导航. In 触感反馈, page turns and longer jumps have separate switches. Set preloading under 我的 → 阅读与手势 → 前后预加载. Preloading is temporary. To keep pages, choose 从当前页离线保存到结尾 in the page menu. Complete the book in 下载 before exporting a CBZ. Wi-Fi-only download settings do not prevent online browsing from using mobile data.

## When Japanese text stays visible

Open 翻译与嵌字 in the page menu. Set Japanese as the source when appropriate and choose your target language. Allow the system to download supported languages. Automatic translation is off by default. High-quality translation can fall back to the regular strategy. Use 译文对照 to compare each passage.

| What you see | Next step |
|---|---|
| A line is missing entirely | Tap 补识本页漏字. If 局部重识别疑难文字 is already on, use 手动框选文字 and select one bubble. |
| The original is wrong | Tap that passage, correct it and translate it again. Use 本书术语 to keep names consistent. Select individual regions after editing to preserve your corrections. |
| The original is correct but there is no usable translation | Check language support and installed resources. Retry the passage or tap 重试本页. Sound effects, handwriting and short phrases may still be mistranslated. |
| A translation exists only in comparison | Check the reason under 仅对照. The original may be kept when text is uncertain, space is too tight or placement could cover artwork. Hold a visible translation to see the original temporarily. |

Additional recognition takes longer. You can turn the page without waiting. The session keeps up to 24 pages in memory and clears them when closed. Copying, saving, sharing and CBZ export use original images.

## Accounts and privacy

Guest and signed-in libraries are separate. Open 书库与账号 → 账号管理 to connect your own authorized account. Use the official sign-in page or an existing API key. The app uses Keychain for daily access. If needed, revoke access on the site as well as removing the local account. Website avatar changes open in Safari.

Under 我的 → 隐私与记录, enable app lock or global privacy. Hold the avatar for a privacy shortcut. Locking hides the app interface. Files outside it remain accessible according to their own permissions. Private reading skips session progress, time and learning. Global privacy also pauses search, reading and exploration history. Explicit actions such as bookmarking, favoriting and downloading still take effect. Third-party sites can see requests you choose to send.

## Restore and sync

1. Open 备份与恢复. Choose 验证自动备份 or verify the selected backup. Wait for cloud placeholders to download. Encrypted library records may include your API key. **Standalone CBZ names and contents are unencrypted.** Limit access to that directory. Keep the recovery code separately and do not rename backup files.
2. Tap 选择文件夹恢复, choose the matching library folder and provide the original recovery code if Keychain cannot unlock it. Review which records will be replaced before tapping 恢复 and then 确认替换. Accounts may need online verification. Downloads may need fetching again and mounts may need renewed permission.
3. Device sync (书库与账号 → 设备间同步) is optional. Use the same library, shared folder and sync code on both devices. Keep the sync code separate from the recovery code. Check the merge scope on first use and review differences after restoring. Your file provider transfers the changes. There is no built-in CloudKit connection. Windows LAN access pairs separately through a browser.

## Feedback and disclaimer

[Report a problem](https://github.com/styxyyc/NHShelf/issues/new/choose) with the OS version, build number, steps and expected result. Reproduce it using your own synthetic sample. Never post private artwork, books, certificates, credentials, personal paths, backups, sync or recovery codes.

NHshelf is an independent, unofficial reader. It is not affiliated with or endorsed by nHentai. This project does not run the online catalog or produce, host or distribute works from third-party sites. Online data comes from the service you use. Works and trademarks belong to their respective owners. The [demo artwork](演示画稿.md) was created for this project.

Follow applicable laws, site terms and copyright requirements. Only access, save or share material you have the right to use. The software is provided as is. Third-party service availability, OCR and translation accuracy, signing validity and successful recovery cannot be guaranteed. Protect your credentials and keep backups. The project will never ask for your signing certificate, private key or recovery code.
