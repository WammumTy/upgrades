# Builds Perch into .\Perch (Perch.exe + Skins). Safe to re-run: skins you've edited there are never overwritten.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'Perch'
$project = Join-Path $root 'src\Perch\Perch.csproj'

$running = Get-Process -Name Perch -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$out*" }
if ($running) { Write-Host 'Perch is running - exit it from the tray icon first.' -ForegroundColor Yellow; exit 1 }

dotnet publish $project -c Release -o $out -p:PublishSingleFile=true --self-contained false -nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

# Copy default skin files only where they don't exist yet (new skins and new looks arrive; your edits stay).
$srcSkins = Join-Path $root 'src\Perch\Skins'
$dstSkins = Join-Path $out 'Skins'
New-Item -ItemType Directory -Force $dstSkins | Out-Null
Get-ChildItem $srcSkins -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring($srcSkins.Length + 1)
    $target = Join-Path $dstSkins $rel
    if (-not (Test-Path $target)) {
        New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
        Copy-Item $_.FullName $target
        Write-Host "  added: $rel"
    }
}
Copy-Item (Join-Path $root 'README.md') $out -Force -ErrorAction SilentlyContinue

Write-Host ''
Write-Host "Done. Run: $out\Perch.exe" -ForegroundColor Green
