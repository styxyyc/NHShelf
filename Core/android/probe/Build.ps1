# PowerShell 7. Build an isolated debug APK using the already linked x86_64 JNI library.
param(
    [Parameter(Mandatory)][string]$Sdk,
    [Parameter(Mandatory)][string]$GradleLib,
    [string]$Jdk=$env:JAVA_HOME,
    [string]$BuildTools='34.0.0'
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$tools="$Sdk/build-tools/$BuildTools"
$jar="$Sdk/platforms/android-35/android.jar"
$std=(Get-Item "$GradleLib/kotlin-stdlib-[0-9]*.jar").FullName
$core=(Resolve-Path "$PSScriptRoot/../..").Path
$out="$core/target/android-probe"
$prior=$env:JAVA_HOME
try {
    $env:JAVA_HOME=$Jdk
    New-Item -ItemType Directory -Force "$out/lib/x86_64" | Out-Null
    Copy-Item "$core/target/jniLibs/x86_64/libnhcbz_jni.so" "$out/lib/x86_64/"
    & "$Jdk/bin/java" -cp "$GradleLib/*" org.jetbrains.kotlin.cli.jvm.K2JVMCompiler -no-stdlib -no-reflect -classpath "$std;$jar" "$core/android/main/CorePage.kt" "$PSScriptRoot/CoreProbeActivity.kt" -d "$out/probe.jar"
    & "$tools/d8.bat" --min-api 34 --lib $jar --output $out "$out/probe.jar" $std
    & "$tools/aapt2.exe" link -I $jar --manifest "$PSScriptRoot/AndroidManifest.xml" -A "$core/samples" -o "$out/base.apk"
    Push-Location $out
    try {
        & "$Jdk/bin/jar" uf base.apk classes.dex lib
        & "$tools/zipalign.exe" -f 4 base.apk probe.apk
        if (!(Test-Path debug.jks)) {
            & "$Jdk/bin/keytool" -genkeypair -keystore debug.jks -storepass android -keypass android -alias androiddebugkey -keyalg RSA -validity 3650 -dname 'CN=Android Debug'
        }
        & "$tools/apksigner.bat" sign --ks debug.jks --ks-pass pass:android probe.apk
        Write-Output "$out/probe.apk"
    } finally { Pop-Location }
} finally { $env:JAVA_HOME=$prior }
