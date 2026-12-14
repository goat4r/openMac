# Draws OpenMAC's application icon and the four tray animation frames (original artwork).
# Usage: powershell -File tools/Make-Icons.ps1
param(
    [string]$AppIcon = (Join-Path $PSScriptRoot '..\src\DZMAC\app.ico'),
    [string]$TrayFolder = (Join-Path $PSScriptRoot '..\src\DZMAC\TrayIcons')
)

Add-Type -AssemblyName System.Drawing

$deep = [System.Drawing.Color]::FromArgb(10, 40, 80)
$teal = [System.Drawing.Color]::FromArgb(28, 150, 170)
$pulse = [System.Drawing.Color]::FromArgb(255, 200, 60)

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

# Draws the icon at one size. $highlight: index of the node drawn in the pulse colour (-1 for none).
function New-IconBitmap([int]$size, [int]$highlight = -1) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = [math]::Max(0.5, $size / 32.0)
    $radius = [math]::Max(2, $size / 5.0)
    $body = New-RoundedPath $inset $inset ($size - 2 * $inset) ($size - 2 * $inset) $radius
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $teal, $deep, 45.0
    $g.FillPath($brush, $body)

    # Three linked nodes: top left, top right, bottom centre.
    $nodes = @(
        @((0.30 * $size), (0.33 * $size)),
        @((0.70 * $size), (0.33 * $size)),
        @((0.50 * $size), (0.70 * $size))
    )
    $lineWidth = [math]::Max(1.0, $size / 14.0)
    $linePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(235, 255, 255, 255)), $lineWidth
    foreach ($pair in @(@(0, 1), @(1, 2), @(2, 0))) {
        $a = $nodes[$pair[0]]; $b = $nodes[$pair[1]]
        $g.DrawLine($linePen, [float]$a[0], [float]$a[1], [float]$b[0], [float]$b[1])
    }

    $nodeRadius = [math]::Max(1.6, $size / 8.5)
    for ($i = 0; $i -lt 3; $i++) {
        $n = $nodes[$i]
        $fill = if ($i -eq $highlight) { $pulse } else { [System.Drawing.Color]::White }
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $fill), [float]($n[0] - $nodeRadius), [float]($n[1] - $nodeRadius), [float](2 * $nodeRadius), [float](2 * $nodeRadius))
    }

    $g.Dispose()
    return $bmp
}

# Writes an .ico: sizes below 256 as 32-bit DIBs (readable by every Windows Forms version), 256 as PNG.
function Save-Ico([System.Drawing.Bitmap[]]$images, [string]$path) {
    $entries = @()
    foreach ($img in $images) {
        if ($img.Width -ge 256) {
            $ms = New-Object System.IO.MemoryStream
            $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            $entries += , @($img.Width, $ms.ToArray())
            continue
        }

        $w = $img.Width; $h = $img.Height
        $ms = New-Object System.IO.MemoryStream
        $bw = New-Object System.IO.BinaryWriter $ms
        $bw.Write([int]40); $bw.Write([int]$w); $bw.Write([int]($h * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
        $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
        for ($y = $h - 1; $y -ge 0; $y--) {
            for ($x = 0; $x -lt $w; $x++) {
                $c = $img.GetPixel($x, $y)
                $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
            }
        }
        $maskStride = [int]([math]::Ceiling($w / 32.0) * 4)
        for ($y = $h - 1; $y -ge 0; $y--) {
            $row = New-Object byte[] $maskStride
            for ($x = 0; $x -lt $w; $x++) {
                if ($img.GetPixel($x, $y).A -eq 0) { $row[[math]::Floor($x / 8)] = $row[[math]::Floor($x / 8)] -bor (0x80 -shr ($x % 8)) }
            }
            $bw.Write($row)
        }
        $bw.Flush()
        $entries += , @($w, $ms.ToArray())
    }

    $out = New-Object System.IO.MemoryStream
    $wr = New-Object System.IO.BinaryWriter $out
    $wr.Write([int16]0); $wr.Write([int16]1); $wr.Write([int16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($e in $entries) {
        $dim = if ($e[0] -ge 256) { 0 } else { $e[0] }
        $wr.Write([byte]$dim); $wr.Write([byte]$dim); $wr.Write([byte]0); $wr.Write([byte]0)
        $wr.Write([int16]1); $wr.Write([int16]32); $wr.Write([int]$e[1].Length); $wr.Write([int]$offset)
        $offset += $e[1].Length
    }
    foreach ($e in $entries) { $wr.Write([byte[]]$e[1]) }
    $wr.Flush()
    [System.IO.File]::WriteAllBytes([System.IO.Path]::GetFullPath($path), $out.ToArray())
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
Save-Ico ([System.Drawing.Bitmap[]]($sizes | ForEach-Object { New-IconBitmap $_ })) $AppIcon
Write-Output ([System.IO.Path]::GetFullPath($AppIcon))

# Tray animation: the pulse travels round the three nodes; frame 0 is the resting icon.
for ($frame = 0; $frame -lt 4; $frame++) {
    $highlight = $frame - 1
    $file = Join-Path $TrayFolder "Frame$frame.ico"
    Save-Ico ([System.Drawing.Bitmap[]]@((New-IconBitmap 16 $highlight), (New-IconBitmap 32 $highlight))) $file
    Write-Output ([System.IO.Path]::GetFullPath($file))
}
