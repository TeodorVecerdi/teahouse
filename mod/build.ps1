# Publishes tea into mod/bin, from where the mod starts it.
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'tea runs on Windows only, so far: its sessions wake each other with named events, and those are Windows''s.' }
$root = Split-Path $PSScriptRoot
$bin = Join-Path $PSScriptRoot 'bin'
$out = Join-Path $root 'artifacts/mod'

dotnet publish (Join-Path $root 'src/Tea') -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw "The publish failed with $LASTEXITCODE. What is in mod/bin stays." }

New-Item -ItemType Directory -Force $bin | Out-Null
# What an earlier build had to put aside, unless a session still runs it.
Get-ChildItem $bin -Filter '*.old-*' | Remove-Item -ErrorAction SilentlyContinue

foreach ($name in 'tea.exe', 'e_sqlite3.dll') {
    $target = Join-Path $bin $name
    if (Test-Path $target) {
        # Windows doesn't overwrite a program that runs in some session, but it does let it be renamed.
        Move-Item $target "$target.old-$([DateTime]::Now.ToString('yyyyMMddHHmmss'))"
    }
    Copy-Item (Join-Path $out $name) $target
}
Get-ChildItem $bin -Filter '*.old-*' | Remove-Item -ErrorAction SilentlyContinue
Write-Host "tea is in $bin. Sessions that are open keep the old one until they start again."
exit 0
