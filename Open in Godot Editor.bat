@echo off
rem Double-click to open the Blackwater project in the Godot editor.
set GODOT=D:\GODOT472\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe
cd /d "%~dp0"
start "" "%GODOT%" --path "%~dp0" --editor
