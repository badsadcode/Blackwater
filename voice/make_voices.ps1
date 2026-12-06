# BLACKWATER: turn voice\blackwater_dialogue.csv into Assets\Voice\<lineId>.wav with NoorVox.
#
# Run this AFTER you have made the voices in voices.md (ids bw_earl, bw_pickett, ...).
#   .\voice\make_voices.ps1                                   # Qwen3-TTS 1.7B Base (designed / lab voices)
#   .\voice\make_voices.ps1 -Model chatterbox-english         # or chatterbox-turbo
#   .\voice\make_voices.ps1 -AllowMissing                     # export whatever is approved, list the rest
#
# Safe to re-run: the project is created once, only NEW line ids are imported, matching takes are reused
# (--policy missing), approvals you made by hand are never replaced, and an interrupted job is resumed.
# Clips in Assets\Voice are refreshed from the newest export (same file names, overwritten).
param(
    [string]$Noorvox = "E:\Apps\NoorVox\noorvox.exe",
    # Designed / cloned / Voice-lab voices are voice profiles: they only work with models that can clone,
    # i.e. qwen3-tts-1.7b-base (or -0.6b-base), chatterbox-english, chatterbox-multilingual, chatterbox-turbo.
    [string]$Model = "qwen3-tts-1.7b-base",
    [string]$ProjectDir = (Join-Path $PSScriptRoot "project"),
    [string]$Csv = (Join-Path $PSScriptRoot "blackwater_dialogue.csv"),
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "Assets\Voice"),
    [switch]$AllowMissing
)

# ---- Speaker -> NoorVox voice id. Edit freely. Speaker ids are the "character" column of the CSV. ----
$Cast = [ordered]@{
    earl_boggins    = "bw_earl"
    sheriff_pickett = "bw_pickett"
    sister_agnes    = "bw_agnes"
    walter_mcgraw   = "bw_walter"
    delilah_crowe   = "bw_delilah"
    milton_graves   = "bw_milton"
    vernon          = "bw_vernon"
    clyde           = "bw_clyde"
    dr_finch        = "bw_finch"
    old_lenny       = "bw_lenny"
    buck_hensley    = "bw_buck"
    mabel_rook      = "bw_mabel"
    narrator        = "bw_narrator"
}
$ProjectTitle = "Blackwater Dialogue"

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

# Runs noorvox with --json --quiet and returns the envelope. Exit codes in -Allow don't throw.
function Invoke-NoorVoxRaw {
    param([string[]]$Arguments, [int[]]$Allow = @(0))
    $out = & $Noorvox @Arguments --json --quiet
    $code = $LASTEXITCODE
    $r = $null
    try { $r = ($out -join "`n") | ConvertFrom-Json } catch { }
    if ($null -eq $r) { throw "noorvox $($Arguments[0]) $($Arguments[1]) -> exit $code, no JSON on stdout: $out" }
    $r | Add-Member -NotePropertyName exitCode -NotePropertyValue $code -Force
    if ($Allow -notcontains $code) {
        throw "noorvox $($Arguments -join ' ') -> exit $code ($($r.code)): $($r.message)"
    }
    foreach ($w in @($r.warnings)) { if ($w) { Write-Warning "noorvox: $w" } }
    $r
}
function Invoke-NoorVox { (Invoke-NoorVoxRaw -Arguments $args).data }

function Get-SegmentList {
    $d = Invoke-NoorVox projects show --project $ProjectDir --segments
    foreach ($sec in @($d.sections)) { foreach ($sc in @($sec.scenes)) { foreach ($seg in @($sc.segments)) { $seg } } }
}

# Runs a generate/resume command; resumes once more if it reports exit 11 (cancelled/interrupted).
function Invoke-Generation([string[]]$Arguments) {
    $r = Invoke-NoorVoxRaw -Arguments $Arguments -Allow @(0, 8, 11)
    if ($r.exitCode -eq 11) {
        Write-Host "Job $($r.data.jobId) was interrupted; resuming it..."
        $r = Invoke-NoorVoxRaw -Arguments @("jobs", "resume", "--project", $ProjectDir, "--job", $r.data.jobId) -Allow @(0, 8, 11)
        if ($r.exitCode -eq 11) { throw "Interrupted again. Re-run this script to resume (or: $($r.data.resume))." }
    }
    $j = $r.data.job
    Write-Host ("  job {0}: {1} done, {2} generated, {3} reused, {4} failed of {5}" -f $j.jobId, $j.done, $j.generated, $j.reused, $j.failed, $j.total)
    if ($r.exitCode -eq 8) {
        $bad = @($r.data.items | Where-Object { $_.state -eq "failed" })
        $bad | ForEach-Object { Write-Warning "  failed: $($_.segmentId): $($_.error)" }
        throw "$($bad.Count) line(s) failed to generate. Good ones are kept; fix the cause and re-run (failed lines are retried)."
    }
}

# ---- 0. Preflight ---------------------------------------------------------------------------------------
if (-not (Test-Path $Noorvox)) {
    $cmd = Get-Command noorvox -ErrorAction SilentlyContinue
    if ($cmd) { $Noorvox = $cmd.Source } else { throw "noorvox.exe not found at $Noorvox. Pass -Noorvox <path>." }
}
if (-not (Test-Path $Csv)) { throw "$Csv not found. Run: python tools\export_voice_lines.py" }
$v = Invoke-NoorVox version
Write-Host "NoorVox $($v.version)  model: $Model  project: $ProjectDir"

$installed = @((Invoke-NoorVox voices list --model $Model).voices | ForEach-Object { $_.id })
$missingVoices = @($Cast.Values | Where-Object { $installed -notcontains $_ } | Sort-Object -Unique)
if ($missingVoices.Count) {
    throw "These voices don't exist for ${Model}: $($missingVoices -join ', '). Make them first (see voices.md), or edit `$Cast."
}

# ---- 1. Project -----------------------------------------------------------------------------------------
$isNew = -not (Test-Path (Join-Path $ProjectDir "noorvox.project.json"))
if ($isNew) {
    Invoke-NoorVox projects create --path $ProjectDir --title $ProjectTitle --kind dialogue --model $Model --voice $Cast["narrator"] | Out-Null
    Write-Host "Created project."
} else {
    # Keep the project on the requested model (whole-project cast; --model can't be combined with --speaker).
    Invoke-NoorVox projects cast --project $ProjectDir --model $Model --voice $Cast["narrator"] | Out-Null
}

# ---- 2. Import (only line ids the project doesn't have yet) ----------------------------------------------
$rows = @(Import-Csv -Path $Csv -Encoding UTF8)
if ($isNew) {
    $imp = Invoke-NoorVox projects import --project $ProjectDir --file $Csv
    Write-Host "Imported $($rows.Count) lines into $(@($imp.sections).Count) sets."
} else {
    $existing = @{}
    foreach ($seg in Get-SegmentList) { $existing[$seg.segmentId.ToLowerInvariant()] = $seg }
    $new = @($rows | Where-Object { -not $existing.ContainsKey($_.line_id.ToLowerInvariant()) })
    foreach ($row in $rows) {
        $seg = $existing[$row.line_id.ToLowerInvariant()]
        if ($seg -and $seg.text -ne $row.text) {
            Write-Warning "Text changed in npcs.json but not in the project: $($row.line_id). Edit it in the studio (it becomes stale -> regenerate)."
        }
    }
    if ($new.Count) {
        $delta = Join-Path ([IO.Path]::GetTempPath()) ("blackwater_new_lines_{0:yyyyMMdd_HHmmss}.csv" -f (Get-Date))
        $new | Export-Csv -Path $delta -NoTypeInformation -Encoding UTF8
        Invoke-NoorVox projects import --project $ProjectDir --file $delta | Out-Null
        Remove-Item $delta
        Write-Host "Imported $($new.Count) new line(s)."
    } else {
        Write-Host "No new lines to import."
    }
}

# ---- 3. Cast ---------------------------------------------------------------------------------------------
$speakers = @((Invoke-NoorVox projects show --project $ProjectDir).speakers)
foreach ($sp in $speakers) {
    $voice = $Cast[$sp.speakerId]
    if (-not $voice) { throw "Speaker '$($sp.speakerId)' has no voice in `$Cast. Add it at the top of this script." }
    Invoke-NoorVox projects cast --project $ProjectDir --speaker $sp.speakerId --voice $voice | Out-Null
}
Write-Host "Cast $($speakers.Count) speakers."

# ---- 4. Generate (resume interrupted jobs first, so one job history is kept) ----------------------------
$jobs = @((Invoke-NoorVox jobs list --project $ProjectDir).jobs)
foreach ($j in @($jobs | Where-Object { $_.state -eq "interrupted" })) {
    Write-Host "Resuming interrupted job $($j.jobId)..."
    Invoke-Generation @("jobs", "resume", "--project", $ProjectDir, "--job", $j.jobId)
}
Write-Host "Generating (approves new takes only where nothing is approved yet)..."
Invoke-Generation @("generate", "--project", $ProjectDir, "--approve")

$s = Invoke-NoorVox projects show --project $ProjectDir
Write-Host ("Approved {0} of {1} lines, {2:N1} s of audio. Stale: {3}." -f $s.counts.approved, $s.segments, ($s.approvedDurationMs / 1000), $s.counts.stale)

# ---- 5. Export clips (<lineId>.wav into a timestamped folder) and copy them into Assets\Voice -----------
$exportArgs = @("export", "clips", "--project", $ProjectDir)
if ($AllowMissing) { $exportArgs += "--allow-missing" }
$c = (Invoke-NoorVoxRaw -Arguments $exportArgs).data
if (@($c.missing).Count) { Write-Warning "Not exported (no approved take): $(@($c.missing) -join ', ')" }

New-Item -ItemType Directory -Force $OutDir | Out-Null
$wavs = @(Get-ChildItem -LiteralPath $c.outputDir -Filter *.wav -File)
foreach ($w in $wavs) { Copy-Item -LiteralPath $w.FullName -Destination (Join-Path $OutDir $w.Name) -Force }
Write-Host "Copied $($wavs.Count) clip(s) to $OutDir  (export: $($c.outputDir))"
