# Builds a release: a Setup.exe, a portable zip and the update files, in artifacts\release. Uploads nothing.
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Version 0.1.0
param([Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+\.\d+(-test\.\d+)?$')][string]$Version)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$publish = Join-Path $root 'artifacts\publish'
# A version with a -test.N suffix goes on its own update channel and in its own folder, so it never mixes with stable files.
$channel = if ($Version -like '*-test.*') { 'test' } else { 'win' }
$release = Join-Path $root $(if ($channel -eq 'test') { 'artifacts\release-test' } else { 'artifacts\release' })
# The dotnet on the PATH may be a runtime with no SDK; a per-user SDK install is the usual other place.
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (dotnet --list-sdks)) { $env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH" }

function Invoke-Step([string]$What, [scriptblock]$Command) {
    Write-Host "== $What"
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed." }
}

Push-Location $root
try {
    Invoke-Step 'Restore the packaging tool' { dotnet tool restore }
    Invoke-Step 'Test' { dotnet test }
    if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
    # A release is for 64-bit Intel and AMD PCs: leave out the other two copies of LibVLC, about 190 MB. Passed here
    # because the package belongs to Tellie.Playback, which a setting in the app project would not reach.
    Invoke-Step 'Publish' { dotnet publish src\Tellie.App -c Release -r win-x64 --self-contained -p:Version=$Version -p:VlcWindowsX86Enabled=false -p:VlcWindowsArm64Enabled=false -o $publish }
    # The package is TellieApp, not Tellie: it installs to %LOCALAPPDATA%\<package name>, and %LOCALAPPDATA%\Tellie
    # holds people's playlists and settings, which uninstalling would then delete.
    Invoke-Step 'Package' {
        dotnet vpk pack --packId TellieApp --packVersion $Version --packDir $publish --mainExe Tellie.exe `
            --channel $channel --packTitle Tellie --packAuthors 'Tellie contributors' --icon src\Tellie.App\Resources\tellie.ico --outputDir $release
    }
    Get-ChildItem $release | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
}
finally { Pop-Location }
