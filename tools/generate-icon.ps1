param(
    [string]$OutPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'app.ico')
)

Add-Type -AssemblyName System.Drawing

function New-LogoBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $margin = [Math]::Max(1, [int]($size * 0.04))
    $d = $size - 2 * $margin

    $red = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(232, 17, 35))
    $g.FillEllipse($red, $margin, $margin, $d, $d)
    $red.Dispose()

    $white = [System.Drawing.Brushes]::White

    $barW = [Math]::Max(2, [int]($d * 0.56))
    $barH = [Math]::Max(2, [int]($d * 0.17))
    $barX = $margin + [int](($d - $barW) / 2)
    $barY = $margin + [int]($d * 0.27)

    $stemW = [Math]::Max(2, [int]($d * 0.17))
    $stemH = [Math]::Max(2, [int]($d * 0.47))
    $stemX = $margin + [int](($d - $stemW) / 2)

    $g.FillRectangle($white, $barX, $barY, $barW, $barH)
    $g.FillRectangle($white, $stemX, $barY, $stemW, $stemH)

    $g.Dispose()
    return $bmp
}

# Build a classic 32bpp DIB icon image (BITMAPINFOHEADER + XOR + AND mask).
# Keeping real alpha here preserves transparency in Explorer and the tray.
function Get-DibBytes([System.Drawing.Bitmap]$bmp, [int]$size) {
    $rect = New-Object System.Drawing.Rectangle 0, 0, $size, $size
    $locked = $bmp.LockBits($rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $stride = $locked.Stride
        $pixels = New-Object 'byte[]' ($stride * $size)
        [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $pixels, 0, $pixels.Length)
    }
    finally {
        $bmp.UnlockBits($locked)
    }

    $maskStride = [int]([Math]::Floor(($size + 31) / 32) * 4)
    $xor = New-Object 'byte[]' ($size * $size * 4)
    $mask = New-Object 'byte[]' ($maskStride * $size)

    for ($y = 0; $y -lt $size; $y++) {
        $srcRow = ($size - 1 - $y) * $stride
        [Array]::Copy($pixels, $srcRow, $xor, $y * $size * 4, $size * 4)

        for ($x = 0; $x -lt $size; $x++) {
            $alpha = $pixels[$srcRow + $x * 4 + 3]
            if ($alpha -lt 128) {
                $index = $y * $maskStride + [int]([Math]::Floor($x / 8))
                $mask[$index] = $mask[$index] -bor (1 -shl (7 - ($x % 8)))
            }
        }
    }

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([UInt32]40)                      # biSize
    $bw.Write([Int32]$size)                    # biWidth
    $bw.Write([Int32]($size * 2))              # biHeight (XOR + AND)
    $bw.Write([UInt16]1)                       # biPlanes
    $bw.Write([UInt16]32)                      # biBitCount
    $bw.Write([UInt32]0)                       # biCompression
    $bw.Write([UInt32]($xor.Length + $mask.Length))
    $bw.Write([Int32]0)                        # biXPelsPerMeter
    $bw.Write([Int32]0)                        # biYPelsPerMeter
    $bw.Write([UInt32]0)                       # biClrUsed
    $bw.Write([UInt32]0)                       # biClrImportant
    $bw.Write($xor)
    $bw.Write($mask)
    $bw.Flush()
    $bytes = $ms.ToArray()
    $bw.Dispose()
    $ms.Dispose()
    # The leading comma prevents PowerShell from unrolling the byte[] on return.
    return ,$bytes
}

$entries = New-Object System.Collections.Generic.List[object]

foreach ($size in @(16, 24, 32, 48, 64)) {
    $bmp = New-LogoBitmap $size
    $data = Get-DibBytes $bmp $size
    $bmp.Dispose()
    $entries.Add([PSCustomObject]@{ Width = $size; Height = $size; Data = $data })
}

# 256x256 as PNG (keeps the file smaller); PNG also preserves alpha.
$bmp256 = New-LogoBitmap 256
$ms256 = New-Object System.IO.MemoryStream
$bmp256.Save($ms256, [System.Drawing.Imaging.ImageFormat]::Png)
$png256 = $ms256.ToArray()
$ms256.Dispose()
$bmp256.Dispose()
$entries.Add([PSCustomObject]@{ Width = 0; Height = 0; Data = $png256 })

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $out

$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$entries.Count)

$offset = 6 + 16 * $entries.Count
foreach ($entry in $entries) {
    $writer.Write([Byte]$entry.Width)
    $writer.Write([Byte]$entry.Height)
    $writer.Write([Byte]0)
    $writer.Write([Byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$entry.Data.Length)
    $writer.Write([UInt32]$offset)
    $offset += $entry.Data.Length
}

foreach ($entry in $entries) {
    $writer.Write([byte[]]$entry.Data)
}

$writer.Flush()
$bytes = $out.ToArray()
$writer.Dispose()
$out.Dispose()

[System.IO.File]::WriteAllBytes($OutPath, $bytes)
Write-Output ("Generated " + $OutPath + " (" + $bytes.Length + " bytes, " + $entries.Count + " sizes)")
