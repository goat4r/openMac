# Draws OpenMAC's 500 x 250 splash and About picture (original artwork) and saves it as a JPEG.
# Usage: pwsh tools/Make-SplashArt.ps1 [-Version 1.3] [-OutFile src/DZMAC/Resources/OpenMacSplash.jpg]
param(
    # The version is drawn by OpenMAC at run time; pass -Version only for a preview.
    [string]$Version = '',
    [string]$OutFile = (Join-Path $PSScriptRoot '..\src\DZMAC\Resources\OpenMacSplash.jpg')
)

Add-Type -AssemblyName System.Drawing

$width = 500
$height = 250
$bitmap = New-Object System.Drawing.Bitmap $width, $height
$g = [System.Drawing.Graphics]::FromImage($bitmap)
$g.SmoothingMode = 'AntiAlias'
$g.TextRenderingHint = 'AntiAliasGridFit'

# Background: dark teal to navy.
$rect = New-Object System.Drawing.Rectangle 0, 0, $width, $height
$background = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(14, 74, 92)), ([System.Drawing.Color]::FromArgb(10, 22, 48)), 35.0
$g.FillRectangle($background, $rect)

# A small network of nodes on the right: six octets as six linked nodes.
$random = New-Object System.Random 6
$nodes = @()
for ($i = 0; $i -lt 6; $i++) {
    $nodes += [pscustomobject]@{ X = 300 + ($i % 3) * 62 + $random.Next(-8, 9); Y = 50 + [math]::Floor($i / 3) * 78 + $random.Next(-8, 9) }
}
$linePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(90, 120, 220, 230)), 2
foreach ($pair in @(@(0,1),@(1,2),@(0,3),@(1,4),@(2,5),@(3,4),@(4,5),@(0,4),@(2,4))) {
    $a = $nodes[$pair[0]]; $b = $nodes[$pair[1]]
    $g.DrawLine($linePen, [float]$a.X, [float]$a.Y, [float]$b.X, [float]$b.Y)
}
$octets = '02','4F','A1','7C','E3','58'
$nodeFont = New-Object System.Drawing.Font 'Consolas', 10, ([System.Drawing.FontStyle]::Bold)
$center = New-Object System.Drawing.StringFormat
$center.Alignment = 'Center'; $center.LineAlignment = 'Center'
for ($i = 0; $i -lt 6; $i++) {
    $n = $nodes[$i]
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(235, 28, 150, 170))), [float]($n.X - 17), [float]($n.Y - 17), 34, 34)
    $g.DrawEllipse((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, 190, 245, 250)), 1.5), [float]($n.X - 17), [float]($n.Y - 17), 34, 34)
    $g.DrawString($octets[$i], $nodeFont, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF ([float]($n.X - 17)), ([float]($n.Y - 17)), 34, 34), $center)
}

# Title and text on the left.
$titleFont = New-Object System.Drawing.Font 'Segoe UI', 34, ([System.Drawing.FontStyle]::Bold)
$subFont = New-Object System.Drawing.Font 'Segoe UI', 12
$smallFont = New-Object System.Drawing.Font 'Segoe UI', 9
$accent = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(120, 220, 230))
$soft = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(190, 210, 225))
$typographic = [System.Drawing.StringFormat]::GenericTypographic
$g.DrawString('Open', $titleFont, [System.Drawing.Brushes]::White, 26, 58, $typographic)
$openWidth = $g.MeasureString('Open', $titleFont, 400, $typographic).Width
$g.DrawString('MAC', $titleFont, $accent, [float](26 + $openWidth + 2), 58, $typographic)
$g.FillRectangle($accent, 28, 120, 150, 2)
$g.DrawString('Network adapter address changer', $subFont, $soft, 26, 128)
if ($Version) { $g.DrawString("Version $Version", $smallFont, $soft, 27, 158) }
$g.DrawString('Free and open source - github.com/goat4r/openMac', $smallFont, $soft, 27, 214)

$g.Dispose()

$codec = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
$parameters = New-Object System.Drawing.Imaging.EncoderParameters 1
$parameters.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 92L
$OutFile = [System.IO.Path]::GetFullPath($OutFile)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($OutFile)) | Out-Null
$bitmap.Save($OutFile, $codec, $parameters)
$bitmap.Dispose()
Write-Output $OutFile
