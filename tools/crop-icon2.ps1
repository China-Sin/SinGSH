Add-Type -AssemblyName System.Drawing
$src = @("C:/Users/Administrator/.qoder/tmp/C--Users-Administrator-Documents-Qoder-2026-10-15-3bde5a04/images/3bde5a04-8e46-4e86-842a-526e10796741/7ef0cec5-7678-43ee-98b6-2b041a3c1f7f.png","C:/Users/Administrator/.qoder/tmp/C--Users-Administrator-Documents-Qoder-2026-10-15-3bde5a04/images/3bde5a04-8e46-4e86-842a-526e10796741/43d659c5-3a36-4ed4-bff1-e31d80567adf.png")
$out = @("C:/Users/Administrator/Documents/Qoder/2026-10-15/3bde5a04/skill-timer/data/fly-a.jpg","C:/Users/Administrator/Documents/Qoder/2026-10-15/3bde5a04/skill-timer/data/fly-b.jpg")
for ($i = 0; $i -lt $src.Count; $i++) {
  $img = [System.Drawing.Image]::FromFile($src[$i])
  $rect = New-Object System.Drawing.Rectangle 3150, 1700, 690, 460
  $bmp = New-Object System.Drawing.Bitmap $rect.Width, $rect.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, $rect.Width, $rect.Height), $rect, [System.Drawing.GraphicsUnit]::Pixel)
  $g.Dispose()
  $bmp.Save($out[$i], [System.Drawing.Imaging.ImageFormat]::Jpeg)
  $bmp.Dispose()
  $img.Dispose()
  Write-Output ($img.Width.ToString())
}