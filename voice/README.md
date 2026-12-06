# BLACKWATER voices

Everyone in the swamp needs a voice. Here's how they get one, in three steps.

1. **Export the lines** (again, whenever `data/npcs.json` changes):
   `python tools\export_voice_lines.py` writes `blackwater_dialogue.csv` / `.json` here, 211 lines.
   It checks every line id against NoorVox's rules and refuses to write anything if one is broken.

2. **Cast the voices.** Open `voices.md`. Each character has a description and audition lines you can paste into
   `noorvox voices design --name bw_earl --description "…" --text "…"` or into the studio's Voice lab.
   Keep the suggested ids (`bw_earl`, `bw_agnes`, …), or change the `$Cast` table at the top of `make_voices.ps1`.

3. **Make the clips:** `.\voice\make_voices.ps1` (add `-Model chatterbox-english` or `-Model chatterbox-turbo` to use Chatterbox instead of
   Qwen3-TTS Base). It creates the NoorVox project in `voice\project`, imports the lines, casts everyone, generates and
   approves the takes, and copies the clips to `Assets\Voice\<lineId>.wav`, e.g. `Assets\Voice\earl_boggins_intro_1.wav`.

Re-running is safe: only new line ids get imported, finished takes are reused, an interrupted run resumes where it stopped,
and approvals you picked by hand in the studio stay put. Don't like a take? Open `voice\project` in the NoorVox studio, make or
approve a different take, and run step 3 again. Changed a line's *text* in npcs.json? The script warns you; edit it in the
project too (the line goes stale), then regenerate.

Convention for the game: the clip for a line is `Assets/Voice/<lineId>.wav`, with the same ids as in the CSV.
`voice\project` holds the takes (lots of WAVs): keep it out of git if it gets big.
