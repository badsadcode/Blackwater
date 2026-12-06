# Copies the swamp species Blackwater uses from the JustBad vegetation packs (Light edition: LOD0-2).
# Assets/Trees/ is git-ignored (same choice as River, D18): without it the game draws placeholder trees.
param([string]$Packs = "E:\AntiGrav\JustBadTEXTURES")
$ErrorActionPreference = "Stop"
$dst = Join-Path $PSScriptRoot "..\Assets\Trees"
New-Item -ItemType Directory -Force $dst | Out-Null
$want = @(
  "World_Flora\Light\United_States\bald_cypress_*",
  "World_Flora\Light\United_States\southern_live_oak_*",
  "World_Flora\Light\United_States\saw_palmetto_*",
  "Polish_Landscapes\Light\Floodplains\white_willow_A_*",
  "Polish_Landscapes\Light\Floodplains\black_alder_*",
  "Polish_Landscapes\Light\Reedbeds_and_sedges\common_reed_*",
  "Polish_Landscapes\Light\Reedbeds_and_sedges\greater_tussock-sedge_*",
  "Taiga_Tundra_Islands\Light\Pacific_islands_-_ground_layer\bird's_nest_fern_*"
)
foreach ($w in $want) { Get-ChildItem (Join-Path $Packs $w) -Filter *.glb | ForEach-Object { Copy-Item $_.FullName (Join-Path $dst ($_.Name -replace "'", "")) -Force } }
Write-Host ("{0} tree files in {1}" -f (Get-ChildItem $dst -Filter *.glb).Count, $dst)
