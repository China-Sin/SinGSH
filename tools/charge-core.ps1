param(
  [Parameter(Mandatory=$true)][string]$In,
  [int]$Core = 3
)

# Report the CENTER 5x5 colour of each charge-diamond slot. The diamonds are opaque UI, so the
# centre must be their own colour even when the see-through background is saturated. ASCII only.
Add-Type -AssemblyName System.Drawing

$CX = 3398
$CY = 1978
$R = 73

$slots = @(
  @{ n = 'L'; dx = -0.46; dy = -0.92 },
  @{ n = 'M'; dx =  0.00; dy = -1.05 },
  @{ n = 'R'; dx =  0.45; dy = -0.92 }
)

foreach ($path in $In.Split(';', [System.StringSplitOptions]::RemoveEmptyEntries)) {
  $img = New-Object System.Drawing.Bitmap($path)
  $k = $img.Width / 3840.0
  $name = [System.IO.Path]::GetFileName($path).Substring(0, 8)
  $line = $name + ' '

  foreach ($s in $slots) {
    $px = [int]($CX + $s.dx * $R * $k)
    $py = [int]($CY + $s.dy * $R * $k)
    $sr = 0.0; $sg = 0.0; $sb = 0.0; $n = 0
    for ($y = $py - $Core; $y -le $py + $Core; $y++) {
      for ($x = $px - $Core; $x -le $px + $Core; $x++) {
        $c = $img.GetPixel($x, $y)
        $sr += $c.R; $sg += $c.G; $sb += $c.B; $n++
      }
    }
    $r0 = $sr / $n; $g0 = $sg / $n; $b0 = $sb / $n
    $kind = 'bg'
    if ($r0 -lt 90 -and $g0 -gt 150 -and $b0 -gt 150) { $kind = 'CYAN' }
    elseif ($r0 -gt 170 -and $g0 -gt 170 -and $b0 -lt 140) { $kind = 'YEL' }
    elseif ([math]::Abs($r0 - $g0) -lt 30 -and [math]::Abs($g0 - $b0) -lt 30 -and $r0 -gt 110) { $kind = 'grey' }
    $line += ('{0}=({1,3:F0},{2,3:F0},{3,3:F0}){4,5}  ' -f $s.n, $r0, $g0, $b0, $kind)
  }
  Write-Output $line
  $img.Dispose()
}
