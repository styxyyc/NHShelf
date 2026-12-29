# Windows only. A separate, non-input desktop contains WPF popups and any child
# processes. A failed creation or verification is fatal, never a visible fallback.
[CmdletBinding()]
param(
    [ValidateSet('Probe','Suites','Release','Browser','Gallery','Smoke','Personal','Installer')][string] $Task='Probe',
    [ValidatePattern('^[a-z][a-z0-9,-]{0,200}$')][string] $Suites='themes',
    [ValidatePattern('^[a-zA-Z0-9_-]{1,50}$')][string] $Report='private',
    [ValidatePattern('^NHShelfTest_[0-9a-f]{32}$')][string] $Desktop
)
$ErrorActionPreference='Stop'
if(!$IsWindows){ throw 'Run in PowerShell 7 on Windows.' }
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$dir = (New-Item -ItemType Directory -Force -Path "verification/$Report").FullName
$log = Join-Path $dir 'desktop.log'
Add-Type -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Text;
using System.Runtime.InteropServices;
public static class NHShelfTestDesktop {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int size;
        public string reserved, desktop, title;
        public int x, y, width, height, countX, countY, fill, flags;
        public short show, size2;
        public IntPtr reserved2, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public IntPtr process, thread; public int processId, threadId; }
    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32", SetLastError=true)] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32", SetLastError=true)] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder data, int size, out int length);
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateProcess(string exe, StringBuilder cmd, IntPtr procAttr, IntPtr threadAttr, bool inherit,
        uint flags, IntPtr env, string cwd, ref Startup startup, out ProcessInfo info);
    [DllImport("kernel32", SetLastError=true)] static extern uint WaitForSingleObject(IntPtr obj, uint ms);
    [DllImport("kernel32", SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr proc, out int code);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr obj);
    public static string Current() {
        var text = new StringBuilder(256);
        if (!GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,text,text.Capacity*2,out int length))
            throw new Win32Exception();
        return text.ToString();
    }
    public static int Launch(string name, string exe, string args, string cwd) {
        if(name == Current()) throw new InvalidOperationException("Desktop must differ from parent");
        IntPtr h=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x01ff,IntPtr.Zero);
        if(h==IntPtr.Zero) throw new Win32Exception();
        try {
            var s=new Startup { size=Marshal.SizeOf(typeof(Startup)),desktop=name,flags=1,show=0 };
            var command=new StringBuilder("\""+exe+"\" "+args);
            if(!CreateProcess(exe,command,IntPtr.Zero,IntPtr.Zero,false,0x08000000,
                 IntPtr.Zero,cwd,ref s,out ProcessInfo p))throw new Win32Exception();
            try {
                if(WaitForSingleObject(p.process,0xffffffff)!=0 || !GetExitCodeProcess(p.process,out int code))
                    throw new Win32Exception();
                return code;
            } finally {CloseHandle(p.thread);CloseHandle(p.process);}
        } finally { CloseDesktop(h); }
    }
}
"@
if (!$Desktop) {
    $name='NHShelfTest_'+[Guid]::NewGuid().ToString('N')
    $argsForChild='-NoProfile -NonInteractive -WindowStyle Hidden -File "'+$PSCommandPath+'" -Desktop '+$name+' -Task '+$Task+' -Suites '+$Suites+' -Report '+$Report
    "Created at $([DateTime]::UtcNow.ToString('o')) UTC, task $Task" | Set-Content -LiteralPath $log
    $code=[NHShelfTestDesktop]::Launch($name,(Join-Path $PSHOME 'pwsh.exe'),$argsForChild,$PWD.Path)
    Get-Content -LiteralPath $log -Tail 14
    if($code -ne 0){throw "Isolated checks failed ($code), see $log."}
    return
}
try {
    if([NHShelfTestDesktop]::Current() -cne $Desktop){throw 'Desktop check failed, tests not started.'}
    "PASS verified Win32 desktop $Desktop" | Add-Content -LiteralPath $log
    $env:NHSHELF_TEST_DESKTOP=$Desktop
    switch($Task) {
        'Probe' { 'PASS no application windows started' | Add-Content -LiteralPath $log }
        'Suites' {
            foreach($key in $Suites.Split(',')) {
                if(!$key -or $key -in @('tray-shell','mobile-browser','mobile-lan')){throw "Unsupported unattended suite $key"}
                $file=Join-Path $dir "$key.txt"
                $cli=if($key -ne 'native'){"--$key"}else{$null}
                & .\Checks\bin\Release\net10.0-windows\win-x64\NativeChecks.exe $cli *> $file
                if($LASTEXITCODE -ne 0){Get-Content -LiteralPath $file -Tail 12|Add-Content -LiteralPath $log;throw "Suite failed $key"}
                "$key   $(Get-Content -LiteralPath $file -Tail 1)"|Add-Content -LiteralPath $log
            }
        }
        'Release' {
            .\Build.ps1 -PackageSource $env:NUGET_PACKAGES -Tests -ThemeMatrix -Compatibility -Smoke -ReportDirectory $dir *>> $log
        }
        'Browser' {
            $env:NHSHELF_MOBILE_OUTPUT=Join-Path $pwd 'verification/mobile-preview'
            $env:NHSHELF_MOBILE_REPORT=Join-Path $dir 'mobile-chrome.txt'
            $webkit=node -e "console.log(require('playwright').webkit.executablePath())"
            $engines=@('chrome')
            if($webkit -and (Test-Path -LiteralPath $webkit)){ $engines+='webkit';$env:NHSHELF_MOBILE_REPORT=Join-Path $dir 'mobile-browser.txt' }
            node Checks/MobileBrowser.cjs @engines *>> $log
            if($LASTEXITCODE -ne 0){throw 'Mobile browser tests failed.'}
        }
        'Gallery' {
            node Checks/ThemeGallery.cjs *>> $log
            if($LASTEXITCODE -ne 0){throw 'Local gallery checks failed.'}
        }
        'Installer' {
            & (Join-Path $PSScriptRoot 'InstallerChecks.ps1') -Report $dir *>> $log
        }
        {$_ -in @('Smoke','Personal')} {
            $app=Join-Path $dir 'NHShelf-5.7.0-LAN/NHShelf.exe'
            if($Task -eq 'Personal'){$app=Join-Path $PWD 'verification/个人版/NHShelf.exe'}
            if(!(Test-Path -LiteralPath $app -PathType Leaf) -or [Diagnostics.FileVersionInfo]::GetVersionInfo($app).FileVersion -notlike '5.7.0.*'){throw 'Expected the 5.7.0 verification copy'}
            $p=Start-Process -FilePath $app -ArgumentList '--self-check' -WindowStyle Hidden -PassThru
            if(!$p.WaitForExit(95000) -or $p.ExitCode -ne 0){throw "Packaged EXE failed ($($p.ExitCode))"}
            'PASS isolated package self-check'|Add-Content -LiteralPath $log
        }
    }
    'PASS complete'|Add-Content -LiteralPath $log
} catch {
    ($_|Out-String)|Add-Content -LiteralPath $log
    exit 1
}
