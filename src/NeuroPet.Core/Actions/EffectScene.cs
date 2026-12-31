using System.Globalization;
using System.Windows;

namespace NeuroPet.Core.Actions;

// Evaluate a small numeric expression language against a snapshot. Pack text
// never reaches an external interpreter, reflection or an OS command.
public readonly record struct EffectScene(Point Anchor, Point Cursor, Rect Work, Rect? Window)
{
    internal double? Value(string? expression, bool right)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 512) return null;
        string body = expression.Trim();
        if ((body.StartsWith("${") || body.StartsWith("#{")) && body.EndsWith('}')) body = body[2..^1];
        try { return new Reader(body, this, right).Read(); }
        catch (FormatException) { return null; }
    }

    private sealed class Reader(string text, EffectScene scene, bool right)
    {
        private int _p;
        private void Spaces() { while (_p < text.Length && char.IsWhiteSpace(text[_p])) _p++; }
        private bool Take(string token)
        {
            Spaces();
            if (!text.AsSpan(_p).StartsWith(token, StringComparison.Ordinal)) return false;
            _p += token.Length;
            return true;
        }
        internal double Read()
        {
            double value = Parse(0, 0);
            Spaces();
            return _p == text.Length && double.IsFinite(value) ? value : throw new FormatException();
        }

        private static readonly (string Symbol, int Precedence)[] Operators =
        [
            ("||",1), ("&&",2), ("==",3), ("!=",3), ("<=",4), (">=",4), ("<",4), (">",4),
            ("+",5), ("-",5), ("*",6), ("/",6), ("%",6)
        ];

        private double Parse(int min, int depth)
        {
            if (depth > 32) throw new FormatException();
            double a;
            if (Take("!")) a = Parse(7, depth + 1) == 0 ? 1 : 0;
            else if (Take("-")) a = -Parse(7, depth + 1);
            else if (Take("("))
            {
                a = Parse(0, depth + 1);
                if (!Take(")")) throw new FormatException();
            }
            else
            {
                Spaces();
                int start = _p;
                while (_p < text.Length && (char.IsAsciiLetterOrDigit(text[_p]) || text[_p] is '.' or '_')) _p++;
                if (_p == start) throw new FormatException();
                string word = text[start.._p];
                if (Take("("))
                {
                    if (word == "Math.random") a = Random.Shared.NextDouble();
                    else if (word.EndsWith(".isOn", StringComparison.Ordinal) && Take("mascot.anchor"))
                        a = Touches(word) ? 1 : 0;
                    else
                    {
                        double arg = Parse(0, depth + 1);
                        a = word switch
                        {
                            "Math.abs" => Math.Abs(arg), "Math.floor" => Math.Floor(arg),
                            "Math.ceil" => Math.Ceiling(arg), "Math.round" => Math.Floor(arg + .5),
                            "Math.min" when Take(",") => Math.Min(arg, Parse(0, depth + 1)),
                            "Math.max" when Take(",") => Math.Max(arg, Parse(0, depth + 1)),
                            _ => throw new FormatException()
                        };
                    }
                    if (!Take(")")) throw new FormatException();
                }
                else a = Number(word);
            }
            while (true)
            {
                if (!double.IsFinite(a)) throw new FormatException();
                string? op = null;
                int precedence = 0;
                foreach (var pair in Operators)
                    if (pair.Precedence >= min && Take(pair.Symbol))
                    { op = pair.Symbol; precedence = pair.Precedence; break; }
                if (op == null) return a;
                double b = Parse(precedence + 1, depth + 1);
                a = op switch
                {
                    "+" => a + b, "-" => a - b, "*" => a * b, "/" => a / b, "%" => a % b,
                    "<" => a < b ? 1 : 0, ">" => a > b ? 1 : 0, "<=" => a <= b ? 1 : 0, ">=" => a >= b ? 1 : 0,
                    "==" => a == b ? 1 : 0, "!=" => a != b ? 1 : 0,
                    "&&" => a != 0 && b != 0 ? 1 : 0, "||" => a != 0 || b != 0 ? 1 : 0,
                    _ => throw new FormatException()
                };
            }
        }

        private bool Touches(string word) => word switch
        {
            "mascot.environment.floor.isOn" => Math.Abs(scene.Anchor.Y - scene.Work.Bottom) < 2,
            "mascot.environment.ceiling.isOn" => Math.Abs(scene.Anchor.Y - scene.Work.Top) < 2,
            "mascot.environment.workArea.leftBorder.isOn" => Math.Abs(scene.Anchor.X - scene.Work.Left) < 2,
            "mascot.environment.workArea.rightBorder.isOn" => Math.Abs(scene.Anchor.X - scene.Work.Right) < 2,
            "mascot.environment.activeIE.leftBorder.isOn" => scene.Window is Rect l && Math.Abs(scene.Anchor.X - l.Left) < 2 && scene.Anchor.Y >= l.Top && scene.Anchor.Y <= l.Bottom,
            "mascot.environment.activeIE.rightBorder.isOn" => scene.Window is Rect r && Math.Abs(scene.Anchor.X - r.Right) < 2 && scene.Anchor.Y >= r.Top && scene.Anchor.Y <= r.Bottom,
            _ => throw new FormatException()
        };

        private double Number(string name)
        {
            if (double.TryParse(name, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)) return n;
            if (name.StartsWith("mascot.environment.", StringComparison.Ordinal)) name = name["mascot.environment.".Length..];
            return name switch
            {
                "true" => 1, "false" => 0, "mascot.lookRight" => right ? 1 : 0,
                "mascot.anchor.x" or "FootX" => scene.Anchor.X, "mascot.anchor.y" or "FootY" => scene.Anchor.Y,
                "cursor.x" => scene.Cursor.X, "cursor.y" => scene.Cursor.Y,
                "screen.width" or "workArea.width" => scene.Work.Width,
                "screen.height" or "workArea.height" => scene.Work.Height,
                "workArea.left" => scene.Work.Left, "workArea.right" => scene.Work.Right,
                "workArea.top" => scene.Work.Top, "workArea.bottom" => scene.Work.Bottom,
                "activeIE.left" => scene.Window?.Left ?? double.NaN, "activeIE.right" => scene.Window?.Right ?? double.NaN,
                "activeIE.top" => scene.Window?.Top ?? double.NaN, "activeIE.bottom" => scene.Window?.Bottom ?? double.NaN,
                "activeIE.width" => scene.Window?.Width ?? double.NaN, "activeIE.height" => scene.Window?.Height ?? double.NaN,
                _ => throw new FormatException()
            };
        }
    }
}
