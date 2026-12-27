Add-Type -AssemblyName System.Drawing
function Confirm-PageNumber([string]$Screenshot,[int]$Expected) {
    $path = (Resolve-Path -LiteralPath $Screenshot).Path
    $image = [System.Drawing.Bitmap]::new($path)
    try {
        $digits = @('111101101101111','010110010010111','111001111100111',
            '111001111001111','101101111001001','111100111001111',
            '111100111101111','111001001001001','111101111101111','111101111001111')
        $scale = [Math]::Min($image.Width / 720, $image.Height / 1024)
        $left = ($image.Width - 720 * $scale)/2
        $top = ($image.Height - 1024 * $scale)/2
        $actual = ''
        foreach ($digit in 0..2) {
            $bits = ''
            foreach ($cell in 0..14) {
                $x = $left + (96 + ($digit*4 + ($cell % 3) + .5)*48)*$scale
                $y = $top + (392 + ([Math]::Floor($cell / 3) + .5)*48)*$scale
                if ($image.GetPixel([int]$x,[int]$y).R -lt 130) { $bits += '1' } else { $bits += '0' }
            }
            $num = [Array]::IndexOf($digits,$bits)
            if ($num -lt 0) { throw "Unrecognized digit in $Screenshot" }
            $actual += $num.ToString()
        }
        if ([int]$actual -ne $Expected) { throw "$Screenshot expected $Expected, got $actual" }
        "PASS $Screenshot    $actual"
    } finally { $image.Dispose() }
}
