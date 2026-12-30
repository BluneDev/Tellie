# Draws the Tellie logo (a "t" with a live dot on a smooth-cornered gradient tile) and writes
# src/Tellie.App/Resources/logo.png and tellie.ico, plus the Android icons and TV banner. Run from anywhere: powershell -File tools/make-logo.ps1
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) "src\Tellie.App\Resources"

function New-Point($x, $y) { New-Object Drawing.PointF $x, $y }

# Superellipse: the smooth-cornered tile modern app icons use.
function New-Squircle([float]$centre, [float]$radius, [float]$n) {
    $points = for ($i = 0; $i -lt 360; $i++) {
        $t = $i * [Math]::PI / 180
        $c = [Math]::Cos($t); $s = [Math]::Sin($t)
        New-Point ($centre + $radius * [Math]::Sign($c) * [Math]::Pow([Math]::Abs($c), 2 / $n)) `
                  ($centre + $radius * [Math]::Sign($s) * [Math]::Pow([Math]::Abs($s), 2 / $n))
    }
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddPolygon([Drawing.PointF[]]$points)
    return $path
}

# Everything is drawn on a 256 x 256 grid and scaled. Small sizes get a heavier stroke.
function New-Logo([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.PixelOffsetMode = "HighQuality"
    $g.ScaleTransform($size / 256.0, $size / 256.0)

    $gradient = New-Object Drawing.Drawing2D.LinearGradientBrush (
        (New-Point 0 0), (New-Point 256 256),
        [Drawing.ColorTranslator]::FromHtml("#8B5CF6"), [Drawing.ColorTranslator]::FromHtml("#EC4899"))
    $g.FillPath($gradient, (New-Squircle 128 124 4.6))

    $width = 30; $dot = 18
    if ($size -le 32) { $width = 36; $dot = 22 }
    Add-Glyph $g $width $dot

    $g.Dispose()
    return $bmp
}

# The "t" and its dot, on the same 256 x 256 grid.
function Add-Glyph($g, [int]$width, [int]$dot, $ink = [Drawing.Color]::White) {
    $pen = New-Object Drawing.Pen $ink, $width
    $pen.StartCap = "Round"; $pen.EndCap = "Round"; $pen.LineJoin = "Round"
    $stem = New-Object Drawing.Drawing2D.GraphicsPath
    $stem.AddLine((New-Point 108 58), (New-Point 108 158))
    $stem.AddArc(108, 118, 80, 80, 180, -90)
    $stem.AddLine((New-Point 148 198), (New-Point 160 198))
    $g.DrawPath($pen, $stem)
    $g.DrawLine($pen, 74, 102, 160, 102)
    $g.FillEllipse((New-Object Drawing.SolidBrush $ink), 182 - $dot, 68 - $dot, 2 * $dot, 2 * $dot)
}

# The Android TV banner, the rectangular tile on a box's home screen: the gradient edge to edge with a large "t".
function New-Banner {
    $bmp = New-Object Drawing.Bitmap 640, 360, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.PixelOffsetMode = "HighQuality"
    $gradient = New-Object Drawing.Drawing2D.LinearGradientBrush (
        (New-Point 0 0), (New-Point 640 360),
        [Drawing.ColorTranslator]::FromHtml("#8B5CF6"), [Drawing.ColorTranslator]::FromHtml("#EC4899"))
    $g.FillRectangle($gradient, 0, 0, 640, 360)
    # 1.6 x the grid, centred on the glyph (129.5, 128): the "t" takes about three quarters of the height.
    $g.TranslateTransform(320 - 129.5 * 1.6, 180 - 128 * 1.6)
    $g.ScaleTransform(1.6, 1.6)
    Add-Glyph $g 30 18
    $g.Dispose()
    return $bmp
}

# The "t" enlarged about its own middle (129.5, 128) and put in the middle of a canvas of the given size.
function Add-LargeGlyph($g, [float]$size, [float]$scale) {
    $g.TranslateTransform($size / 2 - 129.5 * $scale, $size / 2 - 128 * $scale)
    $g.ScaleTransform($scale, $scale)
    Add-Glyph $g 30 18
}

# The Android app icon: a larger "t" than the desktop logo's. The adaptive foreground is 108dp at 4x, of which a launcher
# shows the middle 72dp (288px); 1.42 keeps the dot inside a round mask. The mipmaps are for before Android 8.
function New-AndroidForeground {
    $bmp = New-Object Drawing.Bitmap 432, 432, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.PixelOffsetMode = "HighQuality"
    Add-LargeGlyph $g 432 1.42
    $g.Dispose()
    return $bmp
}

function New-AndroidIcon([int]$size) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.PixelOffsetMode = "HighQuality"
    $g.ScaleTransform($size / 256.0, $size / 256.0)
    $gradient = New-Object Drawing.Drawing2D.LinearGradientBrush (
        (New-Point 0 0), (New-Point 256 256),
        [Drawing.ColorTranslator]::FromHtml("#8B5CF6"), [Drawing.ColorTranslator]::FromHtml("#EC4899"))
    $g.FillPath($gradient, (New-Squircle 128 124 4.6))
    Add-LargeGlyph $g 256 1.25
    $g.Dispose()
    return $bmp
}

# The logo inside the app takes the theme's colour: one picture a theme, named as the theme is (ThemeLogo.cs has the same
# names). Purple's is the app's own purple to pink. The desktop, taskbar and TV home screen icons further down do not change. Name: top left, bottom right, the "t".
$themes = [ordered]@{
    purple = "#8B5CF6", "#EC4899", "#FFFFFF"; blue = "#6FA0FF", "#1D4ED8", "#FFFFFF"; green = "#3DD69A", "#087A52", "#FFFFFF"
    red = "#FF6B6B", "#B91C1C", "#FFFFFF"; black = "#3A3D46", "#050506", "#FFFFFF"; white = "#FFFFFF", "#E3E8F2", "#1D4ED8"
    slate = "#8494AD", "#46556B", "#FFFFFF"; midnight = "#34407A", "#0D1230", "#C4B5FD"; ocean = "#2BD4EE", "#0B6685", "#FFFFFF"
    neon = "#FF7FD0", "#8B1FC0", "#FFFFFF"; sunburst = "#FFB04D", "#E8690A", "#FFFFFF"; terminal = "#14200F", "#000000", "#FFFF00"
    frost = "#B5E8F5", "#5AA9CE", "#0E2A45"; lime = "#B4F06E", "#4E9E1C", "#FFFFFF"; indigo = "#6D6FF5", "#2A2785", "#FFFFFF"
}

function New-ThemeLogo([int]$size, $colours) {
    $bmp = New-Object Drawing.Bitmap $size, $size, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.PixelOffsetMode = "HighQuality"
    $g.ScaleTransform($size / 256.0, $size / 256.0)
    $gradient = New-Object Drawing.Drawing2D.LinearGradientBrush (
        (New-Point 0 0), (New-Point 256 256),
        [Drawing.ColorTranslator]::FromHtml($colours[0]), [Drawing.ColorTranslator]::FromHtml($colours[1]))
    $g.FillPath($gradient, (New-Squircle 128 124 4.6))
    Add-Glyph $g 30 18 ([Drawing.ColorTranslator]::FromHtml($colours[2]))
    $g.Dispose()
    return $bmp
}

$android = Join-Path (Split-Path $PSScriptRoot -Parent) "android\app\src\main\res"
New-Item -ItemType Directory -Force (Join-Path $out "logos") | Out-Null
foreach ($t in $themes.GetEnumerator()) {
    (New-ThemeLogo 512 $t.Value).Save((Join-Path $out "logos\$($t.Key).png"), [Drawing.Imaging.ImageFormat]::Png)
    (New-ThemeLogo 512 $t.Value).Save((Join-Path $android "drawable-nodpi\opening_logo_$($t.Key).png"), [Drawing.Imaging.ImageFormat]::Png)
    (New-ThemeLogo 128 $t.Value).Save((Join-Path $android "drawable-xhdpi\logo_$($t.Key).png"), [Drawing.Imaging.ImageFormat]::Png)
}

(New-Logo 512).Save((Join-Path $out "logo.png"), [Drawing.Imaging.ImageFormat]::Png)

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($s in $sizes) {
    $stream = New-Object IO.MemoryStream
    (New-Logo $s).Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    , $stream.ToArray()
}
$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; if ($s -ge 256) { $s = 0 }
    $w.Write([byte]$s); $w.Write([byte]$s); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write([byte[]]$image) }
[IO.File]::WriteAllBytes((Join-Path $out "tellie.ico"), $file.ToArray())
$res = Join-Path (Split-Path $PSScriptRoot -Parent) "android\app\src\main\res"
(New-Banner).Save((Join-Path $res "drawable-xhdpi\banner.png"), [Drawing.Imaging.ImageFormat]::Png)
(New-AndroidForeground).Save((Join-Path $res "drawable-nodpi\ic_launcher_foreground.png"), [Drawing.Imaging.ImageFormat]::Png)
foreach ($d in @{ mdpi = 48; hdpi = 72; xhdpi = 96; xxhdpi = 144; xxxhdpi = 192 }.GetEnumerator()) {
    (New-AndroidIcon $d.Value).Save((Join-Path $res "mipmap-$($d.Key)\ic_launcher.png"), [Drawing.Imaging.ImageFormat]::Png)
}
"wrote logo.png and tellie.ico to $out, and the Android banner and icons to $res"
