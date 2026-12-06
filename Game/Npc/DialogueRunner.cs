using System;
using System.Collections.Generic;
using Blackwater.Core;
using Godot;

namespace Blackwater.Npc;

/// <summary>
/// Runs conversations: asks <see cref="GameProgress.NextConversation"/> what an NPC says, shows it line by line
/// (subtitles with the speaker's name; plays Assets/Voice/&lt;lineId&gt;.wav from NoorVox when it exists), makes the
/// speaker gesture, offers Accept/Decline on quest offers, and applies the outcome (start / complete quests).
/// Advance: E, Space or click. Skip the rest: Tab.
/// </summary>
public partial class DialogueRunner : Node
{
    public bool Active { get; private set; }
    Main M => Main.Instance;
    GameProgress P => M.Progress;
    GameData D => M.Data;

    readonly Dictionary<string, Npc> _npcs = new();
    readonly Queue<GameData.Line> _queue = new();
    Action _then;
    Npc _talker;
    AudioStreamPlayer _voice;
    bool _choosing;
    float _lineTime, _localCool;

    public override void _Ready()
    {
        _voice = new AudioStreamPlayer { Bus = "Voice", VolumeDb = 2f };
        AddChild(_voice);
    }

    public void Register(Npc n) => _npcs[n.Id] = n;

    public void Talk(Npc npc)
    {
        if (Active) return;
        if (npc.Data == null)
        {
            if (_localCool > 0f) return;
            _localCool = 3f;
            M.Ui.Subtitle("Local", npc.LocalLine(), 3f);
            npc.SetTalking(true, M.Player.GlobalPosition);
            GetTree().CreateTimer(3.0).Timeout += () => npc.SetTalking(false, Vector3.Zero);
            return;
        }
        string id = npc.Data.TalkVia ?? npc.Id;
        _talker = _npcs.TryGetValue(id, out var t) ? t : npc;
        var conv = P.NextConversation(D, id);
        if (conv.Lines.Count == 0) return;
        Active = true;
        M.Player.InputLocked = true;
        foreach (var n in _npcs.Values) if (n.Id == id || n.Data?.TalkVia == id || n.Data?.Partner == id) n.SetTalking(true, M.Player.GlobalPosition);
        Say(conv.Lines, () => AfterLines(conv));
    }

    void AfterLines(GameProgress.Conversation conv)
    {
        P.Heard(conv);
        var npc = D.Npcs[conv.Npc];
        switch (conv.Kind)
        {
            case GameProgress.TalkKind.Offer:
                var q = D.FindQuest(conv.Quest);
                _choosing = true;
                M.Ui.Choices(new[] { D.ChoiceAccept, D.ChoiceDecline }, i =>
                {
                    _choosing = false;
                    var talk = npc.Quests[q.Id];
                    if (i == 0) { P.StartQuest(q); Say(talk.Accept, () => { End(); M.Game.OnQuestStarted(q); }); }
                    else Say(talk.Decline, End);
                });
                break;
            case GameProgress.TalkKind.Complete:
                var cq = D.FindQuest(conv.Quest);
                var rewards = P.CompleteQuest(D, cq);
                End();
                M.Game.OnQuestCompleted(cq, rewards);
                break;
            default:
                End();
                break;
        }
    }

    void End()
    {
        Active = false;
        _voice.Stop();
        M.Ui.HideDialogue();
        M.Player.InputLocked = false;
        foreach (var n in _npcs.Values) n.SetTalking(false, Vector3.Zero);
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    void Say(List<GameData.Line> lines, Action then)
    {
        _queue.Clear();
        foreach (var l in lines) _queue.Enqueue(l);
        _then = then;
        Next();
    }

    void Next()
    {
        if (_queue.Count == 0) { var t = _then; _then = null; t?.Invoke(); return; }
        var line = _queue.Dequeue();
        string name = D.Npcs.TryGetValue(line.Speaker, out var sp) ? sp.Name : line.Speaker;
        M.Ui.ShowLine(name, line.Text);
        _lineTime = 0f;
        var stream = Voice(line.Id);
        _voice.Stream = stream;
        if (stream != null) _voice.Play(); else _voice.Stop();
        if (_npcs.TryGetValue(line.Speaker, out var who)) who.Gesture();
        Sfx.Play2D("dialogue_blip", -14f);
    }

    /// <summary>NoorVox clips: Assets/Voice/&lt;lineId&gt;.wav (imported, or loaded raw if added after import).</summary>
    static AudioStream Voice(string id)
    {
        string res = $"res://Assets/Voice/{id}.wav";
        if (ResourceLoader.Exists(res)) return GD.Load<AudioStream>(res);
        string abs = ProjectSettings.GlobalizePath(res);
        if (System.IO.File.Exists(abs)) return AudioStreamWav.LoadFromFile(abs);
        return null;
    }

    public override void _Process(double delta)
    {
        _localCool -= (float)delta;
        if (Active) _lineTime += (float)delta;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Active || _choosing) return;
        bool advance = (e is InputEventKey k && k.Pressed && !k.Echo && (k.PhysicalKeycode is Key.E or Key.Space or Key.Enter))
                    || (e is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left);
        bool skip = e is InputEventKey s && s.Pressed && !s.Echo && s.PhysicalKeycode == Key.Tab;
        if (skip) { while (_queue.Count > 0) _queue.Dequeue(); _voice.Stop(); Next(); GetViewport().SetInputAsHandled(); return; }
        if (!advance || _lineTime < 0.15f) return;
        GetViewport().SetInputAsHandled();
        // First press finishes the typewriter; the next one moves on.
        if (!M.Ui.LineFullyShown()) { M.Ui.FinishLine(); return; }
        Next();
    }
}
