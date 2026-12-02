param(
  [int]$X = 3330,
  [int]$Y = 1905,
  [int]$W = 150,
  [int]$H = 150,
  [double]$Seconds = 20,
  [int]$IntervalMs = 300,
  [string]$Csv = ''
)

Add-Type -AssemblyName System.Drawing

$cx = $W / 2.0
$cy = $H / 2.0
$rr = ($W * 0.42)
$rr2 = $rr * $rr

$bmp = New-Object System.Drawing.Bitmap($W, $H, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$rectAll = New-Object System.Drawing.Rectangle(0, 0, $W, $H)

function Grab-Luma([System.Drawing.Graphics]$g) {
  $g.CopyFromScreen($X, $Y, 0, 0, (New-Object System.Drawing.Size($W, $H)))
  $data = $bmp.LockBits($rectAll, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $bytes = New-Object byte[] ($stride * $H)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
  $bmp.UnlockBits($data)
  return $bytes
}

function LumaOf($bytes, $x, $y, $stride) {
  $i = $y * $stride + $x * 4
  return (0.299 * $bytes[$i + 2]) + (0.587 * $bytes[$i + 1]) + (0.114 * $bytes[$i])
}

# 环带内的像素坐标（避开图标外圈与中心高光）
$ring = @()
for ($y = 0; $y -lt $H; $y++) {
  for ($x = 0; $x -lt $W; $x++) {
    $dx = $x - $cx; $dy = $y - $cy
    $d2 = $dx * $dx + $dy * $dy
    if ($d2 -le $rr2 -and $d2 -ge ($rr * 0.35) * ($rr * 0.35)) { $ring += , @($x, $y) }
  }
}

$g = [System.Drawing.Graphics]::FromImage($bmp)
$baseline = New-Object 'double[]' $ring.Count
$baseCount = New-Object 'int[]' $ring.Count
$frames = 0
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$rows = New-Object System.Collections.Generic.List[string]
$rows.Add("t_ms,dark_fraction,mean_luma")

$done = [int]($Seconds * 1000)

while ($sw.ElapsedMilliseconds -lt $done) {
  $t0 = $sw.ElapsedMilliseconds
  $bytes = Grab-Luma $g
  $stride = $bmp.Stride

  $dark = 0
  $sum = 0.0
  for ($i = 0; $i -lt $ring.Count; $i++) {
    $p = $ring[$i]
    $lum = LumaOf $bytes $p[0] $p[1] $stride
    $sum += $lum
    if ($frames -lt 4) {
      $baseline[$i] = $baseline[$i] + $lum
      $baseCount[$i] = $baseCount[$i] + 1
    }
    elseif ($lum -lt 0.62 * ($baseline[$i] / 4.0)) { $dark++ }
  }

  if ($frames -eq 3) {
    for ($i = 0; $i -lt $ring.Count; $i++) { $baseline[$i] = $baseline[$i] / 4.0 }
    Write-Output ("baseline ready, ring pixels=" + $ring.Count)
  }

  if ($frames -ge 4) {
    $rows.Add(("{0},{1:0.000},{2:0.0}" -f $t0, ($dark / $ring.Count), ($sum / $ring.Count)))
  }

  $frames++
  $cost = $sw.ElapsedMilliseconds - $t0
  $wait = $IntervalMs - $cost
  if ($wait -gt 0) { Start-Sleep -Milliseconds $wait }
}

$g.Dispose()
$bmp.Dispose()

if ($Csv -ne '') { [System.IO.File]::WriteAllLines($Csv, $rows) }
Write-Output ("frames=" + $frames)
$rows | ForEach-Object { Write-Output $_ }
