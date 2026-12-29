# Only materialize a separate debug application under the ignored Cargo target.
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path "$PSScriptRoot/../../HarmonyOS").Path
$dest = "$PSScriptRoot/../target/ohProbe"
$entry = "$dest/entry"
$main = "$entry/src/main"
$types = "$main/cpp/types/libnhcbz_ohos"
foreach ($dir in @("$entry/libs/arm64-v8a", "$main/ets/pages", "$main/resources/base/profile",
                  "$main/resources/rawfile", $types)) {
    New-Item -ItemType Directory -Force $dir | Out-Null
}
Copy-Item "$src/AppScope","$src/hvigor" $dest -Recurse -Force
Copy-Item "$src/build-profile.json5","$src/hvigorfile.ts","$src/oh-package.json5" $dest -Force
Copy-Item "$src/entry/build-profile.json5","$src/entry/hvigorfile.ts" $entry -Force
(Get-Content "$src/AppScope/app.json5" -Raw).Replace('com.nhshelf.reader','com.nhshelf.cbzprobe') |
    Set-Content "$dest/AppScope/app.json5"
$manifest = Get-Content "$src/entry/src/main/module.json5" -Raw | ConvertFrom-Json
$manifest.module.PSObject.Properties.Remove('extensionAbilities')
$manifest.module.PSObject.Properties.Remove('requestPermissions')
$ability = $manifest.module.abilities[0]
$ability.srcEntry = './ets/EntryAbility.ets'
$ability.PSObject.Properties.Remove('backgroundModes')
New-Item -ItemType Directory -Force "$main/resources/base/element" | Out-Null
'{"color":[{"name":"launch_background","value":"#FFFFFF"}]}' | Set-Content "$main/resources/base/element/color.json"
$manifest | ConvertTo-Json -Depth 20 | Set-Content "$main/module.json5"
'{"src":["pages/Probe"]}' | Set-Content "$main/resources/base/profile/main_pages.json"
'{"name":"entry","version":"1.0.0","dependencies":{"libnhcbz_ohos.so":"file:./src/main/cpp/types/libnhcbz_ohos"}}' |
    Set-Content "$entry/oh-package.json5"
'{"name":"libnhcbz_ohos.so","version":"1.0.0","types":"./index.d.ts"}' | Set-Content "$types/oh-package.json5"
Copy-Item "$PSScriptRoot/index.d.ts" $types
Copy-Item "$PSScriptRoot/Probe.ets" "$main/ets/pages"
Copy-Item "$PSScriptRoot/EntryAbility.ets" "$main/ets"
Copy-Item "$PSScriptRoot/../samples/catalog.cbz" "$main/resources/rawfile"
Copy-Item "$PSScriptRoot/../target/libnhcbz_ohos.so" "$entry/libs/arm64-v8a"
Write-Output (Resolve-Path $dest).Path
