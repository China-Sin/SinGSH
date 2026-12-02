param(
  [string]$A = '',
  [string]$B = ''
)

# Feature dump for the E icon in two states. Keep this file ASCII only.
Add-Type -AssemblyName System.Drawing

$CX = 3398
$CY = 1978
$R = 73

function Stats($path) {
  $img = New-Object System.Drawing.Bitmap($path)
  $names = 'disc', 'inner', 'num', 'ring', 'above', 'outer'
  $acc = @{}
  foreach ($k in $names) { $acc[$k] = @(0.0, 0.0, 0.0, 0.0, 0.0, 0.0) }

  for ($y = ($CY - 130); $y -lt ($CY + 130); $y++) {
    for ($x = ($CX - 130); $x -lt ($CX + 130); $x++) {
      $c = $img.GetPixel($x, $y)
      $l = 0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B
      $dx = $x - $CX
      $dy = $y - $CY
      $d = [math]::Sqrt($dx * $dx + $dy * $dy)
      $keys = @()
      if ($d -le (0.95 * $R)) { $keys += 'disc' }
      if ($d -le (0.72 * $R)) { $keys += 'inner' }
      if ($d -ge (0.84 * $R) -and $d -le (1.02 * $R)) { $keys += 'ring' }
      if ([math]::Abs($dx) -le (0.55 * $R) -and [math]::Abs($dy) -le (0.30 * $R)) { $keys += 'num' }
      if ($d -ge (1.35 * $R) -and $d -le (1.70 * $R)) { $keys += 'outer' }
      if ($dy -ge (-1.90 * $R) -and $dy -le (-1.35 * $R) -and ([math]::Abs($dx) -le (0.60 * $R))) { $keys += 'above' }
      foreach ($k in $keys) {
        $a = $acc[$k]
        $a[0] += $l
        $a[1] += 1
        if ($l -gt 200) { $a[2] += 1 }
        if ($l -gt 230) { $a[3] += 1 }
        if ($l -gt 170) { $a[4] += 1 }
        if ($l -gt $a[5]) { $a[5] = $l }
        $acc[$k] = $a
      }
    }
  }
  $img.Dispose()
  $res = @{}
  foreach ($k in $names) {
    $a = $acc[$k]
    if ($a[1] -lt 1) { $res[$k] = 'n=0'; continue }
    $res[$k] = ('mean={0,6:F1} b170={1,5:F3} b200={2,5:F3} b230={3,5:F3} max={4,5:F0} n={5}' -f ($a[0] / $a[1]), ($a[4] / $a[1]), ($a[2] / $a[1]), ($a[3] / $a[1]), $a[5], $a[1])
  }
  return $res
}

$sa = Stats $A
$sb = Stats $B
foreach ($k in 'disc', 'inner', 'num', 'ring', 'above', 'outer') {
  Write-Output ($k.PadRight(7) + ' READY ' + $sa[$k])
  Write-Output ($k.PadRight(7) + ' CD    ' + $sb[$k])
}
