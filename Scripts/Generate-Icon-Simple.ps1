# Простой генератор иконки через .NET
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Drawing.Common

$icoPath = "C:\TaskbarHardwareMonitor\Resources\app.ico"
$sizes = @(16, 24, 32, 48, 256)

function Create-IconBitmap {
    param([int]$size)
    
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    
    # Squircle ~88% площади
    $pad = $size * 0.06
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, $size - $pad * 2, $size - $pad * 2)
    $radius = $size * 0.18
    
    # Путь скруглённого квадрата
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    
    # Тёмно-синий градиент
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 30, 58, 138),
        [System.Drawing.Color]::FromArgb(255, 15, 23, 42),
        [System.Drawing.Drawing2D.LinearGradientMode]::Vertical
    )
    $g.FillPath($brush, $path)
    
    # Голубая обводка
    $borderWidth = [Math]::Max(1.0, 2.0 * ($size / 32.0))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 56, 189, 248), $borderWidth)
    $g.DrawPath($borderPen, $path)
    
    # Внутренний контур микрочипа
    $chipPad = $size * 0.22
    $chipRect = New-Object System.Drawing.RectangleF($chipPad, $chipPad, $size - $chipPad * 2, $size - $chipPad * 2)
    $chipRadius = $size * 0.06
    
    $chipPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $cd = $chipRadius * 2
    $chipPath.AddArc($chipRect.X, $chipRect.Y, $cd, $cd, 180, 90)
    $chipPath.AddArc($chipRect.Right - $cd, $chipRect.Y, $cd, $cd, 270, 90)
    $chipPath.AddArc($chipRect.Right - $cd, $chipRect.Bottom - $cd, $cd, $cd, 0, 90)
    $chipPath.AddArc($chipRect.X, $chipRect.Bottom - $cd, $cd, $cd, 90, 90)
    $chipPath.CloseFigure()
    
    $chipPenWidth = [Math]::Max(1.5, 3.0 * ($size / 32.0))
    $chipPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 56, 189, 248), $chipPenWidth)
    $g.DrawPath($chipPen, $chipPath)
    
    # Ножки микрочипа
    $pinBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 56, 189, 248))
    $pinW = [Math]::Max(1.5, 4.0 * ($size / 32.0))
    $pinH = [Math]::Max(2.0, 6.0 * ($size / 32.0))
    $pinCount = if ($size -ge 48) { 3 } elseif ($size -ge 24) { 2 } else { 1 }
    
    for ($p = 0; $p -lt $pinCount; $p++) {
        $frac = ($p + 1.0) / ($pinCount + 1)
        $px = $chipRect.X + $chipRect.Width * $frac - $pinW / 2
        $g.FillRectangle($pinBrush, $px, $chipRect.Y - $pinH, $pinW, $pinH)
        $g.FillRectangle($pinBrush, $px, $chipRect.Bottom, $pinW, $pinH)
        $py = $chipRect.Y + $chipRect.Height * $frac - $pinW / 2
        $g.FillRectangle($pinBrush, $chipRect.X - $pinH, $py, $pinH, $pinW)
        $g.FillRectangle($pinBrush, $chipRect.Right, $py, $pinH, $pinW)
    }
    
    # Белая линия пульса
    $pulseWidth = [Math]::Max(2.0, 2.5 * ($size / 32.0))
    $pulsePen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $pulseWidth)
    $pulsePen.StartCap = 'Round'
    $pulsePen.EndCap = 'Round'
    $pulsePen.LineJoin = 'Round'
    
    $pts = @(
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.05, $chipRect.Y + $chipRect.Height * 0.50)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.25, $chipRect.Y + $chipRect.Height * 0.50)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.38, $chipRect.Y + $chipRect.Height * 0.18)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.50, $chipRect.Y + $chipRect.Height * 0.82)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.62, $chipRect.Y + $chipRect.Height * 0.35)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.75, $chipRect.Y + $chipRect.Height * 0.50)),
        (New-Object System.Drawing.PointF($chipRect.X + $chipRect.Width * 0.95, $chipRect.Y + $chipRect.Height * 0.50))
    )
    $g.DrawLines($pulsePen, $pts)
    
    $g.Dispose()
    return $bmp
}

# Генерация PNG для каждого размера
$pngList = @()
foreach ($sz in $sizes) {
    $bmp = Create-IconBitmap -size $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngList += ,($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
    Write-Host "Generated ${sz}x${sz}"
}

# Создание ICO файла
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)

# ICONDIR
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$headerSize = 6 + (16 * $sizes.Count)
$offset = $headerSize

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngList[$i]
    $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz }))
    $bw.Write([byte]$(if ($sz -ge 256) { 0 } else { $sz }))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $bw.Write($pngList[$i])
}

$bw.Flush()
$bw.Dispose()
$fs.Dispose()

Write-Host "`nSuccessfully generated: $icoPath"
Write-Host "File size: $((Get-Item $icoPath).Length) bytes"
