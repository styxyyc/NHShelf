# NHShelf 5.8.0 LAN user guide

> **18+ · Only adults aged 18 or older may use this software or view its content.** If you are under 18, do not download, install or use the application or view the previews or related content. A higher local minimum age takes precedence.
>
> **Tool and content sources**  NHShelf is an independent reading and library management tool. The project does not operate nHentai or create, upload, moderate or publish its works. The site provides the online catalog and content. The Windows package contains no site works. The app generates the offline demo illustrations locally.
>
> **Disclaimer**  NHShelf is an unofficial client, unaffiliated with nHentai. All rights remain with the respective owners. Follow local laws, site terms and copyright requirements. Handle only content you have permission to use. The software is provided as is. Service availability and data integrity are not guaranteed. Keep backups of important files.

## 1　Download and launch

Choose one package from the [Windows 5.8.0 x64 release](https://github.com/styxyyc/NHShelf/releases/tag/v5.8.0) and keep its matching `SHA256SUMS.txt`. Both formats include the .NET desktop runtime and use the same main library for your Windows account.

- **Installer**  Run `NHShelf-5.8.0-LAN-Windows-x64-Setup.exe`. The default folder is `%LOCALAPPDATA%\Programs\NHShelf`. The Start menu includes the app and the demo. A desktop shortcut is optional. Uninstall through Windows Installed apps to remove the program and retain your library and downloads.
- **Portable ZIP**  Extract `NHShelf-5.8.0-LAN-Windows-x64.zip` into a new writable folder. Personal data still lives in the folders below. Keep all DLLs and the subfolders next to the executable.

**The interface is in Simplified Chinese.** The labels below match the ones in the app.

In the download folder, run these commands in PowerShell. Compare the hash with the matching entry in the checksum file. Stop if they differ. This checks for a matching file. The executable and installer are unsigned.

```powershell
Get-FileHash -Algorithm SHA256 .\NHShelf-5.8.0-LAN-Windows-x64*
Get-Content .\SHA256SUMS.txt
```

After installation or extraction, choose how to start the app.

| Launch | What it opens | Profile |
| --- | --- | --- |
| `Demo.cmd` or `NHShelf.exe --demo` | Sample books, simulated favorites and downloads | `%LOCALAPPDATA%\NHShelf562Lan.Review` |
| `NHShelf.exe` | Your main library, your files and online services | `%LOCALAPPDATA%\NHShelf` |

Try the first book in the demo. Press `T` for the overview, select a page and use `Esc` to go back. The demo keeps separate progress. Offline mode (离线模式) in the regular app uses your real library and its cache.

### Desktop themes and motion

Choose a preview in 设置 → 主题外观 to apply and save it. 查看首页 opens the first page of the latest releases. Use Back to resume your previous position. Previews use sample covers and update with the color mode. `Demo.cmd` keeps its sample library separate from your main profile.

| Theme | Navigation and home | Interaction |
| --- | --- | --- |
| 经典 · Classic | Left navigation and familiar shelf | Subtle fades and toggle feedback |
| 漫刊 · Comics | Top navigation, angled cover panels and horizontal entries | Folded corners and slide transitions |
| 夜航 · Night | Narrow icon rail, Mount Fuji panorama and poster grid | Select a film marker to change the featured book. A full-width reading timeline sits below the page |
| 海雾 · Sea Mist | Lake and coastal photography, floating dock and glass stand | Local refraction, press feedback and a sliding selection |
| 极光 · Aurora | Right navigation, stacked recommendations and an even cover grid | Select a title to fan the covers. A successful favorite gets a brief sparkle |
| 墨线 · Ink | Numbered rail, dense grid and side inspector | Hover or focus a book to inspect it. Pin to lock the selection. No transition effects |

- Featured books come from the first five items on the unfiltered first page of 最新上架. Smaller windows hide the inspector and use a shorter feature strip.
- The theme controls both layout and motion. 纸页 in 5.5 maps to 漫刊. Legacy layout and animation values are retained for older releases. Windows high contrast and disabled system animation turn off the added effects.
- Brightness, grid or list view, continue reading, hover preview and reading direction stay independent. Favorites, progress, download paths and queues are preserved.
- Refraction samples the background photograph. The foreground text and artwork remain sharp. The app needs no screen capture or remote background requests. See [photo credits](THIRD-PARTY.md).
- Use `Ctrl+F` in Settings to find a theme or 液态玻璃. Account shortcuts open 官网账号 directly.

### Cover sizes and scroll position

- Use the 封面 slider or the − and + buttons above a catalog or shelf. Five steps range from 迷你 to 特大. Drag to preview and release to save. The buttons remain available when there is no room for the slider.
- Use `Ctrl + wheel` over the covers or `Ctrl + plus/minus`. Click the size name or press `Ctrl + 0` to reset. The same setting is under 设置 → 主题外观 → 封面大小.
- The grid and list share this preference. Columns adapt to each theme and window. View changes keep the filter and current book in sight, stopping at the last row when necessary. Reader zoom stays independent.
- To customize a background, create a `Scenes` folder next to `NHShelf.exe`. Supply your own landscape JPEG files up to 40 MiB each. Use `day.jpg` and `night.jpg` for the light and dark Night themes or `sea.jpg` and `cove.jpg` for Sea Mist. Fully quit and reopen the app. Missing or unreadable images fall back to the bundled photos. Settings thumbnails show the bundled version.

### Light and dark icons

Go to 设置 → 主题外观 → 明暗模式 or 书库与下载 → 外观与操作. Choose light (浅色), dark (深色) or follow Windows (跟随系统). New libraries follow the Windows app mode. Upgrades keep your existing choice. The title bar, taskbar and enabled tray icon switch between white books on red and coral books on a dark background.

Keep the `icons` folder next to the executable. On launch and on appearance changes, the regular app updates `NHShelf.lnk` and `NHShelf.exe.lnk` in your Desktop and Start Menu Programs folders if they point to this executable and use a default or bundled icon. It leaves custom icons alone. While the app is closed, shortcuts retain the last appearance until the next launch. The EXE in File Explorer uses the light icon. Demo mode leaves shortcuts untouched.

The mobile site has its own appearance setting under 我的 → 设置 → 外观. If your device caches an old Home Screen icon, add the shortcut again.

## 2　Find and organize books

Look for followed creators in 发现. Choose 以这本书探索 on a detail page to find similar books. Daily picks balance recent interests with longer-term favorites and spread out similar titles. Go back to resume browsing the loaded list.

- **Open a file**  Press `Ctrl+O` and select a CBZ or image ZIP. Books stay in place. Use 本地书架 → 校验文件 to check an entire archive or 打开文件位置 to locate it in Explorer. Reopen a moved file from its new location.
- **Choose where to search**  `Ctrl+K` searches the site by keywords, numeric ID or a gallery URL. 筛选 at the top adds query options such as language and page count. The controls above the list, 筛选已加载作品 and 详细筛选, narrow the loaded results only. They remain active as you page. If nothing matches, clear the text or reset the detailed filters.
- **Preview a book**  Hover over an online cover to sample three pages. Move across it to choose a section. Leave the cover or press `Esc` to close. Hover previews do not save reading progress. Opening details can change recency order. Selecting a page thumbnail in details starts a reading session.
- **Organize a series**  Use 查找同系列 from a book or 系列补全 in the sidebar. Review volume numbers, translations and possible duplicates before selecting missing volumes. Use 关注 next to an artist to track updates.
- **Choose what to save**  稍后阅读 saves to a local reading list. `Ctrl+D` bookmarks the current page. 官网收藏 changes site favorites. 多推这类 gives recommendation feedback. 已选清单 holds your selections across pages. For batch downloads, add the selection to the queue and click 开始下载 to begin.

## 3　Read with the keyboard

| Action | Shortcut |
| --- | --- |
| Open a file, search, refresh | `Ctrl+O`, `Ctrl+K`, `F5` |
| Back, forward | `Alt+←`, `Alt+→` |
| New tab, close tab, switch tabs | `Ctrl+T`, `Ctrl+W`, `Ctrl+Tab` or `Ctrl+Shift+Tab` |
| Open a cover in a background tab | Middle-click |
| Turn pages or jump to the ends | Arrow keys, `Space`, `PageUp`, `PageDown`, `Home`, `End` |
| Overview, jump, bookmark | `T`, `G` then a page number and Enter, `Ctrl+D` |
| Single page, spread, continuous | `M` cycles layouts, `R` changes direction |
| Toolbar, focus mode, back one layer | `H`, `F11`, `Esc` |
| Zoom and reset | `+`, `-`, `0` |

Use 继续阅读 on the home screen to resume. Scrolling through overview thumbnails leaves the current page unchanged. Search for 阅读预载页数 in 设置 (Settings). Choose one, two or three pages. The default is two. For local single and spread views, this number applies in the reading direction with one page ready on the other side. Online, it applies on both sides. For a slow connection, reduce the number or turn off adjacent page preloading under 联网控制 (Network controls).

Large pages are accelerated automatically. To troubleshoot a rendering issue, quit from the tray, open PowerShell in the program directory and run `$env:NHSHELF_DISABLE_NATIVE="1"` followed by `.\NHShelf.exe`. This disables the optional PNG and WebP module for the test. Quit the app, close this terminal and launch from the desktop to restore it.

## 4　Guest access, accounts and downloads

Guests can browse public works. Site favorites and official full-archive downloads need your own API key. Open 设置 → 官网账号 and click 获取密钥. Obtain the key on the site and paste it into the app, then click 验证并保存. Never enter a website password. The app protects the stored key with Windows DPAPI for the current user. 清除密钥 removes the local copy. Revoke or replace an exposed key on the site.

In 我的收藏, typing filters local records. Press Enter to search site favorites. Press `F5` to refresh or use … → 完整核对官网收藏 for a full reconciliation. If the service asks you to wait, let the timer expire before retrying.

Under 下载队列 you can pause, retry and drag to reorder. Open 下载诊断 to distinguish queueing, connecting, receiving, writing and verification. Restarting a paused full archive may require a new archive request. Page-by-page resume can reuse completed cached pages. Resolve account or permission errors before retrying.

## 5　Phone and tablet

Access is off by default. **Use a trusted home network only.** Paired devices can interact with the library. The connection uses unencrypted HTTP. Avoid public networks and never forward the port to the internet.

1. Open 手机访问 on the PC. Select the home network adapter and port, then click 开启访问.
2. Connect the phone to the same network. Scan the QR code or open the displayed address and enter the six-digit code. Keep the address, QR code, pairing code and device credentials private. To reconnect across restarts, allow trusted devices before pairing. Revoke access from 手机访问. In Android, open 备份与恢复 and choose Windows 局域网同步. Foreground sync is optional.
3. Keep the PC awake and the application running. It can stay in the tray. Connected devices share the library and online progress. 下载到电脑 queues a PC download. 下载到此设备 saves a browser-local copy.
4. Export important copies as CBZ before changing browsers, changing the address or clearing site data. The PC library is unavailable when the PC sleeps or the app exits. Stop access or revoke trusted devices on the PC when done.

## 6　Backups, upgrades and troubleshooting

Open 备份与恢复 directly from Settings.

Go to 设置 → 本机数据 → 书库与下载设置 → 管理 for backup and restore. Snapshots include titles, paths, preferences and history. Keep comic archives separately. Snapshots exclude the actual CBZ files, website sign-in and API key. Before upgrading, choose 退出并保存 from the tray, back up your files and use Setup or extract the ZIP into a new folder.

| Symptom | Check |
| --- | --- |
| No new window | Find the red book in the tray, including hidden icons. Click to restore or right-click to exit. |
| Empty results | Check offline mode, network controls and list filters. Wait out any rate limit. |
| Local book won't open | Verify the file path, check the archive and reopen it from its current location. |
| Phone cannot connect | Ensure the PC is awake, access is on and both devices share a network. Use the current address and pair again. |

Try reproducing problems in the demo. Share the version, steps and a redacted error. Keep libraries, snapshots, reading history, keys, pairing details and personal screenshots out of bug reports. **清除阅读与搜索历史** also resets reading progress.
