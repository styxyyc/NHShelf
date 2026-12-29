# Build and test NHshelf 1.5.0 (6)

[Project](../README.en.md) · [Installation and upgrades](GUIDE.en.md#install-or-upgrade) · [简体中文](BUILD.zh-CN.md)

**Requires iOS 27.0 or later, or iPadOS 27.0 or later.** You must re-sign the unsigned IPA yourself before sideloading. For development, work in the folder containing `NHShelf.xcodeproj`. This is `iOS/` in the repository and `NHShelf-iOS/` in the standalone source archive.

## Run a local build

1. On a Mac, install Xcode with the iOS 27 SDK and a compatible simulator runtime. This release uses Xcode 27.3. See [Apple’s Xcode requirements](https://developer.apple.com/xcode/system-requirements/).
2. Open [NHShelf.xcodeproj](../NHShelf.xcodeproj), select the shared `NHShelf` scheme and a compatible simulator, then press ⌘R. The project uses Swift 6, SwiftUI, UIKit and system libraries including zlib. No additional Swift packages or desktop service are required.
3. Release builds exclude the demo library. In Debug builds, tap the book icon on the right of 潮汐来信 to resume on page 2. Turn to landscape to try a spread. Tap the center to show or hide the controls. The [guide](GUIDE.en.md) maps English instructions to on-screen Chinese labels.

```sh
Scripts/xcode.sh doctor
Scripts/xcode.sh build
Scripts/xcode.sh test
```

`build` covers a simulator Debug build and an unsigned device Release build. `test` runs the phone suite first and the tablet suite second. Use `Scripts/xcode.sh iphone` or `Scripts/xcode.sh ipad` for one suite. Use `run-iphone` or `run-ipad` with the same script to launch in Simplified Chinese.

The scripts use fixed [simulator configurations](../Scripts/select_simulators.py) for repeatable comparisons. They prefer the newest matching runtime. You can select an idle matching device with `NHSHELF_IPHONE_UDID` or `NHSHELF_IPAD_UDID`. Use a test library for automated runs. Check free space and avoid devices or build directories in use by other sessions on a shared Mac. The runner rotates completed `.build/TestRuns/*.xcresult` bundles, keeping up to three per family including the latest full pass. Preserve important results separately or replace the extension with `.keep` to name a sidecar marker next to the result.

## Sign for your own device

Before updating an existing installation, [back up the current library](GUIDE.en.md#keep-your-existing-library). Keep the installed app, effective bundle identifier and a compatible signing identity.

1. Sign in under Xcode → Settings → Apple Accounts. In the app target, choose a team under Signing & Capabilities and enable automatic signing. For a fresh install choose a unique bundle ID that your team can sign. Alternatively, set `DEVELOPMENT_TEAM` and `NHSHELF_BUNDLE_ID` in a local `Config/Local.xcconfig`. This file is excluded from source packages. Keep credentials and certificates out of the project.
2. Pair the device, follow the [Developer Mode instructions](https://developer.apple.com/documentation/xcode/enabling-developer-mode-on-a-device), select it in Xcode and press ⌘R. See [Running your app](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices). Apple states that [Personal Team profiles expire after seven days](https://developer.apple.com/help/account/basics/about-your-developer-account/). Rebuild and reinstall when necessary.
3. To produce a local archive, run `Scripts/xcode.sh archive`. With the required team permissions, device registration and provisioning profile, `Scripts/xcode.sh ipa` exports a development IPA locally and checks the signature and target settings.
4. To create the unsigned build without a signing account, use `Scripts/xcode.sh unsigned`. The archive and IPA appear in `.build/Unsigned-*/`. The script checks architecture, platform, minimum OS, resources and integrity. **An unsigned build cannot be installed directly.**

## Reproduce a check

| Command | What it checks |
| --- | --- |
| `python3 Scripts/validate.py` | Project layout, resources and hashes of the original icon. |
| `Scripts/check.sh` | Shared Swift logic using the macOS SDK, including 20 mixed sorts of 5,020 entries. iOS-only branches still need the simulator tests. |
| `Scripts/check.sh --stress-reader` | Rapid turns, reversals, duplicate requests, decoding and image reuse. |
| `Scripts/check.sh --stress-translation` | Synthetic pages, cancellation, coalescing, late responses and the 24-page cache. This does not measure language quality. |
| `Scripts/check.sh --stress-sync` | Repeated merges of 5,020 items in memory, including main-thread sampling. No cloud account is involved. |
| `python3 -B Scripts/accessibility_study.py --cover-actions` | Checks the names and order of cover actions in the simulator. Reading progress must stay hidden in private mode. |
| `python3 -B Scripts/accessibility_study.py` | Runs the full system audit separately. Findings are reported as test failures. Check VoiceOver speech and focus on a physical device. |
| `Scripts/study.sh` | Reproducible synthetic ranking and recommendation data. See the [study notes](推荐评测.md). |

`Scripts/sim_results.py` exports demo screenshots and hashes from passing results. `Scripts/compare_screens.py` checks the hashes and assembles a local gallery. Run `python3 Scripts/sim_results.py --help` for its arguments.

If a completed run fails because of a test gesture or a late system prompt, keep the full report and diagnose the failure. For an unchanged app and resources, rerun every failed method on the same simulator model and OS build in one invocation. Use `Scripts/xcode.sh ipad -only-testing:NHShelfUITests/NHShelfUITests/methodName` or the equivalent `iphone` command. Repeat the selection flag for each failed method. Export the original result with `--retest <rerun.xcresult>`. A rerun must start after the full run, contain exactly the failed methods and pass them all. Missing, skipped and interrupted cases are rejected. The initial result, failure counts and durations stay intact. The separate `retest` field records the new run. To check both attempts use `audit_release.py --reports --include-retests`. Rerun the full suite after changing app code.

The optional `--public-metadata`, `--public-rankings` and `--public-tags` flags on `Scripts/check.sh` contact a third-party service anonymously. Use them only when permitted. Offline tests and the demo do not require a site account.

`Scripts/icons.sh` rebuilds the four alternate coral icons. `Scripts/preview.sh` draws [illustrative layouts](BUILD.zh-CN.md#离线布局预览) on macOS. See the [current simulator screenshots](../README.en.md) for the app itself. `python3 Scripts/project.py` regenerates the Xcode project and scheme and can overwrite manual edits. It is unnecessary for routine builds.
