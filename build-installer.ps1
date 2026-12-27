# Builds dist\PerchSetup-<version>.exe: one file you can give to anyone. It needs nothing else installed.
# The version comes from <Version> in src\Perch\Perch.csproj - raise it before each release.
#   -ReuseApp   only src\Setup changed: skip the slow step and reuse the last build of Perch itself.
param([switch]$ReuseApp)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$app = Join-Path $root 'src\Perch'
$setup = Join-Path $root 'src\Setup\Setup.csproj'
$work = Join-Path $root 'src\Setup\obj\installer'
$published = Join-Path $work 'published'
$payload = Join-Path $work 'app'
$dist = Join-Path $root 'dist'
$version = ([xml](Get-Content (Join-Path $app 'Perch.csproj'))).Project.PropertyGroup.Version

# The default Weather file must stay blank, or everyone gets your location.
$weather = Get-Content (Join-Path $app 'Skins\Weather\_variables.json') -Raw
if ($weather -notmatch '"latitude":\s*""' -or $weather -notmatch '"longitude":\s*""') {
    throw 'src\Perch\Skins\Weather\_variables.json contains a location. Blank out latitude and longitude before building a public installer.'
}
if ((Get-Content (Join-Path $app 'Skins\Discord\_variables.json') -Raw) -notmatch '"server":\s*""') {
    throw 'src\Perch\Skins\Discord\_variables.json contains a server. Blank it out before building a public installer.'
}
if ((Get-Content (Join-Path $app 'Skins\Photos\_variables.json') -Raw) -notmatch '"folder":\s*""') {
    throw 'src\Perch\Skins\Photos\_variables.json contains a folder. Blank it out before building a public installer.'
}
if ((Get-Content (Join-Path $app 'Skins\Countdown\_variables.json') -Raw) -notmatch '"event":\s*""') {
    throw 'src\Perch\Skins\Countdown\_variables.json contains your countdown. Blank it out before building a public installer.'
}
if (Test-Path (Join-Path $app 'Skins\ToDo\todo.txt')) {
    throw 'src\Perch\Skins\ToDo\todo.txt is your own to-do list. Move it out before building a public installer.'
}

if ($ReuseApp -and -not (Test-Path (Join-Path $published 'Perch.exe'))) { throw 'Nothing to reuse yet. Run without -ReuseApp first.' }
$old = if ($ReuseApp) { $payload } else { $work }
if (Test-Path $old) { Remove-Item $old -Recurse -Force }
New-Item -ItemType Directory -Force $work, $payload, $dist | Out-Null

function Invoke-DotNet { & dotnet @args; if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed" } }

# 1. Perch with .NET included. PathMap keeps this PC's folder names out of the program.
if (-not $ReuseApp) {
    Invoke-DotNet publish (Join-Path $app 'Perch.csproj') -c Release -r win-x64 --self-contained true -o $published -nologo -v q `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none "-p:PathMap=$root=/perch"
}
Copy-Item (Join-Path $published '*') $payload -Recurse
Copy-Item (Join-Path $app 'Skins') $payload -Recurse
Copy-Item (Join-Path $root 'README.md') $payload

# 2. The uninstaller (setup without a payload).
Invoke-DotNet build $setup -c Release -o (Join-Path $work 'uninstall') -nologo -v q "-p:Version=$version" "-p:PathMap=$root=/perch"
Copy-Item (Join-Path $work 'uninstall\PerchSetup.exe') (Join-Path $payload 'Uninstall.exe')

# 3. Setup itself, with everything above zipped inside.
$zip = Join-Path $work 'app.zip'
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip, 'Optimal', $false)
Invoke-DotNet build $setup -c Release -o (Join-Path $work 'setup') -nologo -v q "-p:Version=$version" "-p:Payload=$zip" "-p:PathMap=$root=/perch"

$out = Join-Path $dist "PerchSetup-$version.exe"
Copy-Item (Join-Path $work 'setup\PerchSetup.exe') $out -Force
Write-Host ''
Write-Host ("Done: {0} ({1:0} MB)" -f $out, ((Get-Item $out).Length / 1MB)) -ForegroundColor Green
