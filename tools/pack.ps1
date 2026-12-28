# Puts the plugin with a built tea, and what has to come with it, into artifacts/teahouse.zip. Run mod/build.ps1 first.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$to = Join-Path $root 'artifacts/teahouse'
$zip = Join-Path $root 'artifacts/teahouse.zip'
foreach ($name in 'tea.exe', 'e_sqlite3.dll') {
    if (-not (Test-Path (Join-Path $root "mod/bin/$name"))) { throw "There is no $name in mod/bin. mod/build.ps1 puts it there." }
}

if (Test-Path $to) { Remove-Item $to -Recurse -Force }
New-Item -ItemType Directory -Force "$to/bin" | Out-Null
foreach ($name in '.claude-plugin/plugin.json', 'hooks', 'skills', 'types') {
    $target = Join-Path $to $name
    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    Copy-Item (Join-Path $root "mod/$name") $target -Recurse
}
foreach ($name in 'tea.exe', 'e_sqlite3.dll') { Copy-Item (Join-Path $root "mod/bin/$name") "$to/bin" }
foreach ($name in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'CHANGELOG.md') { Copy-Item (Join-Path $root $name) $to }

if (Test-Path $zip) { Remove-Item $zip }
[System.IO.Compression.ZipFile]::CreateFromDirectory($to, $zip)
Get-Item $zip | ForEach-Object { "{0}: {1:N1} MB" -f $_.Name, ($_.Length / 1MB) }
