$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase
function New-BookIconFrame([int]$side) {
    $visual = [System.Windows.Media.DrawingVisual]::new()
    $painter = $visual.RenderOpen()
    $scale = $side/64.0
    $painter.PushTransform([System.Windows.Media.ScaleTransform]::new($scale,$scale))
    $pink = [System.Windows.Media.SolidColorBrush]::new([System.Windows.Media.Color]::FromRgb(215,44,83))
    $painter.DrawRoundedRectangle($pink,$null,[System.Windows.Rect]::new(1,1,62,62),15,15)
    foreach($d in 'M14,15 H21 V49 H14 Z','M26,15 H33 V49 H26 Z','M36,20 L43,18 52,47 45,49 Z') {
        $painter.DrawGeometry([System.Windows.Media.Brushes]::White,$null,[System.Windows.Media.Geometry]::Parse($d))
    }
    $painter.Pop()
    $painter.Close()
    $image=[System.Windows.Media.Imaging.RenderTargetBitmap]::new($side,$side,96,96,[System.Windows.Media.PixelFormats]::Pbgra32)
    $image.Render($visual)
    $encoder=[System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($image))
    $data=[IO.MemoryStream]::new()
    $encoder.Save($data)
    return ,$data.ToArray()
}
$sizes = @(16,24,32,48,64,128,256)
$output = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'App\Native.ico')))
try {
    $output.Write([uint16]0)
    $output.Write([uint16]1)
    $output.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    $frames = [Collections.Generic.List[byte[]]]::new()
    foreach($size in $sizes) {
        $bytes=New-BookIconFrame $size
        $frames.Add($bytes)
        $output.Write([byte]($size%256))
        $output.Write([byte]($size%256))
        $output.Write([uint16]0)
        $output.Write([uint16]1)
        $output.Write([uint16]32)
        $output.Write([uint32]$bytes.Length)
        $output.Write([uint32]$offset)
        $offset+=$bytes.Length
    }
    foreach($frame in $frames){$output.Write($frame)}
} finally { $output.Dispose() }
