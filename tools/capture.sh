#!/bin/sh
# Screenshots: tools/capture.sh "name@x,y,z>tx,ty,tz@hour;..."  -> captures/name.png
G=${GODOT:-/d/GODOT472/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe}
cd "$(dirname "$0")/.." && timeout 400 "$G" --path . --resolution 1600x900 -- --capture="$1" 2>&1 | grep -E "CAPTURE|ERROR|SCRIPT ERROR|SHADER ERROR|error" | head -30
