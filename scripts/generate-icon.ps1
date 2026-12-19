# Deterministic multi-size Tessel.ico generator (PowerShell 5.1 compatible, zero external tools).
# Generates 6 frames: 16, 24, 32, 48, 64 (32-bit BGRA DIB + 1-bpp AND mask) and 256 (PNG).

param(
    [string]$OutputPath
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $repoRoot "src\Tessel.App\Assets\Tessel.ico"
}
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $diameter = $Radius * 2.0
    if ($diameter -le 0.01) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }

    if ($diameter -gt $Width) { $diameter = $Width }
    if ($diameter -gt $Height) { $diameter = $Height }

    $path.AddArc($X, $Y, $diameter, $diameter, 180, 90)
    $path.AddArc($X + $Width - $diameter, $Y, $diameter, $diameter, 270, 90)
    $path.AddArc($X + $Width - $diameter, $Y + $Height - $diameter, $diameter, $diameter, 0, 90)
    $path.AddArc($X, $Y + $Height - $diameter, $diameter, $diameter, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-TesselIconBitmap {
    param([int]$Size)

    $bitmap = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.Clear([System.Drawing.Color]::Transparent)

        $scale = [float]$Size / 32.0
        $graphics.ScaleTransform($scale, $scale)

        # Palette matching ObsidianTheme.xaml and Tessel.svg
        $substrateColor = [System.Drawing.ColorTranslator]::FromHtml("#0E1014")
        $hairlineColor  = [System.Drawing.ColorTranslator]::FromHtml("#262B36")
        $cardColor      = [System.Drawing.ColorTranslator]::FromHtml("#161920")
        $cyanColor      = [System.Drawing.ColorTranslator]::FromHtml("#38BDF8")
        $innerDieColor  = [System.Drawing.ColorTranslator]::FromHtml("#1E3A4C")
        $indigoColor    = [System.Drawing.ColorTranslator]::FromHtml("#818CF8")

        $substrateBrush = New-Object System.Drawing.SolidBrush($substrateColor)
        $hairlinePen    = New-Object System.Drawing.Pen($hairlineColor, 1.5)
        $cardBrush      = New-Object System.Drawing.SolidBrush($cardColor)
        $cyanPen        = New-Object System.Drawing.Pen($cyanColor, 1.4)
        $innerDieBrush  = New-Object System.Drawing.SolidBrush($innerDieColor)
        $cyanBrush      = New-Object System.Drawing.SolidBrush($cyanColor)
        $indigoBrush    = New-Object System.Drawing.SolidBrush($indigoColor)

        try {
            # 1. Outer Substrate Frame: (1, 1, 30, 30, rx=6)
            $outerPath = New-RoundedRectPath -X 1.0 -Y 1.0 -Width 30.0 -Height 30.0 -Radius 6.0
            try {
                $graphics.FillPath($substrateBrush, $outerPath)
                $graphics.DrawPath($hairlinePen, $outerPath)
            }
            finally {
                $outerPath.Dispose()
            }

            # 2. Left Tall Die Tile: (5, 5, 10, 22, rx=2.2)
            $leftTilePath = New-RoundedRectPath -X 5.0 -Y 5.0 -Width 10.0 -Height 22.0 -Radius 2.2
            try {
                $graphics.FillPath($cardBrush, $leftTilePath)
                $graphics.DrawPath($cyanPen, $leftTilePath)
            }
            finally {
                $leftTilePath.Dispose()
            }

            # 2b. Inner Silicon-Die Accent: (7.5, 8, 5, 16, rx=1.0)
            $innerPath = New-RoundedRectPath -X 7.5 -Y 8.0 -Width 5.0 -Height 16.0 -Radius 1.0
            try {
                $graphics.FillPath($innerDieBrush, $innerPath)
            }
            finally {
                $innerPath.Dispose()
            }

            # 3. Top-Right Primary Accent Tile: (17, 5, 10, 10, rx=2.2)
            $topRightPath = New-RoundedRectPath -X 17.0 -Y 5.0 -Width 10.0 -Height 10.0 -Radius 2.2
            try {
                $graphics.FillPath($cyanBrush, $topRightPath)
            }
            finally {
                $topRightPath.Dispose()
            }

            # 4. Bottom-Right Secondary Accent Tile: (17, 17, 10, 10, rx=2.2)
            $bottomRightPath = New-RoundedRectPath -X 17.0 -Y 17.0 -Width 10.0 -Height 10.0 -Radius 2.2
            try {
                $graphics.FillPath($indigoBrush, $bottomRightPath)
            }
            finally {
                $bottomRightPath.Dispose()
            }
        }
        finally {
            $substrateBrush.Dispose()
            $hairlinePen.Dispose()
            $cardBrush.Dispose()
            $cyanPen.Dispose()
            $innerDieBrush.Dispose()
            $cyanBrush.Dispose()
            $indigoBrush.Dispose()
        }
    }
    finally {
        $graphics.Dispose()
    }

    return $bitmap
}

function ConvertTo-DibFrameBytes {
    param([System.Drawing.Bitmap]$Bitmap)

    $width = $Bitmap.Width
    $height = $Bitmap.Height

    $rect = New-Object System.Drawing.Rectangle(0, 0, $width, $height)
    $bmpData = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $pixelByteCount = $width * $height * 4
        $rawPixels = New-Object byte[] $pixelByteCount
        $stride = $bmpData.Stride
        for ($y = 0; $y -lt $height; $y++) {
            $srcPtr = [IntPtr]($bmpData.Scan0.ToInt64() + ($y * $stride))
            [System.Runtime.InteropServices.Marshal]::Copy($srcPtr, $rawPixels, $y * $width * 4, $width * 4)
        }
    }
    finally {
        $Bitmap.UnlockBits($bmpData)
    }

    $andStride = [int]([Math]::Floor(($width + 31) / 32) * 4)
    $andMaskSize = $andStride * $height
    $xorSize = $width * $height * 4

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    try {
        # BITMAPINFOHEADER (40 bytes)
        $bw.Write([UInt32]40)                 # biSize
        $bw.Write([Int32]$width)              # biWidth
        $bw.Write([Int32]($height * 2))       # biHeight (XOR + AND)
        $bw.Write([UInt16]1)                  # biPlanes
        $bw.Write([UInt16]32)                 # biBitCount
        $bw.Write([UInt32]0)                  # biCompression (BI_RGB)
        $bw.Write([UInt32]$xorSize)           # biSizeImage
        $bw.Write([Int32]0)                   # biXPelsPerMeter
        $bw.Write([Int32]0)                   # biYPelsPerMeter
        $bw.Write([UInt32]0)                  # biClrUsed
        $bw.Write([UInt32]0)                  # biClrImportant

        # Bottom-up BGRA XOR pixels
        $andMask = New-Object byte[] $andMaskSize
        for ($row = 0; $row -lt $height; $row++) {
            $srcY = $height - 1 - $row
            $srcRowOffset = $srcY * $width * 4
            $bw.Write($rawPixels, $srcRowOffset, $width * 4)

            $andRowOffset = $row * $andStride
            for ($x = 0; $x -lt $width; $x++) {
                $alpha = $rawPixels[$srcRowOffset + ($x * 4) + 3]
                if ($alpha -eq 0) {
                    $byteIndex = $andRowOffset + [int][Math]::Floor($x / 8)
                    $bitMask = [byte](0x80 -shr ($x % 8))
                    $andMask[$byteIndex] = [byte]($andMask[$byteIndex] -bor $bitMask)
                }
            }
        }

        $bw.Write($andMask)
        $bw.Flush()
        return ,$ms.ToArray()
    }
    finally {
        $bw.Dispose()
        $ms.Dispose()
    }
}

function ConvertTo-PngFrameBytes {
    param([System.Drawing.Bitmap]$Bitmap)

    $ms = New-Object System.IO.MemoryStream
    try {
        $Bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return ,$ms.ToArray()
    }
    finally {
        $ms.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 256)
$frames = New-Object System.Collections.ArrayList

foreach ($size in $sizes) {
    $bmp = Render-TesselIconBitmap -Size $size
    try {
        if ($size -eq 256) {
            $payload = ConvertTo-PngFrameBytes -Bitmap $bmp
        }
        else {
            $payload = ConvertTo-DibFrameBytes -Bitmap $bmp
        }

        $entry = New-Object PSObject -Property @{
            Size    = $size
            Payload = $payload
        }
        [void]$frames.Add($entry)
    }
    finally {
        $bmp.Dispose()
    }
}

$outDir = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$outStream = [System.IO.File]::Create($OutputPath)
$writer = New-Object System.IO.BinaryWriter($outStream)
try {
    # ICONDIR header (6 bytes)
    $writer.Write([UInt16]0)                 # idReserved
    $writer.Write([UInt16]1)                 # idType (1 = ICO)
    $writer.Write([UInt16]$frames.Count)     # idCount

    # Compute data offsets after ICONDIR (6) + N * ICONDIRENTRY (16)
    $currentOffset = [UInt32](6 + ($frames.Count * 16))
    foreach ($frame in $frames) {
        $dimByte = if ($frame.Size -ge 256) { [byte]0 } else { [byte]$frame.Size }
        $byteCount = [UInt32]$frame.Payload.Length

        $writer.Write($dimByte)              # bWidth
        $writer.Write($dimByte)              # bHeight
        $writer.Write([byte]0)               # bColorCount
        $writer.Write([byte]0)               # bReserved
        $writer.Write([UInt16]1)             # wPlanes
        $writer.Write([UInt16]32)            # wBitCount
        $writer.Write($byteCount)            # dwBytesInRes
        $writer.Write($currentOffset)        # dwImageOffset

        $currentOffset += $byteCount
    }

    foreach ($frame in $frames) {
        [byte[]]$payloadBytes = $frame.Payload
        $writer.Write($payloadBytes, 0, $payloadBytes.Length)
    }

    $writer.Flush()
}
finally {
    $writer.Dispose()
    $outStream.Dispose()
}

$fileInfo = Get-Item $OutputPath
Write-Host ("Generated {0} ({1} bytes, {2} frames: {3})" -f $OutputPath, $fileInfo.Length, $frames.Count, ($sizes -join ", "))
