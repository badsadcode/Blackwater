#!/bin/sh
# Scripted play-through: tools/test.sh drive|encounter|talk  -> TEST lines + captures/*.png
G=${GODOT:-/d/GODOT472/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe}
cd "$(dirname "$0")/.." && timeout 300 "$G" --path . --resolution 1600x900 -- --test="$1" 2>&1 | grep -v "Unreferenced static" | grep -E "TEST|CAPTURE|ERROR|SCRIPT ERROR|SHADER ERROR|Exception|   at " | head -60
