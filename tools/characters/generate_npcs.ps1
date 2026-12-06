# Generates Blackwater's chibi NPCs with BadCharacters (used as-is, never modified).
#   1. python make_factions.py        (rewrites factions/*.badfaction.json from the table in that script)
#   2. ./generate_npcs.ps1 -BadCharacters D:\path\to\BadCharacters
# Needs `npm install` (and `git submodule update --init`) done once inside the BadCharacters checkout.
param(
  [string]$BadCharacters = "D:\Sage\_refs\BadCharacters",
  [string]$Out = (Join-Path $PSScriptRoot "..\..\Assets\Characters")
)
$ErrorActionPreference = "Stop"
$clips = "Idle,Walk,Talk,Wave,Point,CrossArms,Shrug,ScratchHead,Listen,Clap,Yawn,CheckWatch,IdleOld,WalkOld,IdleNervous,IdleConfident,IdleTired,HandsInPockets,LeanWall,Read,Hammer,AxeChop,FishIdle,FishCast,SitIdle,Drink,WarmHands,CarryLantern,Surrender,HitTorsoFront"
# Seeds picked by eye for a nice face roll. Change one to re-roll that face.
$seeds = @{ earl_boggins=3; sheriff_pickett=11; sister_agnes=5; walter_mcgraw=7; delilah_crowe=21; milton_graves=4;
            vernon=8; clyde=9; dr_finch=12; old_lenny=2; buck_hensley=6; mabel_rook=14 }
New-Item -ItemType Directory -Force $Out | Out-Null
$tmp = Join-Path $env:TEMP "blackwater_npcs"
Push-Location $BadCharacters
try {
  foreach ($id in $seeds.Keys) {
    if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
    npx.cmd tsx tools/cli.ts batch --style chibi --faction-file (Join-Path $PSScriptRoot "factions\$id.badfaction.json") --role npc `
        --count 1 --seed $seeds[$id] --clips $clips --recipes --detail high --out $tmp
    Copy-Item (Get-ChildItem $tmp -Filter *.glb)[0].FullName (Join-Path $Out "$id.glb") -Force
    Copy-Item (Get-ChildItem $tmp -Filter *.badchar.json)[0].FullName (Join-Path $Out "$id.badchar.json") -Force
  }
  # Background locals: eight rolled from one faction.
  if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }
  npx.cmd tsx tools/cli.ts batch --style chibi --faction-file (Join-Path $PSScriptRoot "factions\townsfolk.badfaction.json") --role npc `
      --count 8 --seed 1000 --clips $clips --recipes --detail medium --out $tmp
  $i = 0
  foreach ($f in Get-ChildItem $tmp -Filter *.glb | Sort-Object Name) { Copy-Item $f.FullName (Join-Path $Out ("local_{0:d2}.glb" -f $i)) -Force; $i++ }
} finally { Pop-Location }
Write-Host "NPCs written to $Out"
