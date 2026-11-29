using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace Scp4Windows.UI;

/// <summary>
/// The app's icon: a black DualShock seen from above, with the grey D-pad, the four coloured face buttons and
/// both sticks. A light rim keeps it visible on a dark taskbar. Drawn in code at whatever size is needed, so it's
/// sharp in the tray, the title bar and the taskbar alike. app.ico (the exe's own icon, shown in Explorer and on
/// shortcuts) is saved from this same drawing with <see cref="WriteIco"/>.
/// </summary>
internal static class AppIcon
{
    /// <summary>The sizes app.ico holds; Windows picks the closest one for each place it shows the icon.</summary>
    public static readonly int[] IcoSizes = [16, 20, 24, 32, 40, 48, 64, 256];

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>The size of a tray icon on this screen (16 px at 100% scaling, 24 at 150%, ...).</summary>
    public static int TraySize => System.Windows.Forms.SystemInformation.SmallIconSize.Width;

    public static Icon Create(int size = 32)
    {
        using var bmp = Render(size);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            // Clone so the icon owns its own handle, then release the GDI one.
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>Draws the icon at <paramref name="size"/>x<paramref name="size"/> pixels.</summary>
    internal static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // Everything below is laid out on a 64x64 grid.
        float scale = size / 64f;
        g.ScaleTransform(scale, scale);
        bool small = size < 24;    // leave out what would only be a smudge at tray size
        bool large = size >= 48;   // room for the D-pad's separate buttons
        bool huge = size >= 128;   // room for the face buttons' symbols
        float rim = Math.Max(1f / scale, 0.6f); // about one real pixel, a little more on the biggest sizes

        // L1/R1 peeking out behind the top corners.
        if (!small)
        {
            using var shoulder = new SolidBrush(Color.FromArgb(0x6A, 0x6A, 0x6A));
            using var shoulderEdge = new Pen(Color.FromArgb(0xC8, 0xC8, 0xC8), rim);
            foreach (float x in new[] { 9f, 42f })
            {
                using var bump = RoundedRect(x, 8.5f, 13, 8, 3);
                g.FillPath(shoulder, bump);
                g.DrawPath(shoulderEdge, bump);
            }
        }

        using (var body = Body())
        {
            // From the top edge to the bottom of the handles (past its ends, a gradient brush starts over).
            using var fill = new LinearGradientBrush(new PointF(0, 11), new PointF(0, 58),
                Color.FromArgb(0x5E, 0x5E, 0x5E), Color.FromArgb(0x22, 0x22, 0x22));
            g.FillPath(fill, body);
            using var edge = new Pen(Color.FromArgb(0xD0, 0xD0, 0xD0), rim) { LineJoin = LineJoin.Round };
            g.DrawPath(edge, body);
        }

        // D-pad: a light cross; with room, split into four buttons by thin diagonal gaps, as on a DualShock.
        const float dpadX = 15, clusterY = 24.5f;
        using (var dpad = new SolidBrush(Color.FromArgb(0xC4, 0xC4, 0xC4)))
        {
            const float arm = 5f, half = 1.9f;
            g.FillRectangle(dpad, dpadX - arm, clusterY - half, arm * 2, half * 2);
            g.FillRectangle(dpad, dpadX - half, clusterY - arm, half * 2, arm * 2);
            if (large)
            {
                using var gap = new Pen(Color.FromArgb(0x3A, 0x3A, 0x3A), 0.55f);
                g.DrawLine(gap, dpadX - half, clusterY - half, dpadX + half, clusterY + half);
                g.DrawLine(gap, dpadX - half, clusterY + half, dpadX + half, clusterY - half);
            }
        }

        // Face buttons: coloured dots, or on the biggest sizes dark buttons with their coloured symbols
        // (triangle green, circle red, cross blue, square pink).
        const float faceX = 64 - dpadX, offset = 4.6f;
        var triangle = Color.FromArgb(0x3F, 0xC4, 0xA6);
        var circle = Color.FromArgb(0xE8, 0x4F, 0x5F);
        var cross = Color.FromArgb(0x78, 0xA6, 0xE8);
        var square = Color.FromArgb(0xE3, 0x82, 0xB8);
        if (huge)
        {
            using var button = new SolidBrush(Color.FromArgb(0x1C, 0x1C, 0x1C));
            const float r = 2.6f, s = 1.25f; // button radius, symbol size
            foreach (var (x, y) in new[] { (faceX, clusterY - offset), (faceX + offset, clusterY), (faceX, clusterY + offset), (faceX - offset, clusterY) })
                g.FillEllipse(button, x - r, y - r, r * 2, r * 2);
            using (var pen = new Pen(triangle, 0.45f) { LineJoin = LineJoin.Round })
                g.DrawPolygon(pen, new PointF[] { new(faceX, clusterY - offset - s), new(faceX + s * 1.05f, clusterY - offset + s * 0.75f), new(faceX - s * 1.05f, clusterY - offset + s * 0.75f) });
            using (var pen = new Pen(circle, 0.45f))
                g.DrawEllipse(pen, faceX + offset - s, clusterY - s, s * 2, s * 2);
            using (var pen = new Pen(cross, 0.45f))
            {
                g.DrawLine(pen, faceX - s, clusterY + offset - s, faceX + s, clusterY + offset + s);
                g.DrawLine(pen, faceX + s, clusterY + offset - s, faceX - s, clusterY + offset + s);
            }
            using (var pen = new Pen(square, 0.45f))
                g.DrawRectangle(pen, faceX - offset - s * 0.9f, clusterY - s * 0.9f, s * 1.8f, s * 1.8f);
        }
        else
        {
            foreach (var (x, y, c) in new[] { (faceX, clusterY - offset, triangle), (faceX + offset, clusterY, circle), (faceX, clusterY + offset, cross), (faceX - offset, clusterY, square) })
            {
                using var b = new SolidBrush(c);
                const float r = 2.3f;
                g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
            }
        }

        // Sticks: dark wells with grey caps, low in the middle.
        using (var well = new SolidBrush(Color.FromArgb(0x12, 0x12, 0x12)))
        using (var cap = new SolidBrush(Color.FromArgb(0x80, 0x80, 0x80)))
        {
            foreach (float x in new[] { 24.5f, 39.5f })
            {
                g.FillEllipse(well, x - 4.6f, 33 - 4.6f, 9.2f, 9.2f);
                g.FillEllipse(cap, x - 2.9f, 33 - 2.9f, 5.8f, 5.8f);
            }
        }

        if (!small)
        {
            using var ps = new SolidBrush(Color.FromArgb(0x16, 0x16, 0x16));
            g.FillEllipse(ps, 32 - 1.6f, 26.5f - 1.6f, 3.2f, 3.2f);
        }
        return bmp;
    }

    /// <summary>
    /// The classic DualShock outline: an almost straight front edge, handles splaying down and outwards, and a
    /// straight back edge between them. The left half, then the same mirrored.
    /// </summary>
    private static GraphicsPath Body()
    {
        var start = new PointF(32, 13.5f);
        (PointF C1, PointF C2, PointF End)[] left =
        [
            (new(26, 13.5f), new(22, 12), new(16, 12)),         // front edge
            (new(8, 12), new(4.5f, 15), new(3.5f, 22)),         // front corner
            (new(2.5f, 29), new(1.5f, 38), new(2, 46)),         // handle's outer edge, down and out
            (new(2.5f, 53), new(7, 57), new(12, 56.5f)),        // rounded end of the handle
            (new(16, 56), new(19, 52), new(21.5f, 46)),         // handle's inner edge, slanting up and in
            (new(23.5f, 41.5f), new(26, 40), new(32, 40)),      // straight back edge to the middle
        ];
        static PointF Mirror(PointF p) => new(64 - p.X, p.Y);

        var path = new GraphicsPath();
        var from = start;
        foreach (var (c1, c2, end) in left)
        {
            path.AddBezier(from, c1, c2, end);
            from = end;
        }
        for (int i = left.Length - 1; i >= 0; i--)
        {
            var to = i == 0 ? start : left[i - 1].End;
            path.AddBezier(Mirror(left[i].End), Mirror(left[i].C2), Mirror(left[i].C1), Mirror(to));
        }
        path.CloseFigure();
        return path;
    }

    private static GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        path.AddArc(x, y, r * 2, r * 2, 180, 90);
        path.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
        path.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
        path.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Writes an .ico file holding the icon at each of <paramref name="sizes"/>, stored as PNG images.</summary>
    internal static void WriteIco(Stream output, IReadOnlyList<int> sizes)
    {
        var images = new List<(int Size, byte[] Png)>();
        foreach (int size in sizes)
        {
            using var bmp = Render(size);
            using var png = new MemoryStream();
            bmp.Save(png, ImageFormat.Png);
            images.Add((size, png.ToArray()));
        }

        using var w = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        w.Write((short)0);            // reserved
        w.Write((short)1);            // 1 = icon
        w.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size)); // 0 means 256
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);   // no palette
            w.Write((byte)0);   // reserved
            w.Write((short)1);  // colour planes
            w.Write((short)32); // bits per pixel
            w.Write(png.Length);
            w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images) w.Write(png);
    }
}
