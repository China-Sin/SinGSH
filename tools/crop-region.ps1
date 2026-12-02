param(
  [string]$Src = '',
  [string]$Dst = '',
  [int]$X = 0,
  [int]$Y = 0,
  [int]$W = 800,
  [int]$H = 600,
  [int]$MaxW = 1000
)

Add-Type -AssemblyName System.Drawing

$img = [System.Drawing.Image]::FromFile($Src)
Write-Output ("SRC " + $img.Width + "x" + $img.Height)

$crop = New-Object System.Drawing.Bitmap($W, $H, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
$g0 = [System.Drawing.Graphics]::FromImage($crop)
$srcRect = New-Object System.Drawing.Rectangle($X, $Y, $W, $H)
$dstRect = New-Object System.Drawing.Rectangle(0, 0, $W, $H)
$g0.DrawImage($img, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
$g0.Dispose()
$img.Dispose()

$ratio = $MaxW / $crop.Width
if ($ratio -gt 1) { $ratio = 1 }
$nw = [int]($crop.Width * $ratio)
$nh = [int]($crop.Height * $ratio)

$out = New-Object System.Drawing.Bitmap($nw, $nh)
$g1 = [System.Drawing.Graphics]::FromImage($out)
$g1.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g1.DrawImage($crop, 0, 0, $nw, $nh)
$g1.Dispose()
$crop.Dispose()

$codec = $null
foreach ($c in [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()) {
  if ($c.MimeType -eq 'image/jpeg') { $codec = $c; break }
}
$ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]78)

$dir = Split-Path $Dst
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
if (Test-Path $Dst) { Remove-Item $Dst -Force }
$out.Save($Dst, $codec, $ep)
$out.Dispose()

Write-Output ("DST " + $Dst + " " + (Get-Item $Dst).Length + " bytes " + $nw + "x" + $nh)
