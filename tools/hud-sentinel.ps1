param(
  [string]$A = '',
  [string]$B = ''
)

# Measure the white "E" key plate under the icon: candidate sentinel for "HUD is on screen".
# Keep this file ASCII only.
Add-Type -AssemblyName System.Drawing

$CX = 3398
$CY = 1978
$R = 73

function Band($path, $dx0, $dx1, $dy0, $dy1) {
  $img = New-Object System.Drawing.Bitmap($path)
  $x0 = [int]($CX + $dx0 * $R)
  $x1 = [int]($CX + $dx1 * $R)
  $y0 = [int]($CY + $dy0 * $R)
  $y1 = [int]($CY + $dy1 * $R)
  $n = 0
  $w240 = 0
  $sum = 0.0
  $mx = 0.0

  for ($y = $y0; $y -lt $y1; $y++) {
    for ($x = $x0; $x -lt $x1; $x++) {
      $c = $img.GetPixel($x, $y)
      $l = 0.299 * $c.R + 0.587 * $c.G + 0.114 * $c.B
      $n++
      $sum += $l
      if ($l -gt 240) { $w240++ }
      if ($l -gt $mx) { $mx = $l }
    }
  }
  $img.Dispose()
  return ('band({0},{1})-({2},{3}) n={4} mean={5,6:F1} w240={6,5:F3} max={7,5:F0}' -f $dx0, $dy0, $dx1, $dy1, $n, ($sum / $n), ($w240 / $n), $mx)
}

# plate under the icon, and the party-column area on the left as a second sentinel
$bands = @(
  @(-0.42, 0.42, 1.05, 1.80),
  @(-0.30, 0.30, 1.10, 1.70),
  @(-0.20, 0.20, 1.15, 1.55),
  @(-1.60, -0.60, -0.30, 0.30)
)

foreach ($b in $bands) {
  # NOTE: $b[0] in bare argument position expands the whole array then appends "[0]" -- must subexpress.
  $d0 = $b[0]
  $d1 = $b[1]
  $d2 = $b[2]
  $d3 = $b[3]
  Write-Output ('A ' + (Band $A $d0 $d1 $d2 $d3))
  Write-Output ('B ' + (Band $B $d0 $d1 $d2 $d3))
}
