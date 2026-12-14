param([string]$Out)
Add-Type -AssemblyName System.Drawing
$W = 1024; $H = 716
$bmp = New-Object Drawing.Bitmap $W, $H
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.InterpolationMode = 'HighQualityBicubic'

function C($hex, $a = 255) { $c = [Drawing.ColorTranslator]::FromHtml($hex); [Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B) }

# Background: translucent purple shell, darker at the edges.
$bg = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 0, 0, $W, $H), (C '#2A0F5C'), (C '#0E0620'), 90
$g.FillRectangle($bg, 0, 0, $W, $H)
$glow = New-Object Drawing.Drawing2D.GraphicsPath
$glow.AddEllipse(-200, -260, $W + 400, $H + 180)
$pb = New-Object Drawing.Drawing2D.PathGradientBrush $glow
$pb.CenterColor = C '#7B4FD6' 200; $pb.SurroundColors = @((C '#1A0A3A' 0))
$g.FillPath($pb, $glow)

# Holographic shards across the lower half (fixed seed: same picture every time).
$rnd = New-Object Random 64
$colors = '#22D3C5', '#FFC53D', '#FF7A3D', '#E85DB8', '#8FD14F', '#5AA9FF', '#FFFFFF', '#B79CFF'
for ($i = 0; $i -lt 150; $i++) {
    $cx = $rnd.Next(-40, $W + 40); $cy = $rnd.Next([int]($H * 0.50), $H + 30)
    $s = $rnd.Next(18, 70)
    $pts = @(
        (New-Object Drawing.PointF ($cx + $rnd.Next(-$s, $s)), ($cy + $rnd.Next(-$s, $s))),
        (New-Object Drawing.PointF ($cx + $rnd.Next(-$s, $s)), ($cy + $rnd.Next(-$s, $s))),
        (New-Object Drawing.PointF ($cx + $rnd.Next(-$s, $s)), ($cy + $rnd.Next(-$s, $s))))
    $alpha = 60 + [int](150 * ($cy - $H * 0.5) / ($H * 0.5))
    $alpha = [Math]::Max(40, [Math]::Min(210, $alpha))
    $g.FillPolygon((New-Object Drawing.SolidBrush (C $colors[$rnd.Next($colors.Count)] $alpha)), $pts)
}
# Sparkle lines
for ($i = 0; $i -lt 40; $i++) {
    $x = $rnd.Next(0, $W); $y = $rnd.Next([int]($H * 0.55), $H)
    $g.DrawLine((New-Object Drawing.Pen (C '#FFFFFF' 120), 1.5), $x, $y, $x + $rnd.Next(-60, 60), $y + $rnd.Next(-40, 40))
}

# Top band, as N64-era boxes have: black with a thin rainbow rule.
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#08060E')), 0, 0, $W, 58)
$rule = 0..5 | ForEach-Object { '#E5484D', '#FFC53D', '#8FD14F', '#22D3C5', '#5AA9FF', '#B79CFF' }
for ($i = 0; $i -lt 6; $i++) { $g.FillRectangle((New-Object Drawing.SolidBrush (C $rule[$i])), [int]($i * $W / 6), 58, [int]($W / 6) + 1, 5) }
$small = New-Object Drawing.Font 'Arial Black', 17, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$g.DrawString('FLASH CARTRIDGE', $small, (New-Object Drawing.SolidBrush (C '#FFFFFF')), 28, 18)
$sf = New-Object Drawing.StringFormat; $sf.Alignment = 'Far'
$g.DrawString(('64-BIT  ' + [char]0x00B7 + '  SD CARD'), $small, (New-Object Drawing.SolidBrush (C '#B79CFF')), (New-Object Drawing.RectangleF 0, 18, ($W - 28), 30), $sf)

# Extruded title text: deep sides, then a light face with an outline.
function Draw-Block($text, $family, $size, $x, $y, $face, $side, $edge, $depth) {
    $fam = New-Object Drawing.FontFamily $family
    for ($d = $depth; $d -ge 1; $d--) {
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $p.AddString($text, $fam, [int][Drawing.FontStyle]::Bold, $size, (New-Object Drawing.PointF ($x + $d * 0.9), ($y + $d)), [Drawing.StringFormat]::GenericTypographic)
        $script:g.FillPath((New-Object Drawing.SolidBrush (C $side)), $p)
    }
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddString($text, $fam, [int][Drawing.FontStyle]::Bold, $size, (New-Object Drawing.PointF $x, $y), [Drawing.StringFormat]::GenericTypographic)
    $b = $p.GetBounds()
    $lg = New-Object Drawing.Drawing2D.LinearGradientBrush $b, (C $face[0]), (C $face[1]), 90
    $script:g.FillPath($lg, $p)
    $pen = New-Object Drawing.Pen (C $edge), 4; $pen.LineJoin = 'Round'
    $script:g.DrawPath($pen, $p)
    return $b
}

$sc = Draw-Block 'SC' 'Arial Black' 300 250 78 @('#E4DAFF', '#9C86E8') '#3B2280' '#24124F' 26
# "64" in an outlined box at the top right of SC
$boxX = [int]($sc.Right + 34); $boxY = [int]($sc.Top + 6)
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#24124F')), $boxX + 8, $boxY + 8, 128, 92)
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#C9B8FF')), $boxX, $boxY, 128, 92)
$g.DrawRectangle((New-Object Drawing.Pen (C '#24124F'), 4), $boxX, $boxY, 128, 92)
$f64 = New-Object Drawing.Font 'Arial Black', 62, ([Drawing.FontStyle]::Bold), ([Drawing.GraphicsUnit]::Pixel)
$sfc = New-Object Drawing.StringFormat; $sfc.Alignment = 'Center'; $sfc.LineAlignment = 'Center'
$g.DrawString('64', $f64, (New-Object Drawing.SolidBrush (C '#3B2280')), (New-Object Drawing.RectangleF $boxX, ($boxY + 4), 128, 92), $sfc)

# SUMMER CART 64, orange with a dark outline and drop
$fam = New-Object Drawing.FontFamily 'Arial Black'
$label = 'SUMMER CART 64'
$probe = New-Object Drawing.Drawing2D.GraphicsPath
$probe.AddString($label, $fam, 1, 74, (New-Object Drawing.PointF 0, 0), [Drawing.StringFormat]::GenericTypographic)
$lw = $probe.GetBounds().Width
$lx = ($W - $lw) / 2; $ly = 430
$drop = New-Object Drawing.Drawing2D.GraphicsPath
$drop.AddString($label, $fam, 1, 74, (New-Object Drawing.PointF ($lx + 5), ($ly + 6)), [Drawing.StringFormat]::GenericTypographic)
$g.FillPath((New-Object Drawing.SolidBrush (C '#0E0620' 220)), $drop)
$lp = New-Object Drawing.Drawing2D.GraphicsPath
$lp.AddString($label, $fam, 1, 74, (New-Object Drawing.PointF $lx, $ly), [Drawing.StringFormat]::GenericTypographic)
$pen = New-Object Drawing.Pen (C '#2A0F5C'), 9; $pen.LineJoin = 'Round'
$g.DrawPath($pen, $lp)
$og = New-Object Drawing.Drawing2D.LinearGradientBrush $lp.GetBounds(), (C '#FFD45C'), (C '#FF6A1F'), 90
$g.FillPath($og, $lp)

# Bottom tag
$tag = New-Object Drawing.Font 'Arial Black', 18, ([Drawing.FontStyle]::Regular), ([Drawing.GraphicsUnit]::Pixel)
$g.FillRectangle((New-Object Drawing.SolidBrush (C '#08060E' 200)), 0, ($H - 46), $W, 46)
$g.DrawString(('OPEN-SOURCE FLASH CART  ' + [char]0x00B7 + '  PLAY YOUR GAMES FROM SD'), $tag, (New-Object Drawing.SolidBrush (C '#FFFFFF')), (New-Object Drawing.RectangleF 0, ($H - 46), $W, 46), $sfc)

$g.Dispose()
$bmp.Save($Out, [Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"saved $Out"
