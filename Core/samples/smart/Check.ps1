#requires -Version 7.4
param(
    [Parameter(Mandatory)][string]$JavaHome,
    [Parameter(Mandatory)][string]$KotlinLib,
    [Parameter(Mandatory)][string]$NodeInclude,
    [Parameter(Mandatory)][string]$NodeLib,
    [Parameter(Mandatory)][string]$VsDevCmd,
    [string]$Release = "$PSScriptRoot/../../target/release"
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
$out = [IO.Directory]::CreateTempSubdirectory("SmartContract").FullName
$java = (Resolve-Path "$JavaHome/bin/java.exe").Path
$stdlib = (Get-Item "$KotlinLib/kotlin-stdlib-*.jar" | Where-Object Name -Match '^kotlin-stdlib-[0-9.]+\.jar$' | Select-Object -First 1).FullName
if (!$stdlib) { throw 'Kotlin stdlib not found' }
Copy-Item -LiteralPath "$Release/nhshelf_core.dll","$Release/nhshelf_core.dll.lib","$repo/Core/nhshelf.h" -Destination $out
Copy-Item -LiteralPath $NodeLib -Destination "$out/node.lib"
New-Item -ItemType Directory "$out/ohos","$out/napi" | Out-Null
Set-Content "$out/napi/native_api.h" '#include <node_api.h>'
# Only the platform-specific constructor is replaced. Retain the real callbacks and exports.
$oh = Get-Content "$repo/Core/ohos/bridge.cpp" -Raw
$cut = $oh.IndexOf('static napi_module module =')
if ($cut -lt 0) { throw 'Review OHOS module registration before adapting it for Node' }
($oh.Substring(0,$cut)+'NAPI_MODULE(nhcbz_ohos, init)') | Set-Content "$out/ohos/bridge.cpp"
Push-Location $out
try {
    & "$PSScriptRoot/host.cmd" $VsDevCmd $JavaHome $repo $NodeInclude
    if ($LASTEXITCODE) { throw 'Bridge compilation failed' }
    & $java -cp "$KotlinLib/*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -classpath $stdlib -d classes "$repo/Core/android/main/CorePage.kt" "$PSScriptRoot/SmartCheck.kt"
    Copy-Item -LiteralPath "$PSScriptRoot/SmartCheck.cs" -Destination "$out/Program.cs"
    @"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/SmartRules.cs"/>
<Compile Include="$repo/App/Core/Models.cs;$repo/App/Core/LocalBooks.cs;$repo/App/Core/PublicationLanguage.cs;$repo/App/Core/Catalog.cs;$repo/App/Core/Transport.cs;$repo/App/Core/NetworkPolicy.cs;$repo/App/Core/RustCore.cs"/>
<Using Include="System.Text.Json"/><Using Include="System.Text.RegularExpressions"/>
<Content Include="nhshelf_core.dll" CopyToOutputDirectory="Always"/>
</ItemGroup>
<Target Name="CoreIdentity" BeforeTargets="GetAssemblyAttributes">
<GetFileHash Files="nhshelf_core.dll"><Output TaskParameter="Hash" PropertyName="CoreHash"/></GetFileHash>
<ItemGroup><AssemblyMetadata Include="NHShelfCoreSha256" Value="`$(CoreHash)"/></ItemGroup>
</Target>
</Project>
"@ | Set-Content "$out/Check.csproj"
    dotnet build Check.csproj -o win -p:UseSharedCompilation=false -p:NuGetAudit=false --source $out -v:q
    node "$PSScriptRoot/check.mjs" $out $java $stdlib "$repo/HarmonyOS/entry/src/main/ets/core/DiscoveryCore.ets"
    Get-FileHash "$out/nhshelf_core.dll" | Select-Object -ExpandProperty Hash
} finally { Pop-Location }
