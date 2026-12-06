using Godot;

namespace Blackwater;

/// <summary>Player settings (user://settings.cfg): mouse sensitivity and volumes.</summary>
public sealed class Settings
{
    public float MouseSensitivity = 1f, Master = 0.9f, Music = 0.7f, Voice = 1f;
    const string Path = "user://settings.cfg";

    public static Settings Load()
    {
        var s = new Settings();
        var cf = new ConfigFile();
        if (cf.Load(Path) == Error.Ok)
        {
            s.MouseSensitivity = (float)cf.GetValue("input", "mouse", 1f);
            s.Master = (float)cf.GetValue("audio", "master", 0.9f);
            s.Music = (float)cf.GetValue("audio", "music", 0.7f);
            s.Voice = (float)cf.GetValue("audio", "voice", 1f);
        }
        return s;
    }

    public void Save()
    {
        var cf = new ConfigFile();
        cf.SetValue("input", "mouse", MouseSensitivity);
        cf.SetValue("audio", "master", Master);
        cf.SetValue("audio", "music", Music);
        cf.SetValue("audio", "voice", Voice);
        cf.Save(Path);
    }

    public void Apply()
    {
        void Set(string bus, float v) { int i = AudioServer.GetBusIndex(bus); if (i >= 0) AudioServer.SetBusVolumeDb(i, Mathf.LinearToDb(Mathf.Max(v, 0.0001f))); }
        Set("Master", Master); Set("Music", Music); Set("Voice", Voice);
    }
}
