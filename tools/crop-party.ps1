Add-Type -AssemblyName System.Drawing
$src = @("C:/Users/Administrator/.qoder/tmp/C--Users-Administrator-Documents-Qoder-2026-10-15-3bde5a04/images/3bde5a04-8e46-4e86-842a-526e10796741/cf9985fb-3b4a-480c-8f02-57fbd02cc0c8.png","C:/Users/Administrator/.qoder/tmp/C--Users-Administrator-Documents-Qoder-2026-10-15-3bde5a04/images/3bde5a04-8e46-4e86-842a-526e10796741/ef06db82-050a-4314-a1d3-2f63c7788039.png")
$out = @("C:/Users/Administrator/Documents/Qoder/2026-10-15/3bde5a04/skill-timer/data/party-a.jpg","C:/Users/Administrator/Documents/Qoder/2026-10-15/3bde5a04/skill-timer/data/party-b.jpg")
for ($i = 0; $i -lt $src.Count; $i++) {
  $img = [System.Drawing.Image]::FromFile($src[$i])
  Write-Output ($img.Width.ToString() + "x" + $img.Height.ToString())
  $rect = New-Object System.Drawing.Rectangle 3100, 360, 740, 960
  if ($rect.X + $rect.Width -gt $img.Width) { $rect.Width = $img.Width - $rect.X }
  if ($rect.Y + $rect.Height -gt $img.Height) { $rect.Height = $img.Height - $rect.Y }
  $bmp = New-Object System.Drawing.Bitmap $rect.Width, $rect.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g.DrawImage($img, (New-Object System.Drawing.Rectangle 0, 0, $rect.Width, $rect.Height), $rect, [System.Drawing.GraphicsUnit]::Pixel)
  $g.Dispose()
  $bmp.Save($out[$i], [System.Drawing.Imaging.ImageFormat]::Jpeg)
  $bmp.Dispose()
  $img.Dispose()
}