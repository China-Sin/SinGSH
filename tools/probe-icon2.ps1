param(
  [int]$X = 3330,
  [int]$Y = 1905,
  [int]$W = 150,
  [int]$H = 150,
  [double]$Seconds = 40,
  [int]$IntervalMs = 250,
  [string]$Csv = ''
)

# 无基线版：逐帧记 8x8 亮度网格，最后用「每格整段最亮值」当参照算当前被遮暗的面积比例。
Add-Type -AssemblyName System.Drawing

$N = 8
$cellW = $W / $N
$cellH = $H / $N
$cx = $W / 2.0
$cy = $H / 2.0
$rad = $W * 0.44

$bmp = New-Object System.Drawing.Bitmap($W, $H, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$rectAll = New-Object System.Drawing.Rectangle(0, 0, $W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)

function Grab-Grid([System.Drawing.Graphics]$gfx) {
  $gfx.CopyFromScreen($X, $Y, 0, 0, (New-Object System.Drawing.Size($W, $H)))
  $data = $bmp.LockBits($rectAll, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $stride = $data.Stride
  $bytes = New-Object byte[] ($stride * $H)
  [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
  $bmp.UnlockBits($data)

  $sum = New-Object 'double[]' ($N * $N)
  $cnt = New-Object 'int[]' ($N * $N)

  for ($y = 0; $y -lt $H; $y += 2) {
    for ($x = 0; $x -lt $W; $x += 2) {
      $dx = $x - $cx; $dy = $y - $cy
      if (($dx * $dx + $dy * $dy) -gt ($rad * $rad)) { continue }
      $gi = [int]($y / $cellH); $gj = [int]($x / $cellW)
      if ($gi -ge $N) { $gi = $N - 1 }
      if ($gj -ge $N) { $gj = $N - 1 }
      $i = $y * $stride + $x * 4
      $lum = (0.299 * $bytes[$i + 2]) + (0.587 * $bytes[$i + 1]) + (0.114 * $bytes[$i])
      $k = $gi * $N + $gj
      $sum[$k] += $lum
      $cnt[$k] += 1
    }
  }

  $grid = New-Object 'double[]' ($N * $N)
  for ($k = 0; $k -lt ($N * $N); $k++) {
    if ($cnt[$k] -gt 0) { $grid[$k] = $sum[$k] / $cnt[$k] }
  }
  return , $grid
}

$times = New-Object System.Collections.Generic.List[int]
$grids = New-Object System.Collections.Generic.List[object]
$sw = [System.Diagnostics.Stopwatch]::StartNew()

while ($sw.ElapsedMilliseconds -lt [int]($Seconds * 1000)) {
  $t = $sw.ElapsedMilliseconds
  $grids.Add((Grab-Grid $g))
  $times.Add($t)
  Start-Sleep -Milliseconds $IntervalMs
}

$g.Dispose()
$bmp.Dispose()

$max = New-Object 'double[]' ($N * $N)
foreach ($gr in $grids) {
  for ($k = 0; $k -lt ($N * $N); $k++) {
    if ($gr[$k] -gt $max[$k]) { $max[$k] = $gr[$k] }
  }
}

$rows = New-Object System.Collections.Generic.List[string]
$rows.Add("t_ms,dark_area,mean_luma")

for ($f = 0; $f -lt $grids.Count; $f++) {
  $gr = $grids[$f]
  $dark = 0
  $used = 0
  $sum = 0.0
  for ($k = 0; $k -lt ($N * $N); $k++) {
    if ($max[$k] -lt 8) { continue }        # 全黑的格子（图标外）不参与
    $used++
    $sum += $gr[$k]
    if ($gr[$k] -lt 0.72 * $max[$k]) { $dark++ }
  }
  if ($used -eq 0) { $used = 1 }
  $rows.Add(("{0},{1:0.00},{2:0.0}" -f $times[$f], ($dark / $used), ($sum / $used)))
}

if ($Csv -ne '') { [System.IO.File]::WriteAllLines($Csv, $rows) }
Write-Output ("frames=" + $grids.Count)
$rows | ForEach-Object { Write-Output $_ }
