# Builds Blackwater and starts it (used by "Play Blackwater.bat").
#   -Fresh      skip the title screen and start a new game
#   -Continue   skip the title screen and load the autosave
param([string]$Godot = "D:\GODOT472\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe", [switch]$Fresh, [switch]$Continue)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
if (-not (Test-Path $Godot)) { Write-Host "Godot not found at $Godot - edit the GODOT line in 'Play Blackwater.bat'." -ForegroundColor Red; exit 1 }
$console = $Godot -replace '\.exe$', '_console.exe'
if (-not (Test-Path (Join-Path $root "Assets\Trees")) -and (Test-Path "E:\AntiGrav\JustBadTEXTURES")) {
    Write-Host "First run: copying the trees..."; & (Join-Path $PSScriptRoot "import_trees.ps1")
}
if (-not (Test-Path (Join-Path $root ".godot\imported"))) {
    Write-Host "First run: importing assets (a minute or two)..."
    & $console --headless --import --path $root | Out-Null
}
Write-Host "Building..."
dotnet build "$root\Blackwater.csproj" -c Debug -v quiet -nologo
if ($LASTEXITCODE -ne 0) { Write-Host "Build failed (see above)." -ForegroundColor Red; exit 1 }
$gargs = @("--path", $root)
if ($Fresh) { $gargs += @("--", "--play") }
Write-Host "Starting Blackwater. Mind the water."
Start-Process -FilePath $Godot -ArgumentList $gargs
