using System;
using System.Drawing;
using System.Threading.Tasks;

namespace MultipleInheritance.Examples;

// Structs can have several bases too. This one is made of two structs of .NET.

internal static class PixelExample
{
    public static Task Run()
    {
        var pixel = new Pixel(new Point(3, 4), Color.Gold);
        pixel.Offset(1, 1);                         // from Point, and it changes the pixel in place
        Console.WriteLine($"{pixel.Name} at {pixel.X}, {pixel.Y}: brightness {pixel.GetBrightness():0.00}");

        object boxed = pixel;
        Console.WriteLine(boxed is Point { X: 4 } and Color { R: 255 } ? "It's a point and a color" : "Something is missing");
        return Task.CompletedTask;
    }
}

/// <summary>Both bases have an <c>IsEmpty</c>, so this type decides what it means (otherwise you get warning MI0002).</summary>
public partial struct Pixel : Point, Color
{
    public readonly bool IsEmpty => ((Point)this).IsEmpty && ((Color)this).IsEmpty;
}
