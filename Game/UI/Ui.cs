using System;
using System.Collections.Generic;
using System.Linq;
using Blackwater.Core;
using Godot;

namespace Blackwater.UI;

/// <summary>
/// Every screen in the game, built in code. Style: dark, damp, amber-lit; serif titles (Georgia), plain body text.
///   HUD: health, hull, scrap, weapon and heat, interaction prompt, quest tracker, throttle gauge at the wheel.
///   Toasts, dialogue box with choices, local subtitles, the note reader, the workbench (upgrades, repairs,
///   weapons), the map (M), the pause menu with settings (Esc), the title screen, the letter, fades, the ending.
/// </summary>
public partial class Ui : CanvasLayer
{
    Main M => Main.Instance;
    GameProgress P => M.Progress;

    public static readonly Color Amber = new(1f, 0.72f, 0.32f);
    public static readonly Color Bone = new(0.86f, 0.83f, 0.74f);
    public static readonly Color Ink = new(0.05f, 0.05f, 0.04f, 0.82f);
    Font _serif, _sans;

    // HUD
    Control _hud;
    ProgressBar _health, _hull, _heat;
    Label _scrap, _weapon, _prompt, _questTitle, _questObj, _throttle, _speed, _clock;
    Control _gauge;
    ColorRect _vignette, _hitFlash;
    // Overlays
    VBoxContainer _toasts;
    PanelContainer _dialogue; Label _dlgName; RichTextLabel _dlgText; HBoxContainer _choiceRow; Label _dlgHint;
    Label _subtitle; float _subtitleT;
    Control _menu, _bench, _map, _note, _title, _letter, _fade, _ending, _settings;
    Label _fadeText;
    float _typeChars; bool _typing;
    readonly Dictionary<string, Control> _mapMarkers = new();
    TextureRect _mapImage; Control _mapPlayer;

    public bool AnyMenuOpen => _menu.Visible || _bench.Visible || _map.Visible || _note.Visible || _title.Visible || _letter.Visible || _ending.Visible || _settings.Visible;

    public override void _Ready()
    {
        Layer = 10;
        ProcessMode = ProcessModeEnum.Always;
        _serif = new SystemFont { FontNames = new[] { "Georgia", "Palatino Linotype", "Times New Roman", "serif" }, Antialiasing = TextServer.FontAntialiasing.Gray };
        _sans = new SystemFont { FontNames = new[] { "Segoe UI", "Arial", "sans-serif" } };
        var theme = new Theme { DefaultFont = _sans, DefaultFontSize = 18 };
        var root = new Control { Theme = theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        BuildHud(root);
        _toasts = new VBoxContainer { Position = new Vector2(40, 40), CustomMinimumSize = new Vector2(520, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _toasts.AddThemeConstantOverride("separation", 8);
        root.AddChild(_toasts);
        BuildDialogue(root);
        BuildBench(root);
        BuildMap(root);
        BuildNote(root);
        BuildMenu(root);
        BuildSettings(root);
        BuildTitle(root);
        BuildLetter(root);
        BuildEnding(root);
        BuildFade(root);
    }

    // ------------------------------------------------------------------ small builders

    Label L(string text, int size = 18, Color? color = null, bool serif = false, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = new Label { Text = text, HorizontalAlignment = align, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color ?? Bone);
        l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        l.AddThemeConstantOverride("shadow_offset_x", 2); l.AddThemeConstantOverride("shadow_offset_y", 2);
        if (serif) l.AddThemeFontOverride("font", _serif);
        return l;
    }

    static StyleBoxFlat Box(Color bg, Color? border = null, int radius = 4, int pad = 14)
    {
        var s = new StyleBoxFlat { BgColor = bg, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius, CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius };
        s.ContentMarginLeft = s.ContentMarginRight = pad; s.ContentMarginTop = s.ContentMarginBottom = pad * 0.7f;
        if (border != null) { s.BorderColor = border.Value; s.BorderWidthBottom = s.BorderWidthTop = s.BorderWidthLeft = s.BorderWidthRight = 1; }
        s.ShadowColor = new Color(0, 0, 0, 0.5f); s.ShadowSize = 8;
        return s;
    }

    PanelContainer Panel(Control parent, Color? bg = null)
    {
        var p = new PanelContainer();
        p.AddThemeStyleboxOverride("panel", Box(bg ?? Ink, new Color(Amber, 0.35f)));
        parent.AddChild(p);
        return p;
    }

    ProgressBar Bar(Color fill, float width)
    {
        var b = new ProgressBar { MinValue = 0, MaxValue = 100, ShowPercentage = false, CustomMinimumSize = new Vector2(width, 10) };
        b.AddThemeStyleboxOverride("background", Box(new Color(0, 0, 0, 0.55f), null, 2, 0));
        b.AddThemeStyleboxOverride("fill", Box(fill, null, 2, 0));
        return b;
    }

    Button Btn(string text, Action onPress, int size = 20)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(240, 44), FocusMode = Control.FocusModeEnum.None };
        b.AddThemeFontOverride("font", _serif);
        b.AddThemeFontSizeOverride("font_size", size);
        b.AddThemeColorOverride("font_color", Bone);
        b.AddThemeColorOverride("font_hover_color", Amber);
        b.AddThemeColorOverride("font_disabled_color", new Color(Bone, 0.35f));
        b.AddThemeStyleboxOverride("normal", Box(new Color(0.08f, 0.08f, 0.06f, 0.85f), new Color(Amber, 0.25f)));
        b.AddThemeStyleboxOverride("hover", Box(new Color(0.16f, 0.12f, 0.07f, 0.92f), Amber));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(0.25f, 0.17f, 0.08f, 0.95f), Amber));
        b.AddThemeStyleboxOverride("disabled", Box(new Color(0.05f, 0.05f, 0.05f, 0.6f)));
        b.Pressed += () => { Sfx.Play2D("ui_click", -6f); onPress(); };
        return b;
    }

    Control Screen(Control root, Color dim)
    {
        var c = new ColorRect { Color = dim, Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        c.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(c);
        return c;
    }

    static CenterContainer Center(Control parent)
    {
        var cc = new CenterContainer();
        cc.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        parent.AddChild(cc);
        return cc;
    }

    // ------------------------------------------------------------------ HUD

    void BuildHud(Control root)
    {
        _hud = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_hud);

        // Vignette and hit flash (the screen edge darkens with dread).
        _vignette = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = new Shader { Code = VignetteShader } } };
        _vignette.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _hud.AddChild(_vignette);
        _hitFlash = new ColorRect { Color = new Color(0.5f, 0f, 0f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _hitFlash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _hud.AddChild(_hitFlash);

        var dot = new ColorRect { Color = new Color(Bone, 0.7f), Size = new Vector2(4, 4), MouseFilter = Control.MouseFilterEnum.Ignore };
        dot.SetAnchorsPreset(Control.LayoutPreset.Center); dot.Position -= new Vector2(2, 2);
        _hud.AddChild(dot);

        _prompt = L("", 20, Bone, false, HorizontalAlignment.Center);
        _prompt.SetAnchorsPreset(Control.LayoutPreset.Center);
        _prompt.Position += new Vector2(-300, 40); _prompt.Size = new Vector2(600, 30);
        _hud.AddChild(_prompt);

        // Bottom left: health, hull, scrap.
        var bl = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        bl.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        bl.Position = new Vector2(40, -150); bl.AddThemeConstantOverride("separation", 6);
        _hud.AddChild(bl);
        bl.AddChild(L("HEALTH", 13, new Color(Bone, 0.7f)));
        _health = Bar(new Color(0.65f, 0.12f, 0.08f), 260); bl.AddChild(_health);
        bl.AddChild(L("HULL", 13, new Color(Bone, 0.7f)));
        _hull = Bar(new Color(0.55f, 0.42f, 0.22f), 260); bl.AddChild(_hull);
        _scrap = L("", 24, Amber, true); bl.AddChild(_scrap);

        // Bottom right: weapon and heat.
        var br = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        br.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        br.Position = new Vector2(-320, -110); br.AddThemeConstantOverride("separation", 6);
        _hud.AddChild(br);
        _weapon = L("", 22, Bone, true, HorizontalAlignment.Right); _weapon.CustomMinimumSize = new Vector2(280, 0); br.AddChild(_weapon);
        _heat = Bar(new Color(0.9f, 0.45f, 0.12f), 280); br.AddChild(_heat);

        // Top right: quest tracker and clock.
        var tr = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        tr.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        tr.Position = new Vector2(-460, 36); tr.CustomMinimumSize = new Vector2(420, 0);
        _hud.AddChild(tr);
        _clock = L("", 14, new Color(Bone, 0.55f), false, HorizontalAlignment.Right); tr.AddChild(_clock);
        _questTitle = L("", 22, Amber, true, HorizontalAlignment.Right); tr.AddChild(_questTitle);
        _questObj = L("", 17, Bone, false, HorizontalAlignment.Right); _questObj.AutowrapMode = TextServer.AutowrapMode.WordSmart; _questObj.CustomMinimumSize = new Vector2(420, 0); tr.AddChild(_questObj);

        // Throttle gauge (visible at the wheel).
        _gauge = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _gauge.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        _gauge.Position = new Vector2(-150, -120);
        _hud.AddChild(_gauge);
        _gauge.AddChild(L("THROTTLE", 13, new Color(Bone, 0.7f)));
        _throttle = L("", 20, Amber, false); _throttle.AddThemeFontOverride("font", _sans); _gauge.AddChild(_throttle);
        _speed = L("", 16, Bone); _gauge.AddChild(_speed);
        _gauge.AddChild(L("W/S throttle · A/D steer\nSpace neutral · H horn · L lights\nE leave", 13, new Color(Bone, 0.55f)));

        _subtitle = L("", 22, Bone, false, HorizontalAlignment.Center);
        _subtitle.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _subtitle.Position += new Vector2(-500, -190); _subtitle.Size = new Vector2(1000, 40);
        _hud.AddChild(_subtitle);
    }

    const string VignetteShader = @"shader_type canvas_item;
uniform float amount = 0.3;
uniform float pulse = 0.0;
void fragment() {
	vec2 d = UV - 0.5;
	float v = smoothstep(0.25, 0.85, length(d * vec2(1.2, 1.0)));
	COLOR = vec4(0.02, 0.0, 0.0, v * (amount + pulse * 0.25 * (0.5 + 0.5 * sin(TIME * 7.0))));
}";

    public void HitFlash(float strength) => _hitFlash.Color = new Color(0.45f, 0f, 0f, Mathf.Clamp(strength, 0f, 0.6f));

    public void Toast(string title, string body)
    {
        var p = Panel(_toasts);
        var v = new VBoxContainer(); p.AddChild(v);
        v.AddChild(L(title, 20, Amber, true));
        if (!string.IsNullOrEmpty(body)) { var b = L(body, 16, Bone); b.AutowrapMode = TextServer.AutowrapMode.WordSmart; b.CustomMinimumSize = new Vector2(480, 0); v.AddChild(b); }
        var tw = CreateTween();
        tw.TweenInterval(string.IsNullOrEmpty(body) ? 2.2 : 5.5);
        tw.TweenProperty(p, "modulate:a", 0f, 0.8f);
        tw.TweenCallback(Callable.From(p.QueueFree));
        while (_toasts.GetChildCount() > 4) _toasts.GetChild(0).QueueFree();
    }

    public void Subtitle(string name, string text, float seconds)
    {
        _subtitle.Text = $"{name}: {text}";
        _subtitleT = seconds;
    }

    // ------------------------------------------------------------------ dialogue

    void BuildDialogue(Control root)
    {
        _dialogue = new PanelContainer { Visible = false };
        _dialogue.AddThemeStyleboxOverride("panel", Box(new Color(0.03f, 0.03f, 0.025f, 0.86f), new Color(Amber, 0.3f), 6, 22));
        _dialogue.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _dialogue.Position = new Vector2(-560, -250); _dialogue.CustomMinimumSize = new Vector2(1120, 190);
        root.AddChild(_dialogue);
        var v = new VBoxContainer(); _dialogue.AddChild(v);
        v.AddThemeConstantOverride("separation", 10);
        _dlgName = L("", 26, Amber, true); v.AddChild(_dlgName);
        _dlgText = new RichTextLabel { FitContent = true, ScrollActive = false, CustomMinimumSize = new Vector2(1060, 70), BbcodeEnabled = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        _dlgText.AddThemeFontSizeOverride("normal_font_size", 23);
        _dlgText.AddThemeColorOverride("default_color", Bone);
        v.AddChild(_dlgText);
        _choiceRow = new HBoxContainer { Visible = false };
        _choiceRow.AddThemeConstantOverride("separation", 16);
        v.AddChild(_choiceRow);
        _dlgHint = L("E / click: continue    ·    Tab: skip", 13, new Color(Bone, 0.4f), false, HorizontalAlignment.Right);
        v.AddChild(_dlgHint);
    }

    public void ShowLine(string name, string text)
    {
        _dialogue.Visible = true;
        _choiceRow.Visible = false;
        _dlgHint.Visible = true;
        _dlgName.Text = name;
        _dlgText.Text = text;
        _dlgText.VisibleCharacters = 0;
        _typeChars = 0; _typing = true;
    }

    public bool LineFullyShown() => !_typing;
    public void FinishLine() { _typing = false; _dlgText.VisibleCharacters = -1; }

    public void Choices(string[] options, Action<int> chosen)
    {
        FinishLine();
        foreach (var c in _choiceRow.GetChildren()) c.QueueFree();
        _choiceRow.Visible = true; _dlgHint.Visible = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        for (int i = 0; i < options.Length; i++)
        {
            int k = i;
            _choiceRow.AddChild(Btn($"{i + 1}.  {options[i]}", () => { _choiceRow.Visible = false; Input.MouseMode = Input.MouseModeEnum.Captured; chosen(k); }, 19));
        }
        _pendingChoice = chosen; _choiceCount = options.Length;
    }
    Action<int> _pendingChoice; int _choiceCount;

    public void HideDialogue() { _dialogue.Visible = false; _pendingChoice = null; }

    // ------------------------------------------------------------------ workbench

    VBoxContainer _benchBody;
    void BuildBench(Control root)
    {
        _bench = Screen(root, new Color(0, 0, 0, 0.55f));
        var cc = Center(_bench);
        var p = Panel(cc, new Color(0.05f, 0.045f, 0.035f, 0.95f));
        p.CustomMinimumSize = new Vector2(820, 0);
        _benchBody = new VBoxContainer(); _benchBody.AddThemeConstantOverride("separation", 10);
        p.AddChild(_benchBody);
    }

    public void OpenBench()
    {
        _bench.Visible = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        M.SetPaused(true);
        RefreshBench();
    }

    void RefreshBench()
    {
        foreach (var c in _benchBody.GetChildren()) c.QueueFree();
        var D = M.Data;
        _benchBody.AddChild(L("THE WORKBENCH", 32, Amber, true, HorizontalAlignment.Center));
        _benchBody.AddChild(L($"Scrap: {P.Scrap}        Hull: {P.BoatHull:0} / {P.MaxHull(D):0}", 20, Bone, false, HorizontalAlignment.Center));
        if (!P.Has("workbench"))
        {
            var l = L("Without Earl's toolbox this is just a bench. A nice bench. But a bench.", 18, new Color(Bone, 0.7f), false, HorizontalAlignment.Center);
            _benchBody.AddChild(l);
        }
        foreach (var u in D.Upgrades.Values)
        {
            int lvl = P.Upgrades[u.Id];
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 14);
            _benchBody.AddChild(row);
            var info = new VBoxContainer { CustomMinimumSize = new Vector2(470, 0) };
            row.AddChild(info);
            info.AddChild(L($"{u.Label}   " + new string('■', lvl) + new string('□', u.Levels - lvl), 22, Bone, true));
            info.AddChild(L(u.Effect + (P.Blueprints.Contains(u.Id) ? "   (blueprint ✓)" : $"   (levels {u.Free + 1}+ need a blueprint)"), 14, new Color(Bone, 0.6f)));
            var res = P.CanUpgrade(D, u.Id);
            string label = res switch
            {
                GameProgress.UpgradeResult.Maxed => "Maxed",
                GameProgress.UpgradeResult.NeedBlueprint => "Needs blueprint",
                GameProgress.UpgradeResult.NeedWorkbench => "No tools",
                _ => $"Upgrade ({u.Cost(lvl + 1)} scrap)",
            };
            var b = Btn(label, () => { if (P.TryUpgrade(D, u.Id)) { Sfx.Play2D("upgrade"); M.Boat.RefreshUpgrades(); } RefreshBench(); }, 17);
            b.Disabled = res != GameProgress.UpgradeResult.Ok;
            row.AddChild(b);
        }
        int cost = P.RepairCost(D);
        var rep = Btn(cost > 0 ? $"Repair hull ({cost} scrap)" : "Hull in one piece", () => { if (P.TryRepair(D)) Sfx.Play2D("upgrade"); RefreshBench(); }, 18);
        rep.Disabled = cost <= 0 || !P.Has("workbench") || P.Scrap < D.RepairCostPerTen;
        _benchBody.AddChild(rep);
        _benchBody.AddChild(L("WEAPONS", 22, Amber, true));
        var grid = new GridContainer { Columns = 3 }; grid.AddThemeConstantOverride("h_separation", 10); grid.AddThemeConstantOverride("v_separation", 8);
        _benchBody.AddChild(grid);
        foreach (var w in D.Weapons)
        {
            bool has = P.WeaponsUnlocked.Contains(w.Id), eq = P.EquippedWeapon == w.Id;
            var b = Btn(has ? (eq ? $"► {w.Name}" : w.Name) : "???", () => { P.EquippedWeapon = w.Id; M.Boat.Turret.RefreshWeapon(); RefreshBench(); }, 17);
            b.Disabled = !has; b.TooltipText = has ? w.Desc : "Not found yet.";
            grid.AddChild(b);
        }
        _benchBody.AddChild(Btn("Close  (E / Esc)", CloseAll));
    }

    // ------------------------------------------------------------------ map

    void BuildMap(Control root)
    {
        _map = Screen(root, new Color(0, 0, 0, 0.7f));
        var cc = Center(_map);
        var frame = new Control { CustomMinimumSize = new Vector2(624, 820) };
        cc.AddChild(frame);
        _mapImage = new TextureRect { Texture = GD.Load<Texture2D>("res://Assets/world_map.png"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, Size = new Vector2(624, 820) };
        frame.AddChild(_mapImage);
        _mapPlayer = new Control { Size = new Vector2(1, 1) };
        var arrow = new Polygon2D { Polygon = new[] { new Vector2(0, -12), new Vector2(8, 9), new Vector2(0, 4), new Vector2(-8, 9) }, Color = new Color(1f, 0.25f, 0.1f) };
        _mapPlayer.AddChild(arrow);
        frame.AddChild(_mapPlayer);
        var hint = L("M / Esc: close", 14, new Color(Bone, 0.6f));
        hint.Position = new Vector2(0, 826);
        frame.AddChild(hint);
    }

    /// <summary>World metres → pixels on the 624×820 map (inverse of tools/trace_map.py).</summary>
    static Vector2 MapPx(float x, float z)
    {
        float px = (x + 2000f) * 1110f / 4000f + 30f, py = (z + 2000f) * 1470f / 4000f + 30f;   // 1170×1536 space
        return new Vector2(px, py) * (624f / 1170f);
    }

    public void OpenMap()
    {
        _map.Visible = true;
        M.SetPaused(true);
        foreach (var c in _mapMarkers.Values) c.QueueFree();
        _mapMarkers.Clear();
        var frame = _mapImage.GetParent<Control>();
        // Undiscovered places are dimmed with a "?"; quest targets get an amber marker.
        foreach (var poi in M.World.Pois)
        {
            bool known = P.Discovered.Contains(poi.Id);
            var tag = L(known ? "●" : "?", known ? 14 : 18, known ? new Color(0.95f, 0.9f, 0.75f) : new Color(1, 1, 1, 0.5f), false, HorizontalAlignment.Center);
            tag.Position = MapPx(poi.DockX, poi.DockZ) - new Vector2(6, 12);
            frame.AddChild(tag); _mapMarkers["poi_" + poi.Id] = tag;
        }
        foreach (var q in M.Data.Quests)
        {
            if (!P.Active(q.Id)) continue;
            int i = P.CurrentObjective(q);
            string poiId = i >= 0 ? q.Objectives[i].Poi : null;
            if (P.ReadyToHandIn(q)) poiId = M.Data.Npcs[q.Giver].Poi;
            if (poiId == null) continue;
            var poi = M.World.FindPoi(poiId);
            var mk = L(q.Id == P.TrackedQuest ? "◆" : "◇", 26, Amber, false, HorizontalAlignment.Center);
            mk.Position = MapPx(poi.X, poi.Z) - new Vector2(10, 18);
            frame.AddChild(mk); _mapMarkers["q_" + q.Id] = mk;
        }
        var pp = M.Player.GlobalPosition;
        _mapPlayer.Position = MapPx(pp.X, pp.Z);
        var f = -M.Player.Cam.GlobalBasis.Z;
        _mapPlayer.Rotation = Mathf.Atan2(f.X, -f.Z);
    }

    // ------------------------------------------------------------------ notes, menus

    Label _noteTitle, _noteText;
    void BuildNote(Control root)
    {
        _note = Screen(root, new Color(0, 0, 0, 0.6f));
        var cc = Center(_note);
        var p = new PanelContainer { CustomMinimumSize = new Vector2(620, 0) };
        p.AddThemeStyleboxOverride("panel", Box(new Color(0.78f, 0.72f, 0.58f), new Color(0.4f, 0.3f, 0.2f), 2, 40));
        cc.AddChild(p);
        var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 16); p.AddChild(v);
        _noteTitle = L("", 28, new Color(0.2f, 0.12f, 0.06f), true); v.AddChild(_noteTitle);
        _noteText = L("", 21, new Color(0.15f, 0.1f, 0.05f), true); _noteText.AutowrapMode = TextServer.AutowrapMode.WordSmart; _noteText.CustomMinimumSize = new Vector2(540, 0);
        _noteText.RemoveThemeColorOverride("font_shadow_color"); _noteTitle.RemoveThemeColorOverride("font_shadow_color");
        _noteText.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0)); _noteTitle.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0));
        v.AddChild(_noteText);
        var close = L("E / Esc: put it down", 14, new Color(0.3f, 0.2f, 0.1f), false, HorizontalAlignment.Right);
        close.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0));
        v.AddChild(close);
    }

    public void ShowNote(string title, string text)
    {
        _noteTitle.Text = title; _noteText.Text = text;
        _note.Visible = true;
        M.SetPaused(true);
    }

    void BuildMenu(Control root)
    {
        _menu = Screen(root, new Color(0, 0, 0, 0.65f));
        var cc = Center(_menu);
        var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 12); cc.AddChild(v);
        v.AddChild(L("PAUSED", 40, Amber, true, HorizontalAlignment.Center));
        v.AddChild(Btn("Resume", CloseAll));
        v.AddChild(Btn("Save game", () => { M.Game.Save("manual"); CloseAll(); }));
        v.AddChild(Btn("Load last save", () => { CloseAll(); M.LoadGame(GameFlow.HasSave("manual") ? "manual" : "autosave"); }));
        v.AddChild(Btn("Settings", () => { _menu.Visible = false; _settings.Visible = true; }));
        v.AddChild(Btn("Quit", () => { if (M.Started) M.Game.Save("autosave"); GetTree().Quit(); }));
        v.AddChild(L("Esc: back", 14, new Color(Bone, 0.5f), false, HorizontalAlignment.Center));
    }

    void BuildSettings(Control root)
    {
        _settings = Screen(root, new Color(0, 0, 0, 0.7f));
        var cc = Center(_settings);
        var p = Panel(cc); p.CustomMinimumSize = new Vector2(520, 0);
        var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 10); p.AddChild(v);
        v.AddChild(L("SETTINGS", 30, Amber, true, HorizontalAlignment.Center));
        void Slider(string label, float min, float max, float value, Action<float> set)
        {
            v.AddChild(L(label, 16, Bone));
            var s = new HSlider { MinValue = min, MaxValue = max, Step = (max - min) / 100f, Value = value, CustomMinimumSize = new Vector2(460, 24) };
            s.ValueChanged += d => set((float)d);
            v.AddChild(s);
        }
        var st = M.Settings;
        Slider("Mouse sensitivity", 0.2f, 3f, st.MouseSensitivity, x => { st.MouseSensitivity = x; st.Save(); });
        Slider("Master volume", 0f, 1f, st.Master, x => { st.Master = x; st.Apply(); st.Save(); });
        Slider("Music", 0f, 1f, st.Music, x => { st.Music = x; st.Apply(); st.Save(); });
        Slider("Voices", 0f, 1f, st.Voice, x => { st.Voice = x; st.Apply(); st.Save(); });
        v.AddChild(Btn("Back", () => { _settings.Visible = false; if (M.Started) _menu.Visible = true; else _title.Visible = true; }));
    }

    // ------------------------------------------------------------------ title, letter, fades, ending

    void BuildTitle(Control root)
    {
        _title = Screen(root, new Color(0, 0, 0, 0f));
        var grad = new TextureRect { MouseFilter = Control.MouseFilterEnum.Ignore, Texture = new GradientTexture2D { Gradient = new Gradient { Colors = new[] { new Color(0, 0, 0, 0.85f), new Color(0, 0, 0, 0f) }, Offsets = new[] { 0f, 1f } }, FillFrom = new Vector2(0, 0.5f), FillTo = new Vector2(0.7f, 0.5f) }, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale };
        grad.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _title.AddChild(grad);
        var v = new VBoxContainer { Position = new Vector2(120, 200) };
        v.AddThemeConstantOverride("separation", 14);
        _title.AddChild(v);
        var t = L("BLACKWATER", 96, new Color(0.9f, 0.86f, 0.76f), true); v.AddChild(t);
        v.AddChild(L("Something in the water is hungry.", 26, Amber, true));
        v.AddChild(L("The locals recommend not thinking about it.", 18, new Color(Bone, 0.6f), true));
        v.AddChild(new Control { CustomMinimumSize = new Vector2(0, 40) });
        var cont = Btn("Continue", () => { _title.Visible = false; M.LoadGame("autosave"); });
        cont.Name = "Continue";
        v.AddChild(cont);
        v.AddChild(Btn("New game", () => { _title.Visible = false; ShowLetter(); }));
        v.AddChild(Btn("Settings", () => { _title.Visible = false; _settings.Visible = true; }));
        v.AddChild(Btn("Quit", () => GetTree().Quit()));
        var foot = L("Bad Ideas Works · where bad ideas receive suspiciously serious engineering", 13, new Color(Bone, 0.35f));
        foot.SetAnchorsPreset(Control.LayoutPreset.BottomLeft); foot.Position = new Vector2(120, -50);
        _title.AddChild(foot);
    }

    public void ShowTitle()
    {
        _title.Visible = true;
        _hud.Visible = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        ((Button)_title.FindChild("Continue", true, false)).Disabled = !GameFlow.HasSave("autosave");
    }

    Label _letterText;
    void BuildLetter(Control root)
    {
        _letter = Screen(root, new Color(0, 0, 0, 0.85f));
        var cc = Center(_letter);
        var p = new PanelContainer { CustomMinimumSize = new Vector2(700, 0) };
        p.AddThemeStyleboxOverride("panel", Box(new Color(0.8f, 0.74f, 0.6f), new Color(0.35f, 0.25f, 0.15f), 2, 48));
        cc.AddChild(p);
        var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 14); p.AddChild(v);
        _letterText = L("", 21, new Color(0.15f, 0.1f, 0.05f), true);
        _letterText.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0));
        _letterText.AutowrapMode = TextServer.AutowrapMode.WordSmart; _letterText.CustomMinimumSize = new Vector2(600, 0);
        v.AddChild(_letterText);
        var go = Btn("Go to Blackwater", () => { _letter.Visible = false; M.NewGame(); });
        v.AddChild(go);
    }

    void ShowLetter()
    {
        _letterText.Text = M.Data.LetterTitle.ToUpperInvariant() + "\n\n" + string.Join("\n\n", M.Data.Letter.Select(l => l.Text));
        _letter.Visible = true;
    }

    void BuildFade(Control root)
    {
        _fade = new ColorRect { Color = new Color(0, 0, 0, 0), Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _fade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(_fade);
        _fadeText = L("", 26, Bone, true, HorizontalAlignment.Center);
        _fadeText.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _fadeText.VerticalAlignment = VerticalAlignment.Center;
        _fadeText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _fade.AddChild(_fadeText);
    }

    /// <summary>Fade to black with a message, run <paramref name="atBlack"/>, fade back in.</summary>
    public void Fade(string message, Action atBlack)
    {
        _fade.Visible = true; _fadeText.Text = message;
        _fadeText.Modulate = new Color(1, 1, 1, 0);
        var tw = CreateTween();
        tw.TweenProperty(_fade, "color:a", 1f, 1.2f);
        tw.TweenProperty(_fadeText, "modulate:a", 1f, 0.6f);
        tw.TweenInterval(2.8);
        tw.TweenCallback(Callable.From(() => atBlack?.Invoke()));
        tw.TweenProperty(_fadeText, "modulate:a", 0f, 0.6f);
        tw.TweenProperty(_fade, "color:a", 0f, 1.2f);
        tw.TweenCallback(Callable.From(() => _fade.Visible = false));
    }

    void BuildEnding(Control root)
    {
        _ending = Screen(root, new Color(0, 0, 0, 0.78f));
        var cc = Center(_ending);
        var v = new VBoxContainer(); v.AddThemeConstantOverride("separation", 18); cc.AddChild(v);
        v.AddChild(L("THE MIREMAW IS DEAD", 56, Amber, true, HorizontalAlignment.Center));
        var t = L("The swamp goes quiet. Not the bad quiet. The other one.\n\nThe frogs start up again, cautiously, as if checking.\nSomewhere, Delilah is already telling everyone it was a fish.\n\nBlackwater County is still out there. Go and see who's left to thank you.", 21, Bone, true, HorizontalAlignment.Center);
        t.AutowrapMode = TextServer.AutowrapMode.WordSmart; t.CustomMinimumSize = new Vector2(760, 0);
        v.AddChild(t);
        v.AddChild(Btn("Keep exploring", CloseAll));
    }

    public void ShowEnding()
    {
        var tw = CreateTween();
        tw.TweenInterval(6.0);
        tw.TweenCallback(Callable.From(() => { _ending.Visible = true; Input.MouseMode = Input.MouseModeEnum.Visible; M.SetPaused(true); }));
    }

    public void ShowHud(bool on) => _hud.Visible = on;

    public void CloseAll()
    {
        _menu.Visible = _bench.Visible = _map.Visible = _note.Visible = _settings.Visible = _ending.Visible = false;
        M.SetPaused(false);
        if (M.Started) Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    // ------------------------------------------------------------------ input and per-frame

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (_pendingChoice != null && k.PhysicalKeycode >= Key.Key1 && (int)(k.PhysicalKeycode - Key.Key1) < _choiceCount)
        {
            var c = _pendingChoice; _pendingChoice = null; _choiceRow.Visible = false; Input.MouseMode = Input.MouseModeEnum.Captured;
            c((int)(k.PhysicalKeycode - Key.Key1)); GetViewport().SetInputAsHandled(); return;
        }
        if (!M.Started || _title.Visible || _letter.Visible || _fade.Visible) return;
        switch (k.PhysicalKeycode)
        {
            case Key.Escape:
                if (AnyMenuOpen) CloseAll();
                else if (!M.Dialogue.Active) { _menu.Visible = true; M.SetPaused(true); Input.MouseMode = Input.MouseModeEnum.Visible; }
                GetViewport().SetInputAsHandled();
                break;
            case Key.M:
                if (_map.Visible) CloseAll(); else if (!AnyMenuOpen && !M.Dialogue.Active) OpenMap();
                GetViewport().SetInputAsHandled();
                break;
            case Key.E:
                if (_bench.Visible || _note.Visible) { CloseAll(); GetViewport().SetInputAsHandled(); }
                break;
            case Key.J:
                // Cycle the tracked quest.
                var active = M.Data.Quests.Where(q => P.Active(q.Id)).ToList();
                if (active.Count > 0) { int i = active.FindIndex(q => q.Id == P.TrackedQuest); P.TrackedQuest = active[(i + 1) % active.Count].Id; }
                break;
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_typing)
        {
            _typeChars += dt * 55f;
            _dlgText.VisibleCharacters = (int)_typeChars;
            if (_typeChars >= _dlgText.Text.Length) FinishLine();
        }
        _subtitleT -= dt;
        _subtitle.Visible = _subtitleT > 0f;
        _hitFlash.Color = _hitFlash.Color with { A = Mathf.MoveToward(_hitFlash.Color.A, 0f, dt * 0.8f) };
        if (!M.Started || !_hud.Visible) return;

        var pl = M.Player;
        _health.Value = P.PlayerHealth;
        _hull.MaxValue = P.MaxHull(M.Data); _hull.Value = P.BoatHull;
        _scrap.Text = $"⚙ {P.Scrap} scrap";
        var f = pl.Focus;
        _prompt.Text = M.Dialogue.Active ? "" : pl.At != Player.PlayerController.Station.None ? "" : f != null ? $"[E]  {f.Prompt}" : "";
        bool gun = pl.At == Player.PlayerController.Station.Gun;
        _weapon.Visible = _heat.Visible = gun || pl.OnBoat;
        var w = M.Boat.Turret.Weapon;
        _weapon.Text = gun ? $"{w.Name}{(M.Boat.Turret.Overheated ? "  — OVERHEATED" : "")}" : $"{w.Name}";
        _heat.Value = M.Boat.Turret.Heat * 100f;
        _gauge.Visible = pl.At == Player.PlayerController.Station.Wheel;
        if (_gauge.Visible)
        {
            int t = M.Boat.Throttle;
            var sb = new System.Text.StringBuilder();
            for (int i = 5; i >= -2; i--) sb.Append(i == t ? "▶ " : "   ").Append(i > 0 ? $"AHEAD {i}" : i == 0 ? "STOP" : $"ASTERN {-i}").Append('\n');
            _throttle.Text = sb.ToString();
            _speed.Text = $"{M.Boat.ForwardSpeed * 1.944f:0.0} knots{(M.Boat.Moored ? " · moored" : "")}";
        }
        var tq = P.TrackedQuest != null ? M.Data.FindQuest(P.TrackedQuest) : null;
        if (tq != null && P.Active(tq.Id))
        {
            _questTitle.Text = tq.Title;
            int i = P.CurrentObjective(tq);
            _questObj.Text = P.ReadyToHandIn(tq) ? $"Return to {M.Data.Npcs[tq.Giver].Name}" : i >= 0 ? tq.Objectives[i].Text : "";
        }
        else { _questTitle.Text = ""; _questObj.Text = P.Quests.Count == 0 ? "Talk to Earl at the outpost" : ""; }
        int hh = (int)M.Env.Hour, mm = (int)((M.Env.Hour - hh) * 60);
        _clock.Text = $"{hh:00}:{mm:00} · {M.Env.WeatherName}   (F flashlight · M map · J track quest · Esc menu)";
        float dread = M.Director?.Dread ?? 0f;
        ((ShaderMaterial)_vignette.Material).SetShaderParameter("amount", 0.25f + dread * 0.45f);
        ((ShaderMaterial)_vignette.Material).SetShaderParameter("pulse", P.PlayerHealth < 35f ? 1f : 0f);
    }
}
