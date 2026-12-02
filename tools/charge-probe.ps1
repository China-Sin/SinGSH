param(
  [Parameter(Mandatory=$true)][string]$In
)

# Probe the three charge-diamond slots above the E icon. ASCII only.
Add-Type -AssemblyName System.Drawing

$CX = 3398
$CY = 1978
$R = 73

# slots expressed in units of the icon radius, measured off 4x crops
$slots = @(
  @{ n = 'L'; dx = -0.46; dy = -0.92 },
  @{ n = 'M'; dx =  0.00; dy = -1.05 },
  @{ n = 'R'; dx =  0.45; dy = -0.92 }
)

foreach ($path in $In.Split(';', [System.StringSplitOptions]::RemoveEmptyEntries)) {
  $img = New-Object System.Drawing.Bitmap($path)
  $k = $img.Width / 3840.0
  $name = [System.IO.Path]::GetFileName($path)
  $name = $name.Substring(0, 8)
  $line = $name + ' '

  foreach ($s in $slots) {
    $px = [int]($CX + $s.dx * $R * $k)
    $py = [int]($CY + $s.dy * $R * $k)
    $rad = [int](9 * $k)
    $sr = 0.0; $sg = 0.0; $sb = 0.0; $n = 0
    $best = 0.0
    for ($y = $py - $rad; $y -le $py + $rad; $y++) {
      for ($x = $px - $rad; $x -le $px + $rad; $x++) {
        $c = $img.GetPixel($x, $y)
        $sr += $c.R; $sg += $c.G; $sb += $c.B; $n++
        $ratio = ($c.G + 1) / ($c.R + 1)
        if ($c.G -gt 150 -and $ratio -gt $best) { $best = $ratio }
      }
    }
    $r0 = $sr / $n; $g0 = $sg / $n; $b0 = $sb / $n
    # mean-based test: cyan has almost no red and a strong green
    $cyanMean = ($r0 -lt 55) -and ($g0 -gt 155)
    $tag = 'grey'
    if ($cyanMean) { $tag = 'CYAN' }
    $line += ('{0}=R{1,4:F0}G{2,4:F0} bestGR={3,4:F1} {4}/{5}  ' -f $s.n, $r0, $g0, $best, $tag, ((($g0 + 1) / ($r0 + 1))))
  }
  Write-Output $line
  $img.Dispose()
}
