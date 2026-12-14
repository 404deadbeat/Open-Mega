param([string]$Out)
# Open-Mega's own cover for a SummerCart64 in the N64 module: laid out like an N64-era game box (art filling the
# front, a black band down the left edge, the "game" logo big at the top) with an SC64-style logo as the title.
# Original drawing: no Nintendo logos, seals or ratings marks.
Add-Type -AssemblyName System.Drawing
$W = 1024; $H = 716
$bmp = New-Object Drawing.Bitmap $W, $H
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'

function C($hex, $a = 255) { $c = [Drawing.ColorTranslator]::FromHtml($hex); [Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B) }
function P($x, $y) { New-Object Drawing.PointF ([single]$x), ([single]$y) }
$band = 92   # the black band down the left edge

# ── Scene: a purple sky over a field of holographic shards ──
$bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 0, 0, $W, $H), (C '#3A1784'), (C '#12082A'), 90
$g.FillRectangle($bg, 0, 0, $W, $H)
$glow = New-Object Drawing.Drawing2D.GraphicsPath
$glow.AddEllipse(150, -220, 900, 640)
$pb = New-Object Drawing.Drawing2D.PathGradientBrush $glow
$pb.CenterColor = C '#9D7BFF' 190; $pb.SurroundColors = @((C '#1A0A3A' 0))
$g.FillPath($pb, $glow)
# light rays from behind the logo
for ($i = 0; $i -lt 14; $i++) {
    $a = -0.2 + $i * 0.26
    $g.FillPolygon((New-Object Drawing.SolidBrush (C '#FFFFFF' 14)), @((P 600 190), (P (600 + 900 * [Math]::Cos($a)) (190 + 900 * [Math]::Sin($a))), (P (600 + 900 * [Math]::Cos($a + 0.09)) (190 + 900 * [Math]::Sin($a + 0.09)))))
}
$rnd = New-Object Random 64
$colors = '#22D3C5', '#FFC53D', '#FF7A3D', '#E85DB8', '#8FD14F', '#5AA9FF', '#FFFFFF', '#B79CFF'
for ($i = 0; $i -lt 190; $i++) {
    $cx = $rnd.Next($band - 40, $W + 40); $cy = $rnd.Next([int]($H * 0.48), $H + 30)
    $s = $rnd.Next(16, 74)
    $pts = @((P ($cx + $rnd.Next(-$s, $s)) ($cy + $rnd.Next(-$s, $s))), (P ($cx + $rnd.Next(-$s, $s)) ($cy + $rnd.Next(-$s, $s))), (P ($cx + $rnd.Next(-$s, $s)) ($cy + $rnd.Next(-$s, $s))))
    $alpha = [Math]::Max(40, [Math]::Min(215, 60 + [int](170 * ($cy - $H * 0.48) / ($H * 0.52))))
    $g.FillPolygon((New-Object Drawing.SolidBrush (C $colors[$rnd.Next($colors.Count)] $alpha)), $pts)
}

# ── The cartridge itself, translucent purple, tilted in the lower right ──
$state = $g.Save()
$g.TranslateTransform(800, 545); $g.RotateTransform(-12)
$cart = New-Object Drawing.Drawing2D.GraphicsPath
$cart.AddPolygon(@((P -150 -105), (P 150 -105), (P 162 -92), (P 162 105), (P -162 105), (P -162 -92)))
$g.FillPath((New-Object Drawing.SolidBrush (C '#0E0620' 120)), $cart)   # shadow
$g.TranslateTransform(-10, -10)
$shell = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle -162, -105, 324, 210), (C '#8B5CF6' 215), (C '#4C1D95' 230), 90
$g.FillPath($shell, $cart)
$g.DrawPath((New-Object Drawing.Pen (C '#C4B5FD' 200), 3), $cart)
foreach ($x in -150, -140, 132, 142) { $g.DrawLine((New-Object Drawing.Pen (C '#2E1065' 120), 3), $x, -70, $x, 90) }
# the label: holographic, with a little SC
$label = New-Object Drawing.Rectangle -105, -90, 210, 160
$g.FillRectangle((New-Object Drawing.Drawing2D.LinearGradientBrush $label, (C '#E9E4FF'), (C '#B9C7E8'), 60), $label)
$r2 = New-Object Random 7
for ($i = 0; $i -lt 26; $i++) {
    $cx = $r2.Next(-100, 100); $cy = $r2.Next(10, 68); $s = $r2.Next(8, 22)
    $g.FillPolygon((New-Object Drawing.SolidBrush (C $colors[$r2.Next($colors.Count)] 170)), @((P ($cx + $r2.Next(-$s, $s)) ($cy + $r2.Next(-$s, $s))), (P ($cx + $r2.Next(-$s, $s)) ($cy + $r2.Next(-$s, $s))), (P ($cx + $r2.Next(-$s, $s)) ($cy + $r2.Next(-$s, $s)))))
}
$sfc = New-Object Drawing.StringFormat; $sfc.Alignment = 'Center'; $sfc.LineAlignment = 'Center'
$g.DrawString('SC', (New-Object Drawing.Font 'Arial Black', 44, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#6D4BD8')), (New-Object Drawing.RectangleF -105, -88, 210, 80), $sfc)
$g.DrawRectangle((New-Object Drawing.Pen (C '#2E1065' 160), 2), $label)
$g.Restore($state)

# ── The logo: blocky 3D "SC" with "64" in a box, as on the cart's label ──
# Letters on a 5 x 6 grid, chamfered corners.
$Cpts = @(@(0.8,0),@(5,0),@(5,1.4),@(1.6,1.4),@(1.4,1.6),@(1.4,4.4),@(1.6,4.6),@(5,4.6),@(5,6),@(0.8,6),@(0,5.2),@(0,0.8))
$Spts = @(@(0.8,0),@(5,0),@(5,1.4),@(1.4,1.4),@(1.4,2.3),@(4.2,2.3),@(5,3.1),@(5,5.2),@(4.2,6),@(0,6),@(0,4.6),@(3.6,4.6),@(3.6,3.7),@(0.8,3.7),@(0,2.9),@(0,0.8))
function Letter($pts, $x, $y, $u, $dx = 0, $dy = 0) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddPolygon(@($pts | ForEach-Object { P ($x + $_[0] * $u + $dx) ($y + $_[1] * $u + $dy) }))
    return $p
}
$u = 44; $lx = 250; $ly = 70; $gap = 0.9
$letters = @(@($Spts, $lx), @($Cpts, ($lx + (5 + $gap) * $u)))
for ($d = 24; $d -ge 1; $d--) {
    foreach ($l in $letters) { $g.FillPath((New-Object Drawing.SolidBrush (C '#2A1468')), (Letter $l[0] $l[1] $ly $u ($d * 0.8) $d)) }
}
foreach ($l in $letters) {
    $p = Letter $l[0] $l[1] $ly $u
    $face = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.RectangleF $l[1], $ly, (5 * $u), (6 * $u)), (C '#F1ECFF'), (C '#A48CF0'), 90
    $g.FillPath($face, $p)
    $pen = New-Object Drawing.Pen (C '#1C0C45'), 5; $pen.LineJoin = 'Miter'
    $g.DrawPath($pen, $p)
}
# "64" in an outlined box at the top right of the C
$bx = [int]($lx + (10 + $gap) * $u + 26); $by = $ly
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#2A1468')), $bx + 10, $by + 10, 118, 84)
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#D9CCFF')), $bx, $by, 118, 84)
$g.DrawRectangle((New-Object Drawing.Pen (C '#1C0C45'), 5), $bx, $by, 118, 84)
$g.DrawString('64', (New-Object Drawing.Font 'Arial Black', 56, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#3B2280')), (New-Object Drawing.RectangleF $bx, ($by + 4), 118, 84), $sfc)

# SUMMER CART 64 under the logo: orange, outlined, with a drop shadow
$fam = New-Object Drawing.FontFamily 'Arial Black'
$text = 'SUMMER CART 64'
$probe = New-Object Drawing.Drawing2D.GraphicsPath
$probe.AddString($text, $fam, 1, 58, (P 0 0), [Drawing.StringFormat]::GenericTypographic)
$tw = $probe.GetBounds().Width
$tx = $lx + ((10 + $gap) * $u - $tw) / 2 + 12; $ty = $ly + 6 * $u + 40
$drop = New-Object Drawing.Drawing2D.GraphicsPath
$drop.AddString($text, $fam, 1, 58, (P ($tx + 5) ($ty + 6)), [Drawing.StringFormat]::GenericTypographic)
$g.FillPath((New-Object Drawing.SolidBrush (C '#0E0620' 220)), $drop)
$tp = New-Object Drawing.Drawing2D.GraphicsPath
$tp.AddString($text, $fam, 1, 58, (P $tx $ty), [Drawing.StringFormat]::GenericTypographic)
$pen = New-Object Drawing.Pen (C '#1C0C45'), 9; $pen.LineJoin = 'Round'
$g.DrawPath($pen, $tp)
$g.FillPath((New-Object Drawing.Drawing2D.LinearGradientBrush $tp.GetBounds(), (C '#FFD45C'), (C '#FF6A1F'), 90), $tp)

# ── The black band down the left edge, as N64-era boxes have ──
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#060409')), 0, 0, $band, $H)
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#8B5CF6')), $band, 0, 4, $H)
# an original badge at the top of the band: a chamfered square with "SC"
$badge = New-Object Drawing.Drawing2D.GraphicsPath
$badge.AddPolygon(@((P 26 22), (P 66 22), (P 74 30), (P 74 70), (P 66 78), (P 26 78), (P 18 70), (P 18 30)))
$g.FillPath((New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 18, 22, 56, 56), (C '#C4B5FD'), (C '#6D28D9'), 90), $badge)
$g.DrawString('SC', (New-Object Drawing.Font 'Arial Black', 22, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#1C0C45')), (New-Object Drawing.RectangleF 18, 24, 56, 56), $sfc)
# vertical text up the band
$state = $g.Save()
$g.TranslateTransform(28, $H - 26); $g.RotateTransform(-90)
$g.DrawString('SUMMERCART 64', (New-Object Drawing.Font 'Arial Black', 30, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#FFFFFF')), 0, 0)
$g.DrawString(('FLASH CARTRIDGE  ' + [char]0x00B7 + '  SD CARD'), (New-Object Drawing.Font 'Arial', 15, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#B79CFF')), 330, 12)
$g.Restore($state)

# a small corner tag, bottom left of the art
$tag = New-Object Drawing.Rectangle ($band + 22), ($H - 70), 178, 46
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#060409' 210)), $tag)
$g.DrawRectangle((New-Object Drawing.Pen (C '#FFC53D'), 2), $tag)
$g.DrawString('FLASH CART', (New-Object Drawing.Font 'Arial Black', 17, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)), (New-Object Drawing.SolidBrush (C '#FFC53D')), (New-Object Drawing.RectangleF ($band + 22), ($H - 70), 178, 46), $sfc)

$g.Dispose()
$bmp.Save($Out, [Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"saved $Out"
