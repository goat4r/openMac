param(
    [Parameter(Mandatory=$true)][string]$Application,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$BannerOutput,
    [string]$DialogOutput,
    [string]$Icon
)
$ErrorActionPreference='Stop'
# Every picture made here comes from OpenMAC's own application icon (drawn by tools/Make-Icons.ps1), so the setup always matches the app.
if (-not $Icon) { $Icon = Join-Path (Split-Path -Parent $MyInvocation.MyCommand.Path) '..\src\DZMAC\app.ico' }
$Icon=(Resolve-Path -LiteralPath $Icon).Path
Add-Type -AssemblyName System.Drawing
$version=[Diagnostics.FileVersionInfo]::GetVersionInfo($Application).FileVersion
if (-not $version) { throw 'OpenMAC file version is unavailable.' }
$headerBlue=[Drawing.Color]::FromArgb(102,153,255)
$bitmap=New-Object Drawing.Bitmap 496,56,([Drawing.Imaging.PixelFormat]::Format24bppRgb)
$graphics=[Drawing.Graphics]::FromImage($bitmap)
# Header panel: bold Arial, a 15 px title and a 12 px subtitle (11.25 pt and 9 pt at 96 DPI).
$title=New-Object Drawing.Font 'Arial',15,([Drawing.FontStyle]::Bold),([Drawing.GraphicsUnit]::Pixel)
$subtitle=New-Object Drawing.Font 'Arial',12,([Drawing.FontStyle]::Bold),([Drawing.GraphicsUnit]::Pixel)
$layout=[Drawing.StringFormat]::GenericTypographic
$iconFile=New-Object Drawing.Icon $Icon,48,48
$markImage=$iconFile.ToBitmap()
try {
    if ($markImage.Width -ne 48 -or $markImage.Height -ne 48) { throw 'The OpenMAC icon has no 48 x 48 frame.' }
    $graphics.Clear($headerBlue)
    $graphics.TextRenderingHint=[Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    # Title at (8,10) and subtitle at (9,33).
    $graphics.DrawString('OpenMAC',$title,[Drawing.Brushes]::White,[single]8,[single]10,$layout)
    $graphics.DrawString(('Version '+$version),$subtitle,[Drawing.Brushes]::White,[single]9,[single]33,$layout)
    # The 48 x 48 icon frame is drawn unscaled at the right edge.
    $graphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $graphics.DrawImage($markImage,(New-Object Drawing.Rectangle 446,4,48,48),(New-Object Drawing.Rectangle 0,0,48,48),[Drawing.GraphicsUnit]::Pixel)
    $bitmap.Save($Output,[Drawing.Imaging.ImageFormat]::Bmp)

    # The standard pages (licence, folder, options, progress) show the same icon on WiX's 493 x 58 white banner.
    if ($BannerOutput) {
        $banner=New-Object Drawing.Bitmap 493,58,([Drawing.Imaging.PixelFormat]::Format24bppRgb)
        try {
            $bannerGraphics=[Drawing.Graphics]::FromImage($banner)
            try {
                $bannerGraphics.Clear([Drawing.Color]::White)
                $bannerGraphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
                $bannerGraphics.DrawImage($markImage,(New-Object Drawing.Rectangle 441,5,48,48),(New-Object Drawing.Rectangle 0,0,48,48),[Drawing.GraphicsUnit]::Pixel)
            } finally { $bannerGraphics.Dispose() }
            $banner.Save($BannerOutput,[Drawing.Imaging.ImageFormat]::Bmp)
        } finally { $banner.Dispose() }
    }

    # WiX's 493 x 312 side picture (maintenance, interrupted and failed pages): a header-blue panel with the 256 px icon and the name.
    if ($DialogOutput) {
        $icoBytes=[IO.File]::ReadAllBytes($Icon)
        $frameStream=$null
        for ($i=0; $i -lt [BitConverter]::ToUInt16($icoBytes,4); $i++) {
            $entry=6+16*$i
            if ($icoBytes[$entry] -eq 0) {
                $length=[int][BitConverter]::ToUInt32($icoBytes,$entry+8)
                $offset=[int][BitConverter]::ToUInt32($icoBytes,$entry+12)
                $frameStream=New-Object IO.MemoryStream (,([byte[]]$icoBytes[$offset..($offset+$length-1)]))
            }
        }
        if (-not $frameStream) { throw 'The OpenMAC icon has no 256 x 256 frame.' }
        $large=[Drawing.Image]::FromStream($frameStream)
        $centre=New-Object Drawing.StringFormat
        $centre.Alignment=[Drawing.StringAlignment]::Center
        $panelBrush=New-Object Drawing.SolidBrush $headerBlue
        $dialog=New-Object Drawing.Bitmap 493,312,([Drawing.Imaging.PixelFormat]::Format24bppRgb)
        try {
            $dialogGraphics=[Drawing.Graphics]::FromImage($dialog)
            try {
                $dialogGraphics.Clear([Drawing.Color]::White)
                $dialogGraphics.FillRectangle($panelBrush,0,0,164,312)
                $dialogGraphics.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
                $dialogGraphics.InterpolationMode=[Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $dialogGraphics.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                $dialogGraphics.DrawImage($large,(New-Object Drawing.Rectangle 32,70,100,100))
                $dialogGraphics.TextRenderingHint=[Drawing.Text.TextRenderingHint]::AntiAliasGridFit
                $dialogGraphics.DrawString('OpenMAC',$title,[Drawing.Brushes]::White,(New-Object Drawing.RectangleF 0,184,164,24),$centre)
            } finally { $dialogGraphics.Dispose() }
            $dialog.Save($DialogOutput,[Drawing.Imaging.ImageFormat]::Bmp)
        } finally { $dialog.Dispose(); $panelBrush.Dispose(); $centre.Dispose(); $large.Dispose(); $frameStream.Dispose() }
    }
} finally {
    $markImage.Dispose(); $iconFile.Dispose(); $layout.Dispose(); $subtitle.Dispose(); $title.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
