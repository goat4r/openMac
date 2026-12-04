param(
    [Parameter(Mandatory=$true)][string]$Application,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Mark
)
$ErrorActionPreference='Stop'
if (-not $Mark) { $Mark = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) 'Artwork\TmacHeaderMark.bmp' }
Add-Type -AssemblyName System.Drawing
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo($Application).FileVersion
if (-not $version) { throw 'OpenMAC file version is unavailable.' }
$bitmap=New-Object Drawing.Bitmap 496,56,([Drawing.Imaging.PixelFormat]::Format24bppRgb)
$graphics=[Drawing.Graphics]::FromImage($bitmap)
# Technitium Installer v4.4 Head panel: Arial bold 11.25 pt and 9 pt labels (15 px and 12 px at 96 DPI).
$title=New-Object Drawing.Font 'Arial',15,([Drawing.FontStyle]::Bold),([Drawing.GraphicsUnit]::Pixel)
$subtitle=New-Object Drawing.Font 'Arial',12,([Drawing.FontStyle]::Bold),([Drawing.GraphicsUnit]::Pixel)
$layout=[Drawing.StringFormat]::GenericTypographic
$markImage=New-Object Drawing.Bitmap $Mark
try {
    # Head BackColor &H00FF9966& (RGB 102,153,255), the same fill as the mark's own background.
    $graphics.Clear([Drawing.Color]::FromArgb(102,153,255))
    $graphics.TextRenderingHint=[Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    # lHead (120,150 twips) and lSubHead (140,500 twips) positions from the original form.
    $graphics.DrawString('OpenMAC',$title,[Drawing.Brushes]::White,[single]8,[single]10,$layout)
    $graphics.DrawString(('Version '+$version),$subtitle,[Drawing.Brushes]::White,[single]9,[single]33,$layout)
    # Image2 (6690,60 twips, 48 x 48 pixels) is drawn unscaled.
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $graphics.DrawImage($markImage,(New-Object Drawing.Rectangle 446,4,48,48),(New-Object Drawing.Rectangle 0,0,48,48),[Drawing.GraphicsUnit]::Pixel)
    $bitmap.Save($Output,[Drawing.Imaging.ImageFormat]::Bmp)
} finally {
    $markImage.Dispose(); $layout.Dispose(); $subtitle.Dispose(); $title.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
