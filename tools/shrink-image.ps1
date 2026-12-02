param(
  [string]$Src = '',
  [string]$Dst = '',
  [int]$MaxW = 1280
)

Add-Type -AssemblyName System.Drawing

$img = [System.Drawing.Image]::FromFile($Src)
Write-Output ("SRC " + $img.Width + "x" + $img.Height)

$ratio = $MaxW / $img.Width
if ($ratio -gt 1) { $ratio = 1 }

$w = [int]($img.Width * $ratio)
$h = [int]($img.Height * $ratio)

$bmp = New-Object System.Drawing.Bitmap($w, $h)
$gfx = [System.Drawing.Graphics]::FromImage($bmp)
$gfx.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$gfx.DrawImage($img, 0, 0, $w, $h)
$gfx.Dispose()
$img.Dispose()

$codec = $null
foreach ($c in [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()) {
  if ($c.MimeType -eq 'image/jpeg') { $codec = $c; break }
}
$ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]72)

if (Test-Path $Dst) { Remove-Item $Dst -Force }
$bmp.Save($Dst, $codec, $ep)
$bmp.Dispose()

Write-Output ("DST " + $Dst + " " + (Get-Item $Dst).Length + " bytes " + $w + "x" + $h)
