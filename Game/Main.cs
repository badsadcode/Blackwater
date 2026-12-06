using System;
using System.Collections.Generic;
using Blackwater.Core;
using Blackwater.World;
using Godot;

namespace Blackwater;

/// <summary>
/// Entry point. Builds the whole game in code (no hand-made scenes to keep in sync):
/// data → terrain → water → environment → settlements → vegetation → boat → player → NPCs → creature → UI.
///
/// Command line (after `--`): --capture=name@x,y,z>tx,ty,tz[@hour] (several separated by ';') takes screenshots
/// into captures/ and quits.
/// </summary>
public partial class Main : Node3D
{
	public static Main Instance { get; private set; }
	public WorldData World;
	public TerrainField Field;
	public GameData Data;
	public GameProgress Progress = new();
	public EnvironmentRig Env;
	public Water Water;
	public TerrainView Terrain;
	public Vegetation Vegetation;
	public Debug.FlyCamera FlyCam;

	readonly List<(string name, Vector3 pos, Vector3 target, float hour)> _captures = new();
	int _captureFrame;

	public override void _Ready()
	{
		Instance = this;
		string dataDir = ProjectSettings.GlobalizePath("res://data");
		World = WorldData.LoadFile(System.IO.Path.Combine(dataDir, "world.json"));
		Data = GameData.LoadDir(dataDir);
		Field = new TerrainField(World);

		Env = new EnvironmentRig { Name = "Environment" };
		AddChild(Env);
		Terrain = new TerrainView { Name = "Terrain" };
		AddChild(Terrain);
		Terrain.Build(Field);
		Water = new Water { Name = "Water" };
		AddChild(Water);
		Vegetation = new Vegetation { Name = "Vegetation" };
		AddChild(Vegetation);
		Vegetation.Build(Field, World);

		FlyCam = new Debug.FlyCamera { Name = "FlyCam", Far = 4000f, Near = 0.05f, Fov = 70f };
		AddChild(FlyCam);
		var start = World.FindPoi(World.StartPoi);
		FlyCam.LookFrom(new Vector3(start.DockX + 30, 6, start.DockZ + 30), new Vector3(start.X, 1, start.Z));
		FlyCam.Active = true; FlyCam.MakeCurrent();

		ParseCommandLine();
	}

	void ParseCommandLine()
	{
		foreach (var arg in OS.GetCmdlineUserArgs())
		{
			if (!arg.StartsWith("--capture=")) continue;
			foreach (var spec in arg["--capture=".Length..].Split(';'))
			{
				// name@x,y,z>tx,ty,tz@hour
				var parts = spec.Split('@');
				var pt = parts[1].Split('>');
				Vector3 V(string s) { var c = s.Split(','); return new Vector3(float.Parse(c[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(c[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(c[2], System.Globalization.CultureInfo.InvariantCulture)); }
				float hour = parts.Length > 2 ? float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) : 18.5f;
				_captures.Add((parts[0], V(pt[0]), V(pt[1]), hour));
			}
		}
	}

	public override void _Process(double delta)
	{
		if (_captures.Count > 0) RunCaptures();
	}

	void RunCaptures()
	{
		var c = _captures[0];
		if (_captureFrame == 0) { Env.Hour = c.hour; Env.TimeScale = 0f; FlyCam.LookFrom(c.pos, c.target); FlyCam.MakeCurrent(); }
		_captureFrame++;
		if (_captureFrame < 90) return;   // let streaming, fog and temporal filters settle
		var img = GetViewport().GetTexture().GetImage();
		string dir = ProjectSettings.GlobalizePath("res://captures");
		System.IO.Directory.CreateDirectory(dir);
		img.SavePng(System.IO.Path.Combine(dir, c.name + ".png"));
		GD.Print($"CAPTURE {c.name}");
		_captures.RemoveAt(0);
		_captureFrame = 0;
		if (_captures.Count == 0) GetTree().Quit();
	}
}
