using System.Collections.Generic;
using Godot;

namespace Blackwater;

/// <summary>
/// Sound helper: streams from Assets/Audio/&lt;name&gt;.wav (made by tools/make_audio.py; replace any file with a
/// recording of the same name). Missing files are simply silent. Loops are set up here (WAV loop points).
/// Buses: Master ← Music, Sfx, Ambience, Voice (created at start-up by <see cref="SetupBuses"/>).
/// </summary>
public static class Sfx
{
    static readonly Dictionary<string, AudioStream> Cache = new();
    static readonly RandomNumberGenerator Rng = new();

    public static void SetupBuses()
    {
        foreach (var name in new[] { "Music", "Sfx", "Ambience", "Voice" })
        {
            if (AudioServer.GetBusIndex(name) >= 0) continue;
            int i = AudioServer.BusCount;
            AudioServer.AddBus(i);
            AudioServer.SetBusName(i, name);
            AudioServer.SetBusSend(i, "Master");
        }
        // A touch of space on effects: the swamp is a big wet room.
        int sfx = AudioServer.GetBusIndex("Sfx");
        if (AudioServer.GetBusEffectCount(sfx) == 0)
            AudioServer.AddBusEffect(sfx, new AudioEffectReverb { RoomSize = 0.55f, Damping = 0.6f, Wet = 0.12f, Dry = 1f, Spread = 0.8f });
    }

    public static AudioStream Get(string name, bool loop = false)
    {
        string key = name + (loop ? "#loop" : "");
        if (Cache.TryGetValue(key, out var s)) return s;
        string path = $"res://Assets/Audio/{name}.wav";
        if (!ResourceLoader.Exists(path)) { Cache[key] = null; return null; }
        var stream = GD.Load<AudioStream>(path);
        if (loop && stream is AudioStreamWav wav)
        {
            wav = (AudioStreamWav)wav.Duplicate();
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = 0;
            wav.LoopEnd = (int)(wav.GetLength() * wav.MixRate);
            stream = wav;
        }
        Cache[key] = stream;
        return stream;
    }

    public static AudioStreamPlayer3D Player3D(string name, bool loop = false, float db = 0f, float unitSize = 10f, string bus = "Sfx") =>
        new() { Stream = Get(name, loop), VolumeDb = db, UnitSize = unitSize, Bus = bus, MaxDistance = 600f, AttenuationFilterCutoffHz = 9000f, AttenuationFilterDb = -18f };

    /// <summary>One-shot at a place in the world (the player cleans itself up).</summary>
    public static void At(Vector3 pos, string name, float db = 0f, float unitSize = 10f, float pitchJitter = 0.08f)
    {
        var stream = Get(name);
        if (stream == null || Main.Instance == null) return;
        var p = new AudioStreamPlayer3D { Stream = stream, VolumeDb = db, UnitSize = unitSize, Bus = "Sfx", MaxDistance = 1500f, PitchScale = 1f + Rng.RandfRange(-pitchJitter, pitchJitter) };
        Main.Instance.AddChild(p);
        p.GlobalPosition = pos;
        p.Finished += p.QueueFree;
        p.Play();
    }

    /// <summary>One-shot, not positioned (UI, stingers).</summary>
    public static void Play2D(string name, float db = 0f, string bus = "Sfx")
    {
        var stream = Get(name);
        if (stream == null || Main.Instance == null) return;
        var p = new AudioStreamPlayer { Stream = stream, VolumeDb = db, Bus = bus };
        Main.Instance.AddChild(p);
        p.Finished += p.QueueFree;
        p.Play();
    }

    public static AudioStreamPlayer Loop2D(Node parent, string name, float db, string bus)
    {
        var p = new AudioStreamPlayer { Stream = Get(name, true), VolumeDb = db, Bus = bus };
        parent.AddChild(p);
        if (p.Stream != null) p.Play();
        return p;
    }
}
