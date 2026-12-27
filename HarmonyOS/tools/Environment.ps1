# Process-only environment. Invoke in a fresh pwsh session.
param([string]$ToolRoot = '')
$ErrorActionPreference = 'Stop'
$ProjectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $ToolRoot) {
  $ToolRoot = Join-Path $ProjectRoot '.toolchain'
  if (-not (Test-Path -LiteralPath (Join-Path $ToolRoot 'command-line-tools/hvigor/bin/hvigorw.js'))) {
    $ToolRoot = Join-Path $ProjectRoot '../.toolchain'
  }
}
$ToolRoot = [IO.Path]::GetFullPath($ToolRoot)
if (-not (Test-Path -LiteralPath $ToolRoot -PathType Container)) { throw '请先按 BUILD.md 在工作区准备 .toolchain 或传入 -ToolRoot' }
$CommandRoot = Join-Path $ToolRoot 'command-line-tools'
$JavaFolder = Get-ChildItem -LiteralPath $ToolRoot -Directory |
  Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'bin/javac.exe') } | Select-Object -First 1
if (-not $JavaFolder) { throw '请将 JDK 21 ZIP 解压到 .toolchain 下的独立目录' }
$env:JAVA_HOME = $JavaFolder.FullName
$env:DEVECO_SDK_HOME = Join-Path $CommandRoot 'sdk'
$env:DEVECO_NODE_HOME = Join-Path $CommandRoot 'tool/node'
$env:NODE_HOME = $env:DEVECO_NODE_HOME
$env:HOME = Join-Path $ToolRoot 'home'
$env:USERPROFILE = $env:HOME
$env:HOMEDRIVE = [IO.Path]::GetPathRoot($env:HOME).TrimEnd('\')
$env:HOMEPATH = $env:HOME.Substring($env:HOMEDRIVE.Length)
$env:APPDATA = Join-Path $env:HOME 'Roaming'
$env:LOCALAPPDATA = Join-Path $env:HOME 'Local'
$env:TEMP = Join-Path $ToolRoot 'tmp'
$env:TMP = $env:TEMP
$env:TMPDIR = $env:TEMP
$env:HVIGOR_USER_HOME = Join-Path $env:HOME '.hvigor'
$env:OHPM_HOME = Join-Path $env:HOME '.ohpm'
$env:OHPM_USER_HOME = $env:OHPM_HOME
$env:PNPM_HOME = Join-Path $env:HOME '.pnpm'
$env:NPM_CONFIG_AUDIT = 'false'
$env:NPM_CONFIG_CACHE = Join-Path $env:HOME '.npm'
$env:NPM_CONFIG_USERCONFIG = Join-Path $env:HOME '.npmrc'
$env:XDG_CACHE_HOME = Join-Path $env:HOME 'cache'
$env:XDG_CONFIG_HOME = Join-Path $env:HOME 'config'
$env:JAVA_TOOL_OPTIONS = "-Duser.home=$($env:HOME) -Djava.io.tmpdir=$($env:TEMP) -Dfile.encoding=UTF-8 -XX:-UsePerfData"
$env:Path = "$env:JAVA_HOME\bin;$env:NODE_HOME;$CommandRoot\bin;$CommandRoot\hvigor\bin;$CommandRoot\ohpm\bin;$env:DEVECO_SDK_HOME\default\openharmony\toolchains;$env:Path"
foreach ($folder in @($env:HOME,$env:TEMP,$env:LOCALAPPDATA,$env:APPDATA,$env:HVIGOR_USER_HOME,$env:OHPM_HOME,$env:PNPM_HOME,$env:NPM_CONFIG_CACHE)) {
  [IO.Directory]::CreateDirectory($folder) | Out-Null
}
$HarmonyNode = Join-Path $env:NODE_HOME 'node.exe'
$HvigorWrapper = Join-Path $CommandRoot 'hvigor/bin/hvigorw.js'
if (-not (Test-Path -LiteralPath $HvigorWrapper)) { throw '未找到 .toolchain/command-line-tools/hvigor' }
Set-Location -LiteralPath $ProjectRoot
