param(
  [int]$X = 30,
  [int]$Y = 230,
  [int]$W = 500,
  [int]$H = 400,
  [string]$Out = 'C:\Users\Administrator\Documents\Qoder\2026-10-15\3bde5a04\skill-timer\dist\capture.jpg'
)

Add-Type -AssemblyName System.Drawing

$bmp = New-Object System.Drawing.Bitmap($W, $H)
$gfx = [System.Drawing.Graphics]::FromImage($bmp)
$src = New-Object System.Drawing.Point($X, $Y)
$size = New-Object System.Drawing.Size($W, $H)
$gfx.CopyFromScreen($src, [System.Drawing.Point]::Empty, $size)

$codec = $null
foreach ($c in [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders()) {
  if ($c.MimeType -eq 'image/jpeg') { $codec = $c; break }
}
$ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
$ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]82)

$dir = Split-Path $Out
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
if (Test-Path $Out) { Remove-Item $Out -Force }

$bmp.Save($Out, $codec, $ep)
$gfx.Dispose()
$bmp.Dispose()

Write-Output ("SAVED " + $Out + " " + (Get-Item $Out).Length + " bytes")
