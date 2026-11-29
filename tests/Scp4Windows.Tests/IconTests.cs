using System.Drawing;
using Scp4Windows.UI;

namespace Scp4Windows.Tests;

public class IconTests
{
    [Fact]
    public void IcoFileHoldsEverySize()
    {
        using var ico = new MemoryStream();
        AppIcon.WriteIco(ico, AppIcon.IcoSizes);
        ico.Position = 0;
        using var r = new BinaryReader(ico);

        Assert.Equal(0, r.ReadInt16()); // reserved
        Assert.Equal(1, r.ReadInt16()); // icon
        int count = r.ReadInt16();
        Assert.Equal(AppIcon.IcoSizes.Length, count);

        var entries = new List<(int Size, int Length, int Offset)>();
        for (int i = 0; i < count; i++)
        {
            int width = r.ReadByte(), height = r.ReadByte();
            r.ReadBytes(6); // palette, reserved, planes, bits per pixel
            entries.Add((width == 0 ? 256 : width, r.ReadInt32(), r.ReadInt32()));
            Assert.Equal(width, height);
        }

        foreach (var (size, length, offset) in entries)
        {
            Assert.Contains(size, AppIcon.IcoSizes);
            using var png = new MemoryStream(ico.ToArray(), offset, length);
            using var image = new Bitmap(png);
            Assert.Equal(size, image.Width);
            Assert.Equal(size, image.Height);
        }
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(16, false)]
    [InlineData(24, true)]
    public void TrayIconIsOneSolidColourThatSuitsTheTaskbar(int size, bool lightTaskbar)
    {
        using var image = AppIcon.RenderTray(size, lightTaskbar);
        var middle = image.GetPixel(size / 2, size / 3); // the body, above the sticks
        Assert.Equal(255, middle.A);
        Assert.True(lightTaskbar ? middle.R < 60 : middle.R > 240);
        Assert.Equal(0, image.GetPixel(0, 0).A);
        Assert.Equal(0, image.GetPixel(size - 1, size - 1).A);
    }

    [Fact]
    public void IconsComeOutAtTheAskedSize()
    {
        using var icon = AppIcon.Create(48);
        Assert.Equal(48, icon.Width);
        using var tray = AppIcon.CreateTray(lightTaskbar: true);
        Assert.Equal(AppIcon.TraySize, tray.Width);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(256)]
    public void IconHasTheControllerInTheMiddle(int size)
    {
        using var image = AppIcon.Render(size);
        Assert.True(image.GetPixel(size / 2, size / 2).A > 200);         // the body, between the sticks
        Assert.Equal(0, image.GetPixel(0, 0).A);                        // see-through corners
        Assert.Equal(0, image.GetPixel(size - 1, size - 1).A);
    }
}
