# Checks src\translations.txt against the texts used in the code:
# every text must be translated, and every translation must keep the same {placeholders}.
param([string]$Root = (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)))
$src = Join-Path $Root 'src'

# texts used in the code (Windows C# and Linux Python): first argument of L.T(...) / L.F(...)
$used = New-Object System.Collections.Generic.HashSet[string] ([StringComparer]::Ordinal)
$files = @(Get-ChildItem $src -Filter *.cs)
$linux = Join-Path $Root 'linux\diskbench'
if (Test-Path $linux) { $files += Get-ChildItem $linux -Filter *.py }
foreach ($file in $files) {
  $s = [IO.File]::ReadAllText($file.FullName); $i = 0
  while (($i = $s.IndexOf('L.', $i)) -ge 0) {
    if ($i -gt 0 -and ($s[$i-1] -match '[A-Za-z0-9_]')) { $i += 2; continue }
    if ($i + 4 -gt $s.Length -or ($s.Substring($i, 4) -ne 'L.T(' -and $s.Substring($i, 4) -ne 'L.F(')) { $i += 2; continue }
    $j = $i + 4; $depth = 1
    while ($j -lt $s.Length -and $depth -gt 0) {
      $c = $s[$j]
      if ($c -eq '"') {
        $sb = New-Object Text.StringBuilder; $j++
        while ($s[$j] -ne '"') {
          if ($s[$j] -eq '\') { $n = $s[$j+1]; if ($n -eq 'n') { [void]$sb.Append("`n") } else { [void]$sb.Append($n) }; $j += 2; continue }
          [void]$sb.Append($s[$j]); $j++
        }
        [void]$used.Add($sb.ToString()); $j++; continue
      }
      if ($c -eq '(') { $depth++ } elseif ($c -eq ')') { $depth-- } elseif ($c -eq ',' -and $depth -eq 1) { break }
      $j++
    }
    $i = $j
  }
}

$rows = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal); $problems = 0; $lineNo = 0
foreach ($line in [IO.File]::ReadAllLines((Join-Path $src 'translations.txt'), [Text.Encoding]::UTF8)) {
  $lineNo++
  if ($line.Length -eq 0 -or $line.StartsWith('#')) { continue }
  $p = $line.Split([char]0x00A6)
  if ($p.Length -ne 4) { "line ${lineNo}: expected 4 columns, found $($p.Length)"; $problems++; continue }
  $p = $p | ForEach-Object { $_.Replace('\n', "`n") }
  if ($rows.ContainsKey($p[0])) { "line ${lineNo}: duplicate: $($p[0])"; $problems++ }
  $rows[$p[0]] = $p
  $ph = ([regex]::Matches($p[0], '\{\d+(:[^}]*)?\}') | ForEach-Object Value | Sort-Object) -join ' '
  foreach ($k in 1..3) {
    $lang = @('', 'it', 'ru', 'es')[$k]
    if ($p[$k].Trim().Length -eq 0) { "line ${lineNo} [$lang]: empty translation"; $problems++; continue }
    $ph2 = ([regex]::Matches($p[$k], '\{\d+(:[^}]*)?\}') | ForEach-Object Value | Sort-Object) -join ' '
    if ($ph -ne $ph2) { "line ${lineNo} [$lang]: placeholders differ ('$ph' vs '$ph2')"; $problems++ }
    $nl1 = ([regex]::Matches($p[0], "`n")).Count; $nl2 = ([regex]::Matches($p[$k], "`n")).Count
    if ($nl1 -ne $nl2) { "line ${lineNo} [$lang]: line breaks differ"; $problems++ }
  }
}
foreach ($u in $used) { if (-not $rows.ContainsKey($u)) { "missing translation: $($u.Replace("`n", '\n'))"; $problems++ } }
foreach ($k in $rows.Keys) { if (-not $used.Contains($k)) { "not used in the code: $($k.Replace("`n", '\n'))" } }
"texts in the code: $($used.Count)  ·  translated texts: $($rows.Count)  ·  problems: $problems"
