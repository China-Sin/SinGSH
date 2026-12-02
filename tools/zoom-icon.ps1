param(
  [string]$A = '',
  [string]$B = '',
  [string]$Out = ''
)

# Crop the E-icon box from both screenshots, upscale nearest-neighbour, save for eyeball check.
# ASCII only: PowerShell 5.1 reads BOM-less UTF-8 as GBK and silently swallows the next line.
Add-Type -AssemblyName System.Drawing

function Zoom($path, $cx, $cy, $half, $mul, $dest) {
  $img = [System.Drawing.Image]::FromFile($path)
  $scale = $img.Width / 3840.0
  $h = [int]($half * $scale)
  $x = [int](3405 * $scale) - $h
  $y = [int](1980 * $scale) - $h
  $side = $h * 2
  $src = New-Object System.Drawing.Rectangle($x, $y, $side, $side)
  $outSide = $side * $mul
  $bmp = New-Object System.Drawing.Bitmap($outSide, $outSide)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HalfPixel
  $dst = New-Object System.Drawing.Rectangle(0, 0, $outSide, $outSide)
  $g.DrawImage($img, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
  $g.Dispose()
  $img.Dispose()
  $bmp.Save($dest, [System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  Write-Output ("saved " + $dest + " src=" + $x + "," + $y + " side=" + $side + " out=" + $outSide)
}

$size = [System.Drawing.Image]::FromFile($A)
Write-Output ("A size " + $size.Width + "x" + $size.Height)
$size.Dispose()
$size = [System.Drawing.Image]::FromFile($B)
Write-Output ("B size " + $size.Width + "x" + $size.Height)
$size.Dispose()

Zoom $A 0 0 150 4 ($Out + "\zoom-ready.png")
Zoom $B 0 0 150 4 ($Out + "\zoom-cd.png")
