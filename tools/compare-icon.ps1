param(
  [string]$A = '',
  [string]$B = '',
  [int]$Box = 0
)

# Compare the E-icon 8x8 luma grid between two screenshots (ASCII only: PS 5.1 reads BOM-less UTF-8 as GBK).
Add-Type -AssemblyName System.Drawing

function Grid-Of($path, $x, $y, $size) {
  $img = [System.Drawing.Image]::FromFile($path)
  $w = $img.Width
  $h = $img.Height

  $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $gfx = [System.Drawing.Graphics]::FromImage($bmp)
  $src = New-Object System.Drawing.Rectangle($x, $y, $size, $size)
  $dst = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
  $gfx.DrawImage($img, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
  $gfx.Dispose()
  $img.Dispose()

  $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
  $data = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $bytes = New-Object 'byte[]' ($stride * $size)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
  $bmp.UnlockBits($data)
  $bmp.Dispose()

  $N = 8
  $cell = $size / $N
  $cx = $size / 2.0
  $cy = $size / 2.0
  $rad = $size * 0.44
  $out = @()

  for ($gi = 0; $gi -lt $N; $gi++) {
    for ($gj = 0; $gj -lt $N; $gj++) {
      $sum = 0.0
      $cnt = 0
      $y0 = [int]($gi * $cell)
      $y1 = [int](($gi + 1) * $cell)
      $x0 = [int]($gj * $cell)
      $x1 = [int](($gj + 1) * $cell)
      for ($py = $y0; $py -lt $y1; $py += 2) {
        for ($px = $x0; $px -lt $x1; $px += 2) {
          $dx = $px - $cx
          $dy = $py - $cy
          if (($dx * $dx + $dy * $dy) -gt ($rad * $rad)) { continue }
          $i = $py * $stride + $px * 4
          $sum += (0.299 * $bytes[$i + 2]) + (0.587 * $bytes[$i + 1]) + (0.114 * $bytes[$i])
          $cnt++
        }
      }
      if ($cnt -gt 0) { $out += [math]::Round($sum / $cnt, 1) } else { $out += -1 }
    }
  }

  return , (New-Object psobject -Property @{ w = $w; h = $h; grid = $out })
}

$size = 150
$x = 3330
$y = 1905

if ($Box -gt 0) {
  $probe = [System.Drawing.Image]::FromFile($A)
  $scale = $probe.Width / 3840.0
  $x = [int](3330 * $scale)
  $y = [int](1905 * $scale)
  $size = [int](150 * $scale)
  $probe.Dispose()
}

$ra = Grid-Of $A $x $y $size
$rb = Grid-Of $B $x $y $size

Write-Output ("box=" + $x + "," + $y + " size=" + $size + "  A=" + $ra.w + "x" + $ra.h + "  B=" + $rb.w + "x" + $rb.h)

for ($r = 0; $r -lt 8; $r++) {
  $la = ($ra.grid[($r * 8)..($r * 8 + 7)] | ForEach-Object { '{0,6}' -f $_ }) -join ''
  $lb = ($rb.grid[($r * 8)..($r * 8 + 7)] | ForEach-Object { '{0,6}' -f $_ }) -join ''
  Write-Output ('A r' + $r + ':' + $la + '   B r' + $r + ':' + $lb)
}

$dark = 0
$used = 0
for ($k = 0; $k -lt 64; $k++) {
  if ($ra.grid[$k] -lt 0 -or $rb.grid[$k] -lt 0) { continue }
  $used++
  if ($rb.grid[$k] -lt 0.72 * $ra.grid[$k]) { $dark++ }
}
Write-Output ('cells dimmed in B vs A = ' + $dark + ' / ' + $used)
