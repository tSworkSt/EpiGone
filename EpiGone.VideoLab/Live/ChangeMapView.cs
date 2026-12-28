using System.Diagnostics;

// A dim diagnostic image. The raw desktop bytes are never used as the display buffer.
sealed class ChangeMapView
{
    // The window can switch the overlay while the capture worker keeps the same map history.
    public volatile bool ShowGrid;
    private readonly Size size;
    private readonly ChangeMap map;
    private readonly byte[] pixels;
    private AdaptiveGrid? grid;
    private byte[]? overlay;
    private readonly int ceiling;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();

    public ChangeMapView(Size size, int brightness)
    {
        this.size = size;
        map = new ChangeMap(size);
        pixels = new byte[checked(size.Width * size.Height * 3)];
        ceiling = Math.Min(56, 255 * brightness / 100);
    }

    public byte[] Render(ReadOnlySpan<byte> source)
    {
        ReadOnlySpan<SampleChange> changes = map.Measure(source);
        // Brief changes leave a short fading trace in the view only.
        int fade = Math.Max(1, (int)Math.Round(ceiling * elapsed.Elapsed.TotalSeconds / 0.30));
        elapsed.Restart();

        for (int i = 0; i < changes.Length; i++)
        {
            SampleChange change = changes[i];
            // These scales set display contrast. They are not flash detection thresholds.
            double light = Math.Abs(change.LuminanceDelta) / 0.20;
            double color = change.ColorDistance / 0.12;
            int level = (int)Math.Round(ceiling * Math.Min(1, Math.Max(light, color)));
            int p = i * 3;
            int old = Math.Max(pixels[p], pixels[p + 2]);
            if (level < old - fade)
            {
                for (int c = p; c < p + 3; c++)
                    pixels[c] = (byte)(pixels[c] * (old - fade) / old);
                continue;
            }

            // Packed BGR, with the strongest change choosing the hue.
            if (color > light)
                (pixels[p], pixels[p + 1], pixels[p + 2]) = ((byte)level, (byte)(level / 3), (byte)(level * 3 / 4));
            else if (change.LuminanceDelta > 0)
                (pixels[p], pixels[p + 1], pixels[p + 2]) = (0, (byte)(level * 2 / 3), (byte)level);
            else
                (pixels[p], pixels[p + 1], pixels[p + 2]) = ((byte)level, (byte)(level * 4 / 5), 0);
        }
        if (!ShowGrid)
            return pixels;

        grid ??= new AdaptiveGrid(size);
        IReadOnlyList<Rectangle> tiles = grid.Update(changes, Environment.TickCount64);
        // Draw into a separate buffer so lines never enter the map's fading trace.
        overlay ??= new byte[pixels.Length];
        pixels.CopyTo(overlay, 0);
        for (int i = 0; i < tiles.Count; i++)
            Outline(overlay, tiles[i]);
        return overlay;
    }

    private void Outline(byte[] image, Rectangle tile)
    {
        // Adjacent tiles share a boundary. Draw each top and left edge just once.
        byte line = (byte)Math.Min(ceiling, 16 + (AdaptiveGrid.RootSize - Math.Max(tile.Width, tile.Height)) / 3);
        for (int x = tile.Left; x < tile.Right; x++)
            Mark(image, (tile.Top * size.Width + x) * 3, line);
        for (int y = tile.Top + 1; y < tile.Bottom; y++)
            Mark(image, (y * size.Width + tile.Left) * 3, line);
    }

    private static void Mark(byte[] image, int p, byte line)
    {
        // Blend the line with moving edges so both the grid and the change remain visible.
        for (int c = p; c < p + 3; c++)
            image[c] = (byte)((image[c] + 2 * line + 1) / 3);
    }
}
