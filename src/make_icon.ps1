param([string]$Out)
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 256, 256
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([System.Drawing.Color]::Transparent)

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $p.AddArc($x, $y, 2*$r, 2*$r, 180, 90); $p.AddArc($x+$w-2*$r, $y, 2*$r, 2*$r, 270, 90)
  $p.AddArc($x+$w-2*$r, $y+$h-2*$r, 2*$r, 2*$r, 0, 90); $p.AddArc($x, $y+$h-2*$r, 2*$r, 2*$r, 90, 90)
  $p.CloseFigure(); return $p
}
function Pts($a) { $r = @(); for ($i = 0; $i -lt $a.Count; $i += 2) { $r += [System.Drawing.PointF]::new($a[$i], $a[$i+1]) }; return [System.Drawing.PointF[]]$r }

# background tile
$bg = RoundRect 0 0 256 256 40
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Point]::new(0,0)), ([System.Drawing.Point]::new(0,256)), ([System.Drawing.Color]::FromArgb(38,42,58)), ([System.Drawing.Color]::FromArgb(18,20,30))
$g.FillPath($bgBrush, $bg)

# whole puzzle piece: body + top and right knobs, left notch cut out
$piece = New-Object System.Drawing.Drawing2D.GraphicsPath
$piece.FillMode = 'Winding'
$piece.AddRectangle([System.Drawing.RectangleF]::new(58, 78, 130, 130))
$piece.AddEllipse(98, 44, 50, 50)
$piece.AddEllipse(170, 118, 50, 50)
$notch = New-Object System.Drawing.Drawing2D.GraphicsPath; $notch.AddEllipse(36, 118, 50, 50)

# jagged crack from top to bottom, through the whole piece
$crack = @(132,30, 118,70, 138,100, 112,132, 140,160, 116,192, 134,230)

$fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.Point]::new(40,40)), ([System.Drawing.Point]::new(220,220)), ([System.Drawing.Color]::FromArgb(255,190,60)), ([System.Drawing.Color]::FromArgb(240,120,30))

# whole piece, with a crack running all the way through it
$reg = New-Object System.Drawing.Region $piece
$reg.Exclude($notch)
$g.FillRegion($fill, $reg)
$g.SetClip($reg, 'Replace')
$crackPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(25,20,30)), 7
$crackPen.LineJoin = 'Miter'
$g.DrawLines($crackPen, (Pts $crack))
$g.ResetClip()

# bandage across the gap, holding the halves together
$g.TranslateTransform(128, 138); $g.RotateTransform(-30)
$band = RoundRect -92 -24 184 48 24
$g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(250,232,205))), $band)
$g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200,170,135)), 3), $band)
$pad = RoundRect -28 -18 56 36 9
$g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(232,200,160))), $pad)
$dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(200,165,125))
foreach ($x in -16, 0, 16) { foreach ($y in -8, 8) { $g.FillEllipse($dot, $x-3, $y-3, 6, 6) } }
$g.ResetTransform()

$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
