using System;
using Blackwater.Player;
using Godot;

namespace Blackwater.World;

/// <summary>
/// A usable thing: an Area3D on layer 7 (value 64) that the player's look ray finds. Prompt and action are
/// callbacks so any code can make something usable without a new class.
/// </summary>
public partial class Interactable : Area3D, IInteractable
{
    public Func<string> PromptFn;
    public Action<PlayerController> Action;
    public string Prompt => PromptFn?.Invoke();
    public void Interact(PlayerController p) => Action?.Invoke(p);

    public static Interactable Make(Node3D parent, Vector3 localPos, Vector3 size, Func<string> prompt, Action<PlayerController> action)
    {
        var a = new Interactable { PromptFn = prompt, Action = action, CollisionLayer = 64, CollisionMask = 0, Monitoring = false, Position = localPos };
        a.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        parent.AddChild(a);
        return a;
    }
}

/// <summary>A scrap pile or quest item lying in the world. Bobs gently if it's in the water; glints.</summary>
public partial class Pickup : Node3D
{
    public string Id;            // scrap id (saved in Collected) or quest item id
    public int Scrap;            // > 0: scrap pile
    public string Item;          // quest item id
    float _t;
    OmniLight3D _glint;

    public static Pickup MakeScrap(Node parent, string id, Vector3 pos, int value)
    {
        var p = new Pickup { Id = id, Scrap = value, Name = id };
        parent.AddChild(p);
        p.GlobalPosition = pos;
        var rng = new RandomNumberGenerator { Seed = (ulong)id.Hash() };
        var rust = Mats.Rust(new Color(0.35f, 0.3f, 0.25f), 0.95f);
        // A heap of junk: plates, a pipe, a gear-ish disc, a hub cap.
        for (int i = 0; i < 4 + value / 3; i++)
        {
            Mesh m = (i % 3) switch
            {
                0 => new BoxMesh { Size = new Vector3(rng.RandfRange(0.2f, 0.5f), 0.03f, rng.RandfRange(0.15f, 0.4f)) },
                1 => new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.04f, Height = rng.RandfRange(0.3f, 0.7f) },
                _ => new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.14f, Height = 0.04f, RadialSegments = 10 },
            };
            p.AddChild(new MeshInstance3D { Mesh = m, MaterialOverride = rust, Position = new Vector3(rng.RandfRange(-0.3f, 0.3f), 0.05f + i * 0.03f, rng.RandfRange(-0.3f, 0.3f)), RotationDegrees = new Vector3(rng.RandfRange(-40, 40), rng.RandfRange(0, 360), rng.RandfRange(-40, 40)) });
        }
        p.Finish($"Collect scrap ({value})");
        return p;
    }

    public static Pickup QuestItem(Node parent, string item, string name, Vector3 pos)
    {
        var p = new Pickup { Id = "item_" + item, Item = item, Name = "Item_" + item };
        parent.AddChild(p);
        p.GlobalPosition = pos;
        // A crate-ish thing with a pale glow so it reads in the gloom.
        Mesh m = item.StartsWith("core") ? new SphereMesh { Radius = 0.25f, Height = 0.5f } : item.StartsWith("hardhat") ? new SphereMesh { Radius = 0.2f, Height = 0.2f, IsHemisphere = true } : new BoxMesh { Size = new Vector3(0.6f, 0.35f, 0.4f) };
        Color c = item switch { "core_1" => new Color(1f, 0.6f, 0.1f), "core_2" => new Color(0.3f, 1f, 0.3f), "core_3" => new Color(1f, 0.15f, 0.1f), _ => new Color(0.9f, 0.75f, 0.4f) };
        Material mat = item.StartsWith("core") ? Mats.Glow(c, 3f) : item.StartsWith("hardhat") ? Mats.Get(Mats.Plain, new Color(0.85f, 0.65f, 0.1f)) : Mats.Rust(new Color(0.5f, 0.15f, 0.1f), 0.5f);
        p.AddChild(new MeshInstance3D { Mesh = m, MaterialOverride = mat, Position = new Vector3(0, 0.2f, 0) });
        p.Finish($"Take {name}");
        p._glint = new OmniLight3D { LightColor = c, LightEnergy = 0.6f, OmniRange = 3.5f, Position = new Vector3(0, 0.8f, 0), ShadowEnabled = false };
        p.AddChild(p._glint);
        return p;
    }

    void Finish(string prompt)
    {
        Interactable.Make(this, new Vector3(0, 0.3f, 0), new Vector3(1.2f, 0.8f, 1.2f), () => prompt, _ => Main.Instance.Game.Collect(this));
    }

    public override void _Process(double delta)
    {
        _t += (float)delta;
        if (_glint != null) _glint.LightEnergy = 0.4f + 0.25f * MathF.Sin(_t * 2.3f);
    }
}
