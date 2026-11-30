# Скрипт генерации иконки приложения TaskbarHardwareMonitor
# Все координаты строго в долях от size, графика вписывается в 0..size
Add-Type -AssemblyName System.Drawing

$resDir = "C:\TaskbarHardwareMonitor\Resources"
if (-not (Test-Path $resDir)) {
    New-Item -ItemType Directory -Path $resDir -Force | Out-Null
}

function Draw-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Базовая сетка: все координаты в долях от size
    $s = [float]$size
    
    # Отступ от краёв холста (8% от размера)
    $pad = $s * 0.08
    
    # Размер скруглённого квадрата (squircle)
    $box = $s - $pad * 2
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $box, $box)
    
    # Радиус скругления (~18% от размера)
    $radius = $s * 0.18

    # Путь скруглённого квадрата
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    # Плотный тёмно-синий градиент (#1E3A8A → #0F172A)
    $gradientBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 30, 58, 138),
        [System.Drawing.Color]::FromArgb(255, 15, 23, 42),
        [System.Drawing.Drawing2D.LinearGradientMode]::Vertical
    )
    $g.FillPath($gradientBrush, $path)

    # Яркая голубая обводка (#38BDF8): толщина 6% от размера, минимум 1.5px
    $borderWidth = [Math]::Max(1.5, $s * 0.06)
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 56, 189, 248), $borderWidth)
    $g.DrawPath($borderPen, $path)

    # Белая линия пульса (#FFFFFF) по центру
    # Область пульса: от pad + box * 0.2 до pad + box * 0.8
    $pulseLeft = $pad + $box * 0.2
    $pulseRight = $pad + $box * 0.8
    $pulseCenterY = $s * 0.5
    
    # Толщина линии пульса: 9% от размера, минимум 2px
    $pulseWidth = [Math]::Max(2.0, $s * 0.09)
    $pulsePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $pulseWidth)
    $pulsePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pulsePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pulsePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    # Амплитуда пульса
    $pulseHeight = $box * 0.3

    # 6 точек спарклайна пульса — вычисляем координаты заранее
    $pulseWidth2 = $pulseRight - $pulseLeft
    $x1 = $pulseLeft
    $y1 = $pulseCenterY
    $x2 = $pulseLeft + $pulseWidth2 * 0.2
    $y2 = $pulseCenterY
    $x3 = $pulseLeft + $pulseWidth2 * 0.35
    $y3 = $pulseCenterY - $pulseHeight
    $x4 = $pulseLeft + $pulseWidth2 * 0.5
    $y4 = $pulseCenterY + $pulseHeight
    $x5 = $pulseLeft + $pulseWidth2 * 0.65
    $y5 = $pulseCenterY - $pulseHeight * 0.5
    $x6 = $pulseRight
    $y6 = $pulseCenterY

    $pts = @(
        (New-Object System.Drawing.PointF([float]$x1, [float]$y1)),
        (New-Object System.Drawing.PointF([float]$x2, [float]$y2)),
        (New-Object System.Drawing.PointF([float]$x3, [float]$y3)),
        (New-Object System.Drawing.PointF([float]$x4, [float]$y4)),
        (New-Object System.Drawing.PointF([float]$x5, [float]$y5)),
        (New-Object System.Drawing.PointF([float]$x6, [float]$y6))
    )

    $g.DrawLines($pulsePen, $pts)

    $g.Dispose()
    $gradientBrush.Dispose()
    return $bmp
}

# Размеры: 16, 24, 32, 48, 64, 256
$sizes = @(16, 24, 32, 48, 64, 256)
$pngDataList = [System.Collections.Generic.List[byte[]]]::new()

foreach ($sz in $sizes) {
    $bmp = Draw-IconBitmap -size $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngDataList.Add($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
    Write-Host "Generated ${sz}x${sz}"
}

$icoPath = "C:\TaskbarHardwareMonitor\Resources\app.ico"
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR header (6 bytes)
$bw.Write([uint16]0)          # Reserved
$bw.Write([uint16]1)          # Type = ICO
$bw.Write([uint16]$sizes.Count) # Image Count

$headerSize = 6 + (16 * $sizes.Count)
$offset = $headerSize

# ICONDIRENTRY entries (16 bytes each)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngDataList[$i]
    
    $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz })) # Width
    $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz })) # Height
    $bw.Write([byte]0)          # ColorCount
    $bw.Write([byte]0)          # Reserved
    $bw.Write([uint16]1)        # Planes
    $bw.Write([uint16]32)       # BitCount
    $bw.Write([uint32]$data.Length) # BytesInRes
    $bw.Write([uint32]$offset)  # ImageOffset

    $offset += $data.Length
}

# Image data (PNG bytes)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write($pngDataList[$i])
}

$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Host "`nSuccessfully generated: $icoPath"
Write-Host "File size: $((Get-Item $icoPath).Length) bytes"
