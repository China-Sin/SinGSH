param(
  [Parameter(Mandatory=$true)][string]$In,
  [Parameter(Mandatory=$true)][string]$OutDir,
  [double]$Scale = 4
)

# Crop the E-icon area out of each full-desktop screenshot and upscale it, so a human (or the
# assistant) can look at a small image instead of a 3840x2160 one. ASCII only.
Add-Type -AssemblyName System.Drawing

$paths = $In.Split(';', [System.StringSplitOptions]::RemoveEmptyEntries)

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

foreach ($path in $paths) {
  $img = [System.Drawing.Image]::FromFile($path)
  $k = $img.Width / 3840.0
  $side = [int](300 * $k)
  $x = [int](3405 * $k) - [int]($side / 2)
  $y = [int](1980 * $k) - [int]($side / 2)
  $src = New-Object System.Drawing.Rectangle($x, $y, $side, $side)
  $out = [int]($side * $Scale)
  $bmp = New-Object System.Drawing.Bitmap($out, $out)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HalfPixel
  $dst = New-Object System.Drawing.Rectangle(0, 0, $out, $out)
  $g.DrawImage($img, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
  $g.Dispose()
  $img.Dispose()
  $name = Join-Path $OutDir (([System.IO.Path]::GetFileNameWithoutExtension($path)).Substring(0, 8) + '.jpg')
  $bmp.Save($name, [System.Drawing.Imaging.ImageFormat]::Jpeg)
  $bmp.Dispose()
  Write-Output ("saved " + $name + "  from src " + $x + "," + $y + " " + $side + "px")
}
