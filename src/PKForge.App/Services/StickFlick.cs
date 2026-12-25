namespace PKForge.App.Services;

/// <summary>A push of the stick to one side, told once: it has to come back near the middle before it counts again.</summary>
internal sealed class StickFlick
{
    private bool _out;

    /// <summary>-1 or 1 when the stick has just been pushed left or right, else 0.</summary>
    public int Read(float x, float y)
    {
        var far = MathF.Abs(x);
        if (far < 0.35f) _out = false;
        if (_out || far < 0.7f || far < MathF.Abs(y)) return 0;
        _out = true;
        return x < 0 ? -1 : 1;
    }
}
