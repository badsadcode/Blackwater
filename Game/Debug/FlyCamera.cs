using Godot;

namespace Blackwater.Debug;

/// <summary>Free fly camera (F1): WASD, Q/E down/up, Shift fast, mouse look. For looking around and captures.</summary>
public partial class FlyCamera : Camera3D
{
    public bool Active;
    float _yaw, _pitch;

    public void LookFrom(Vector3 pos, Vector3 target)
    {
        GlobalPosition = pos;
        LookAt(target, Vector3.Up);
        _yaw = Rotation.Y; _pitch = Rotation.X;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Active) return;
        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            _yaw -= m.Relative.X * 0.0025f;
            _pitch = Mathf.Clamp(_pitch - m.Relative.Y * 0.0025f, -1.5f, 1.5f);
            Rotation = new Vector3(_pitch, _yaw, 0);
        }
    }

    public override void _Process(double delta)
    {
        if (!Active) return;
        var dir = Vector3.Zero;
        if (Input.IsPhysicalKeyPressed(Key.W)) dir -= Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.S)) dir += Basis.Z;
        if (Input.IsPhysicalKeyPressed(Key.A)) dir -= Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.D)) dir += Basis.X;
        if (Input.IsPhysicalKeyPressed(Key.E)) dir += Vector3.Up;
        if (Input.IsPhysicalKeyPressed(Key.Q)) dir -= Vector3.Up;
        float speed = Input.IsPhysicalKeyPressed(Key.Shift) ? 80f : 12f;
        GlobalPosition += dir.Normalized() * speed * (float)delta;
    }
}
