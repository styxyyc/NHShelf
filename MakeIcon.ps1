#Requires -Version 7.0
# Regenerate the WPF, Explorer and web assets from the two clean 1024 px masters.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

function New-NHShelfIconFrame([System.Windows.Media.Imaging.BitmapSource]$Source, [int]$Side) {
    # App icon sets ship square art. Give it a transparent, anti-aliased
    # rounded silhouette on surfaces where the OS does not provide a mask.
    $visual = [System.Windows.Media.DrawingVisual]::new()
    [System.Windows.Media.RenderOptions]::SetBitmapScalingMode($visual,'HighQuality')
    $painter = $visual.RenderOpen()
    $brush = [System.Windows.Media.ImageBrush]::new($Source)
    $radius = $Side * 0.223
    $painter.DrawRoundedRectangle($brush, $null, [System.Windows.Rect]::new(0,0,$Side,$Side), $radius, $radius)
    $painter.Close()
    $image = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($Side,$Side,96,96,[System.Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($visual)
    $encoder = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($image))
    $data = [IO.MemoryStream]::new()
    try {
        $encoder.Save($data)
        return ,$data.ToArray()
    } finally { $data.Dispose() }
}

function Write-NHShelfIcon([string]$Master,[string]$File,[string]$Mark) {
    $source = [System.Windows.Media.Imaging.BitmapFrame]::Create(
        [uri]::new((Join-Path $PSScriptRoot "App/Branding/$Master")),
        [System.Windows.Media.Imaging.BitmapCreateOptions]::IgnoreImageCache,
        [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad)
    if ($source.PixelWidth -ne 1024 -or $source.PixelHeight -ne 1024) { throw "Unexpected dimensions for $Master" }
    $sizes = @(16,20,24,28,32,36,40,48,60,64,72,80,96,128,192,256)
    $frames = [Collections.Generic.List[byte[]]]::new()
    foreach ($size in $sizes) {
        $frames.Add((New-NHShelfIconFrame $source $size))
    }
    $output = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot "App/$File")))
    try {
        $output.Write([uint16]0)
        $output.Write([uint16]1)
        $output.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        for ($i=0; $i -lt $sizes.Count; $i++) {
            $output.Write([byte]($sizes[$i]%256))
            $output.Write([byte]($sizes[$i]%256))
            $output.Write([uint16]0)
            $output.Write([uint16]1)
            $output.Write([uint16]32)
            $output.Write([uint32]$frames[$i].Length)
            $output.Write([uint32]$offset)
            $offset += $frames[$i].Length
        }
        foreach ($frame in $frames) { $output.Write($frame) }
    } finally { $output.Dispose() }
    [IO.File]::WriteAllBytes((Join-Path $PSScriptRoot "App/Branding/$Mark"),$frames[$sizes.IndexOf(256)])
}
Write-NHShelfIcon 'AppIcon.png' 'Native.ico' 'mark-light.png'
Write-NHShelfIcon 'AppIcon-Dark.png' 'NativeDark.ico' 'mark-dark.png'
