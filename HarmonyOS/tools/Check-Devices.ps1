# 仅判断设备连接状态，不显示设备串号，不安装或改动应用。
param([string]$ToolRoot = '')
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
$hdc = Join-Path $env:DEVECO_SDK_HOME 'default/openharmony/toolchains/hdc.exe'
$socket = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$socket.Start()
$port = $socket.LocalEndpoint.Port
$socket.Stop()
$address = "127.0.0.1:$port"
$env:HDC_SERVER_PORT = [string]$port
try {
  & $hdc -s $address start 2>&1 | Out-Null
  Start-Sleep -Seconds 2
  $results = @(& $hdc -s $address list targets -v 2>&1)
  if ($LASTEXITCODE -ne 0) { throw "HDC 未返回有效设备清单" }
  $connected=0
  $pending=0
  foreach($line in $results) {
    if ($line -match 'Unauthorized|Unauth|Offline') { $pending++ }
    elseif ($line -match '^\s*(\S+)\s+(USB|TCP)\s+Connected\b') {
      $connected++
      $key=$Matches[1]
      $model = (& $hdc -s $address -t $key shell param get const.product.model 2>$null | Out-String).Trim()
      if ($model -in @('SCA-AL00','MRDI-W10')) { "识别到目标型号 $model" } else { '检测到一台已授权设备，尚未确认是验收机型' }
    }
  }
  "已连接 $connected 台，离线或未授权 $pending 台，空列表标志 " + [bool]($results -match '\[Empty\]')
} finally {
  & $hdc -s $address kill 2>&1 | Out-Null
}
