@echo off
rem Double-click to play Blackwater. Builds the game, then starts it.
rem If Godot lives somewhere else, change the line below.
set GODOT=D:\GODOT472\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\play.ps1" -Godot "%GODOT%" %*
if errorlevel 1 pause
