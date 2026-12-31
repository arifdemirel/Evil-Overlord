using System.Windows;
using NeuroPet.Core;

static partial class Program
{
    static void TestLedgeTracking(string root)
    {
        const int width = 800, height = 680;
        var screen = new int[width * height];
        void Panel(int x, int y, int w, int h, int color)
        {
            for (int row = y; row < y + h; row++) Array.Fill(screen, color, row * width + x, w);
        }
        Rect[] Edges(bool game = false) => LedgeDetector.Find(screen, width, height, [], game: game).ToArray();
        Panel(100, 170, 430, 2, 0xeeeeee);
        Check(Edges().Length == 0, "thin page divider has no supporting region");
        Panel(120, 260, 228, 6, 0xffffff);
        Panel(114, 266, 240, 110, 0xffffff);
        Check(Edges().Single() == new Rect(120, 260, 228, 116), "rounded panel corners lead to the wider sides");
        Panel(150, 110, 440, 80, 0x222222);
        Check(Edges()[0].Y == 260, "a high contrast card outranks a wider dim card");
        Array.Clear(screen);
        Panel(300, 340, 160, 60, 0xff8800);
        Check(Edges().Length == 1 && Edges(true).Length == 0, "game crosshair area is left unobstructed");
        Array.Clear(screen);
        for (int i = 125; i < 500; i += 2) Panel(i, 110, 1, 280, 0xffffff);
        Check(Edges().Length == 0, "narrow repeating stripes cannot form an edge");

        Array.Clear(screen);
        LedgeTrack[] Read() => Edges().Select(e => LedgeTrack.Describe(e, screen, width, [])).ToArray();
        Panel(130, 140, 260, 90, 0xde7722);
        var first = Read();
        var waiting = LedgeTrack.Advance([], [], first, [], out _);
        Check(waiting.Length == 0, "a single observation does not create a perch");
        var steady = LedgeTrack.Advance(first, waiting, first, [], out _);
        Check(steady.Length == 1, "a second steady observation creates a perch");
        Panel(130, 140, 260, 90, 0x447799);
        Panel(130, 510, 260, 90, 0xde7722);
        var current = Read();
        var moved = LedgeTrack.Advance(first, steady, current, [new Point(200, 140)], out var map);
        Check(map[first.Single().Bounds].Y == 510, "occupied card follows a 370 pixel scroll past a same-size replacement");
        var pet = new Mascot(new Rect(0, 0, width, height), System.IO.Path.Combine(root, "img", "Eviling Classic"))
            { ScanWindows = false };
        pet.SetLedges([first[0].Bounds]);
        pet.Anchor = new Point(200, 140);
        pet.SetLedges(moved.Select(m => m.Bounds).ToList(), tracked: map);
        Check(pet.Anchor == new Point(200, 510), "registered scroll moves the pet to the original card");
        var hidden = moved;
        for (int i = 1; i <= 3; i++)
        {
            hidden = LedgeTrack.Advance([], hidden, [], [new Point(200, 510)], out _);
            Check(hidden.Length == (i < 3 ? 1 : 0), $"occupied ledge handles missed observation {i}");
        }
    }
}
