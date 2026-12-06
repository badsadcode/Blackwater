#!/usr/bin/env python3
"""Export BLACKWATER dialogue (data/npcs.json) as NoorVox dialogue imports.

Writes into voice/:
  blackwater_dialogue.csv   NoorVox dialogue CSV  (line_id,character,text,set,notes)
  blackwater_dialogue.json  NoorVox dialogue JSON ({ "lines": [ {lineId, character, text, set, notes} ] })

Line ids (also the clip file names: Assets/Voice/<lineId>.wav):
  intro                       -> <npc>_intro_<n>
  quests.<qid>.<part>         -> <npc>_q_<qid>_<part>_<n>        part: offer/accept/decline/waiting/complete
  milestones.<kind:key>       -> <npc>_m_<kind>_<key>_<n>        ':' becomes '_'
  chatter (list of lists)     -> <npc>_chatter_<i>_<n>
  ending                      -> <npc>_ending_<n>
  letter.lines                -> letter_<n>                      (narrator)
  notes[]                     -> <note id>, e.g. note_delta      (narrator, "<title>. <text>")
n and i count from 1. A line starting with "@clyde " is spoken by npc "clyde" but keeps the id of the
conversation it is in. The id rules are NoorVox's (src/NoorVox.Core/Projects/ProjectStore.cs IsValidId).

Usage:  python tools/export_voice_lines.py      (stdlib only; run from anywhere)
"""
import csv
import json
import re
import sys
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "data" / "npcs.json"
OUT_DIR = ROOT / "voice"

NARRATOR = "narrator"
NARRATION_SET = "narration"
QUEST_PARTS = ("offer", "accept", "decline", "waiting", "complete")

# Short delivery direction per speaker. Goes into the CSV "notes" column (editorial, never spoken).
DIRECTIONS = {
    "earl_boggins": "old Louisiana boat mechanic; warm, gravelly, unhurried, bone-dry humour",
    "sheriff_pickett": "self-appointed small-town sheriff; East Texas drawl, tired authority, deadpan",
    "sister_agnes": "78-year-old nun; crisp, clipped, stern, unflappable; jokes delivered with zero smile",
    "walter_mcgraw": "cheerful sawmill engineer; Appalachian twang, fast, chipper about terrible accidents",
    "delilah_crowe": "fiercely competitive fisherwoman; Gulf Coast drawl, brash, proud, in denial",
    "milton_graves": "paranoid amateur historian; Southern gentleman gone nervous, quick, hushed, conspiratorial",
    "vernon": "small-time smuggler; Cajun-tinged, fast-talking, defensive, exasperated with Clyde",
    "clyde": "Vernon's partner; slow, earnest, dim but sincere, soft Cajun drawl",
    "dr_finch": "flustered lab scientist; educated, non-Southern, rapid, euphemistic, nervous laugh energy",
    "old_lenny": "ancient lighthouse keeper; thin, creaky Cajun voice, slow, dreamy, oddly serene",
    "buck_hensley": "big lumberjack foreman; deep backwoods Mississippi voice, low and wary, half-whispering",
    "mabel_rook": "practical shopkeeper; brisk New Orleans-ish warmth, sharp, sardonic, calls you 'dear'",
    NARRATOR: "dry old-radio storyteller; measured, warm baritone, deadpan; reads letters and notes",
}

ID_PATTERN = re.compile(r"^[A-Za-z0-9][A-Za-z0-9_.-]{0,79}$")  # NoorVox: max 80, starts alnum, no '..'
SPEAKER_PREFIX = re.compile(r"^@([a-z0-9_]+)\s+(.*)$", re.S)


class ExportError(Exception):
    pass


def collect(data):
    """Return the list of line dicts in a stable, readable order."""
    npcs = data["npcs"]
    lines = []

    def add(line_id, speaker, text, set_name):
        lines.append({"lineId": line_id, "character": speaker, "text": text, "set": set_name})

    def add_conversation(npc_id, base_id, texts, poi):
        if not isinstance(texts, list):
            raise ExportError(f"{base_id}: expected a list of lines, got {type(texts).__name__}")
        for n, raw in enumerate(texts, 1):
            if not isinstance(raw, str):
                raise ExportError(f"{base_id}_{n}: line is not a string")
            speaker, text = npc_id, raw
            m = SPEAKER_PREFIX.match(raw)
            if m:
                speaker, text = m.group(1), m.group(2)
                if speaker not in npcs:
                    raise ExportError(f"{base_id}_{n}: '@{speaker}' is not an npc id in npcs.json")
            elif raw.startswith("@"):
                raise ExportError(f"{base_id}_{n}: malformed '@speaker' prefix: {raw[:30]!r}")
            text = " ".join(text.split())
            if not text:
                raise ExportError(f"{base_id}_{n}: empty text")
            add(f"{base_id}_{n}", speaker, text, poi)

    for npc_id, npc in npcs.items():
        poi = npc.get("poi") or NARRATION_SET
        if "intro" in npc:
            add_conversation(npc_id, f"{npc_id}_intro", npc["intro"], poi)
        for qid, quest in (npc.get("quests") or {}).items():
            unknown = set(quest) - set(QUEST_PARTS)
            if unknown:
                raise ExportError(f"{npc_id}.quests.{qid}: unknown part(s) {sorted(unknown)}")
            for part in QUEST_PARTS:
                if part in quest:
                    add_conversation(npc_id, f"{npc_id}_q_{qid}_{part}", quest[part], poi)
        for key, texts in (npc.get("milestones") or {}).items():
            add_conversation(npc_id, f"{npc_id}_m_{key.replace(':', '_')}", texts, poi)
        for i, convo in enumerate(npc.get("chatter") or [], 1):
            add_conversation(npc_id, f"{npc_id}_chatter_{i}", convo, poi)
        if "ending" in npc:
            add_conversation(npc_id, f"{npc_id}_ending", npc["ending"], poi)

    letter = data.get("letter")
    if letter:
        for n, text in enumerate(letter["lines"], 1):
            add(f"letter_{n}", NARRATOR, " ".join(text.split()), NARRATION_SET)

    for note in data.get("notes") or []:
        title, text = note["title"].strip(), " ".join(note["text"].split())
        joined = f"{title}. {text}" if not title.endswith((".", "!", "?")) else f"{title} {text}"
        add(note["id"], NARRATOR, joined, NARRATION_SET)

    return lines


def validate(lines):
    problems = []
    seen = {}
    for ln in lines:
        lid = ln["lineId"]
        if not ID_PATTERN.match(lid) or ".." in lid:
            problems.append(f"invalid line id {lid!r} (letters, digits, _ - . ; max 80; start alnum; no '..')")
        key = lid.lower()  # NoorVox compares ids case-insensitively
        if key in seen:
            problems.append(f"duplicate line id {lid!r}")
        seen[key] = True
        if ln["character"] not in DIRECTIONS:
            problems.append(f"{lid}: speaker {ln['character']!r} has no entry in DIRECTIONS (add one)")
        if not ln["text"].strip():
            problems.append(f"{lid}: empty text")
    if problems:
        raise ExportError("line id / content check failed:\n  " + "\n  ".join(problems))


def main():
    data = json.loads(SOURCE.read_text(encoding="utf-8"))
    lines = collect(data)
    validate(lines)
    for ln in lines:
        ln["notes"] = DIRECTIONS[ln["character"]]

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    csv_path = OUT_DIR / "blackwater_dialogue.csv"
    with csv_path.open("w", encoding="utf-8", newline="") as f:
        w = csv.writer(f, quoting=csv.QUOTE_MINIMAL, lineterminator="\r\n")
        w.writerow(["line_id", "character", "text", "set", "notes"])
        for ln in lines:
            w.writerow([ln["lineId"], ln["character"], ln["text"], ln["set"], ln["notes"]])

    json_path = OUT_DIR / "blackwater_dialogue.json"
    json_path.write_text(json.dumps({"lines": lines}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    per_char = Counter(ln["character"] for ln in lines)
    print(f"Wrote {len(lines)} lines -> {csv_path}")
    print(f"                 -> {json_path}")
    for ch, n in sorted(per_char.items(), key=lambda kv: (-kv[1], kv[0])):
        print(f"  {ch:<16} {n:>4}")
    long = [ln for ln in lines if len(ln["text"]) > 250]
    for ln in long:
        print(f"  long line ({len(ln['text'])} chars): {ln['lineId']}")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except ExportError as e:
        print(f"ERROR: {e}", file=sys.stderr)
        sys.exit(1)
