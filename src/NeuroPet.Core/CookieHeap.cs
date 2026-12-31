using System.Windows;

namespace NeuroPet.Core;

// The Java heap uses staggered rows. A resting piece needs both lower
// neighbours. Claim the destination before moving so pieces never overlap a slot.
public sealed class CookieHeap(Rect area, double scale, Random random)
{
    public const int PourSize = 40, Limit = 200;
    public sealed class Piece
    {
        public Point Center { get; internal set; }
        public double Angle { get; internal set; }
        public bool Resting { get; internal set; }
        internal double Speed, Spin, Depth;
        public int Bites { get; internal set; }
        internal int Row = -1, Column;
    }

    private readonly Dictionary<(int, int), Piece> _slots = new();
    private readonly List<Piece> _pieces = new();
    public IReadOnlyList<Piece> Pieces => _pieces;
    public Rect Area => area;
    public double Scale => scale;
    public double Size => 22 * scale;
    private double StepX => Size * .41;
    private double StepY => Size * .5;
    private int Last => Math.Max(2, (int)((area.Width - Size) / StepX));
    private double Ground => area.Bottom - StepY + scale;
    private double X(int column) => area.Left + StepY + column * StepX;
    private double _middle, _untilDrop, _untilSweep;
    private int _rain;
    private bool _sweeping;
    public int Count => _pieces.Count + _rain;
    public bool Moving => _sweeping || _rain > 0 || _pieces.Any(p => !p.Resting);

    public int Pour(double anchor, bool right, int amount = PourSize)
    {
        int add = Math.Clamp(amount, 0, Limit - Count);
        if (add == 0) return 0;
        if (_rain == 0 && !_pieces.Any(p => p.Row > 1 && Math.Abs(p.Center.X - _middle) < 60 * scale))
        {
            double x = anchor + (right ? 190 : -190) * scale;
            double margin = Math.Min(150 * scale, area.Width / 2);
            if (x < area.Left + margin || x > area.Right - margin) x = 2 * anchor - x;
            _middle = Math.Clamp(x, area.Left + margin, area.Right - margin);
        }
        _sweeping = false;
        _rain += add;
        return add;
    }

    public void Sweep()
    {
        _rain = 0;
        _sweeping = true;
        _untilSweep = 0;
    }

    private bool Occupied(int row, int col) => row < 0 || col < 0 || col > Last || _slots.ContainsKey((row, col));
    private bool Supported(Piece p) => Occupied(p.Row - 1, p.Column - 1) && Occupied(p.Row - 1, p.Column + 1);
    public bool Accessible(Piece p) => !Moving && p.Resting && _slots.GetValueOrDefault((p.Row, p.Column)) == p &&
        !_slots.ContainsKey((p.Row + 1, p.Column - 1)) && !_slots.ContainsKey((p.Row + 1, p.Column + 1));

    public bool Remove(Piece p)
    {
        if (!_pieces.Remove(p)) return false;
        if (p.Row >= 0) Free(p);
        return true;
    }

    private void Free(Piece p)
    {
        _slots.Remove((p.Row, p.Column));
        p.Resting = false;
        foreach (int side in new[] { -1, 1 })
            if (_slots.TryGetValue((p.Row + 1, p.Column + side), out var above)) above.Resting = false;
    }

    private void Place(Piece p, int row, int column)
    {
        p.Row = row;
        p.Column = column;
        _slots.Add((row, column), p);
    }

    public bool DropAt(Point center)
    {
        if (Count >= Limit || !area.Contains(center)) return false;
        _sweeping = false;
        _pieces.Add(new Piece { Center = center, Speed = 100 * scale, Angle = random.NextDouble() * 360,
            Spin = (random.NextDouble() - .5) * 800, Depth = random.NextDouble() * 9 });
        return true;
    }

    public enum Impact { Miss, Bounce, Joined }

    private (int Column, int Row) Surface(double x)
    {
        int col = Math.Clamp((int)Math.Round((x - X(0)) / StepX), 0, Last);
        int row = 0;
        foreach (var q in _slots.Values)
            if (Math.Abs(q.Column - col) <= 1) row = Math.Max(row, q.Row + 1);
        if ((col + row) % 2 != 0) col += col == 0 || col < Last && x >= X(col) ? 1 : -1;
        return (col, row);
    }

    public Impact Land(Point center, Vector velocity, int bites, double angle)
    {
        if (_sweeping || Count >= Limit || velocity.Y < 0 || !area.Contains(center)) return Impact.Miss;
        var (col, row) = Surface(center.X);
        double surface = Ground - row * StepY;
        if (row == 0 || center.Y < surface) return Impact.Miss;
        if (center.Y > surface + 2 * StepY && Math.Abs(velocity.X) > 200 * scale) return Impact.Bounce;
        var piece = new Piece { Center = new Point(center.X, surface), Speed = Math.Min(velocity.Y, 450 * scale),
            Bites = Math.Clamp(bites, 0, 3), Angle = angle, Depth = random.NextDouble() * 9 };
        Place(piece, row, col);
        _pieces.Add(piece);
        return Impact.Joined;
    }

    private void Drop()
    {
        double spread = (1.1 + .32 * Math.Sqrt(_slots.Count)) * 2 * StepX;
        double normal = Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        double x = Math.Clamp(_middle + Math.Clamp(normal, -2.2, 2.2) * spread, X(0), X(Last));
        double y = Math.Max(area.Top + StepY, Ground - (420 - 30 * random.NextDouble()) * scale);
        DropAt(new Point(x, y));
    }

    public void Advance(double seconds)
    {
        while (seconds > 0 && Moving)
        {
            double dt = Math.Min(.016, seconds);
            seconds -= dt;
            if (_rain > 0 && (_untilDrop -= dt) <= 0)
            {
                _rain--;
                _untilDrop += .045;
                Drop();
            }
            if (_sweeping && (_untilSweep -= dt) <= 0)
            {
                _untilSweep += .02;
                foreach (var p in _pieces.OrderBy(p => p.Center.Y).Take(1 + Count / 14).ToArray()) Remove(p);
                _sweeping = Count > 0;
            }
            foreach (var p in _pieces)
            {
                if (p.Resting) continue;
                p.Speed = Math.Min(750 * scale, p.Speed + 3250 * scale * dt);
                if (p.Row < 0)
                {
                    p.Angle += p.Spin * dt;
                    p.Center += new Vector(0, p.Speed * dt);
                    var (col, row) = Surface(p.Center.X);
                    if (p.Center.Y < Ground - row * StepY) continue;
                    Place(p, row, col);
                }
                var target = new Point(X(p.Column) + (p.Depth - 4.5) * .36 * scale,
                    Ground - p.Row * StepY + (p.Row == 0 ? 0 : (p.Depth * 7 % 3 - 1.5) * .8 * scale));
                var delta = target - p.Center;
                double distance = delta.Length;
                double step = Math.Max(p.Speed, 200 * scale) * dt;
                var move = distance <= step ? delta : delta * (step / distance);
                p.Angle += move.X * 180 / Math.PI * .8 / StepY;
                p.Center += move;
                if (distance > step) continue;
                if (Supported(p)) { p.Resting = true; p.Speed = 0; continue; }
                bool left = Occupied(p.Row - 1, p.Column - 1);
                bool right = Occupied(p.Row - 1, p.Column + 1);
                Free(p);
                Place(p, p.Row - 1, p.Column + (left || !right && random.Next(2) == 0 ? 1 : -1));
            }
        }
    }
}
