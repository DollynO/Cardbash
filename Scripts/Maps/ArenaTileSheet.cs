using System;
using Godot;

public partial class ArenaTileSheet : Control
{
    public event Action<byte[]> Picked;
    private Image image;
    private Texture2D texture;
    private Vector2I cell;
    private const int Zoom = 2;

    public void Open(Image source)
    {
        image?.Dispose();
        image = source;
        if (image.IsCompressed()) image.Decompress();
        image.Convert(Image.Format.Rgba8);
        texture = ImageTexture.CreateFromImage(image);
        CustomMinimumSize = image.GetSize() * Zoom;
        Choose(Vector2I.Zero);
    }

    private void Choose(Vector2I coords)
    {
        cell = coords;
        using var region = image.GetRegion(new Rect2I(cell * 16, new Vector2I(16,16)));
        Picked?.Invoke(region.GetData());
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (texture == null) return;
        var extent = image.GetSize() * Zoom;
        DrawTextureRect(texture, new Rect2(Vector2.Zero,extent), false);
        for (int x = 0; x <= extent.X; x += 16*Zoom)
            DrawLine(new(x,0), new(x,extent.Y), new Color(1,1,1,0.22f));
        for (int y = 0; y <= extent.Y; y += 16*Zoom)
            DrawLine(new(0,y), new(extent.X,y), new Color(1,1,1,0.22f));
        DrawRect(new Rect2(cell*16*Zoom, Vector2.One*16*Zoom), Colors.Gold, false, 2);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click || image == null) return;
        var coords = (Vector2I)(click.Position / (16*Zoom)).Floor();
        if (coords.X >= 0 && coords.Y >= 0 && coords.X < image.GetWidth()/16 && coords.Y < image.GetHeight()/16)
            Choose(coords);
    }

    public override void _ExitTree() => image?.Dispose();
}
