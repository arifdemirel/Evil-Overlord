using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using NeuroPet.Core;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using FontFamily = System.Windows.Media.FontFamily;

namespace NeuroPet.App;

public sealed class PetCaption : FrameworkElement
{
    private string _text = "";
    private sealed record Line(string Text, FormattedText Layout, int[] Starts);
    private Line[] _lines = [];
    private double _width, _dpi;
    private bool _dirty = true;
    private int _count, _shown = int.MaxValue;
    private double _progress = 1;
    internal IEnumerable<string> Lines => _lines.Select(l => l.Text);
    internal int VisibleCount => Math.Min(_count, _shown);
    internal int ElementCount => _count;
    private Typeface _face = new("Segoe UI");
    private double _size = 13;
    private Brush _ink = System.Windows.Media.Brushes.Black;
    private Pen? _outline;
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value;
            InvalidateCaption();
        }
    }

    private void InvalidateCaption()
    {
        _dirty = true;
        InvalidateMeasure();
        // ShowBubble needs the new dimensions before the next WPF layout pass.
        (Parent as Border)?.InvalidateMeasure();
        InvalidateVisual();
    }

    private static Color Parse(string? text, string fallback)
    {
        if (text is not { Length: 7 } || text[0] != '#' || !uint.TryParse(text.AsSpan(1),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            rgb = Convert.ToUInt32(fallback, 16);
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    internal static Brush Accent(PetSettings settings, string role, string? second)
    {
        Color Role(string name) => name switch
        {
            "Eviling" => Parse(settings.EvilAccent, "B3122E"),
            "Tuteling" => Parse(settings.TutelAccent, "2E8B57"),
            _ => Parse(settings.NeuroAccent, "D8468C")
        };
        if (!settings.RoleColors)
            return new SolidColorBrush(settings.CaptionStyle ? Parse(settings.AccentColor, "1B1024") :
                Parse(settings.BubbleBorder ?? settings.AccentColor, "E04AAE"));
        var first = Role(role);
        if (second == null || !settings.CaptionStyle) return new SolidColorBrush(first);
        return new LinearGradientBrush(first, Role(second), new Point(.35, 0), new Point(.65, 0));
    }

    internal void Configure(Border frame, PetSettings settings, string role, string? second = null, bool backing = false)
    {
        bool caption = settings.CaptionStyle;
        _size = Math.Clamp(settings.BubbleFontSize, 10, 40) * (backing ? .8 : 1);
        MaxWidth = Math.Clamp(settings.BubbleWidth, 120, 600);
        _face = new Typeface(new FontFamily(string.IsNullOrWhiteSpace(settings.BubbleFont) ? "Segoe UI" : settings.BubbleFont),
            FontStyles.Normal, caption ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        Brush edge = Accent(settings, role, second);
        _ink = new SolidColorBrush(caption ? Parse(settings.TextColor, "FFFFFF") :
            Parse(settings.BubbleInk ?? settings.TextColor, "2A1E3C"));
        var fill = Parse(settings.FillColor, "FFFFFF");
        fill.A = (byte)Math.Round(Math.Clamp(settings.BubbleOpacity, 0, 100) * 2.55);
        frame.Background = caption ? System.Windows.Media.Brushes.Transparent : new SolidColorBrush(fill);
        frame.BorderBrush = caption ? null : edge;
        frame.BorderThickness = new Thickness(caption ? 0 : 1);
        double gap = Math.Clamp(settings.BubbleGap, -40, 80);
        frame.Margin = Grid.GetRow(frame) == 2 ? new Thickness(4, gap, 4, 2) : new Thickness(4, 2, 4, gap);
        frame.Padding = new Thickness(10, caption ? 10 : 6, 10, caption ? 10 : 6);
        _outline = caption && settings.CaptionOutline > 0 ?
            new Pen(edge, Math.Clamp(settings.CaptionOutline, 0, 8) * 2) { LineJoin = PenLineJoin.Round } : null;
        Effect = caption && settings.CaptionShadow ?
            new DropShadowEffect { ShadowDepth = 2, BlurRadius = 4, Opacity = .65 } : null;
        InvalidateCaption();
    }

    internal void Reveal(double progress)
    {
        _progress = Math.Clamp(progress, 0, 1);
        int n = Math.Max(1, (int)Math.Ceiling(_count * _progress));
        if (n == _shown) return;
        _shown = n;
        InvalidateVisual();
    }

    internal static double RevealSeconds(int elements, double lifetime) =>
        Math.Min(lifetime * .65, Math.Clamp(.25 + .075 * Math.Ceiling(elements * .4), .3, 9));

    private FormattedText Format(string text) => new(text, CultureInfo.GetCultureInfo("en-US"),
        System.Windows.FlowDirection.LeftToRight, _face, _size, _ink, _dpi);

    // Measure complete lines once. Typing only repaints the visible prefix, so line
    // breaks, centring and the pet's position don't change as a word appears.
    private Line[] Wrap(double width, double maxHeight)
    {
        var normal = Wrap(width, maxHeight, false);
        if (normal.Length < 2 || normal[^1].Text.EndsWith('…') ||
            _text.AsSpan().IndexOfAny(",.!?…") < 0) return normal;
        var phrases = Wrap(width, maxHeight, true);
        return phrases.Length == normal.Length && !phrases[^1].Text.EndsWith('…') ? phrases : normal;
    }

    private Line[] Wrap(double width, double maxHeight, bool phrases)
    {
        var rows = new List<Line>();
        double height = 0;
        bool clipped = false;
        foreach (string paragraph in _text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var offsets = StringInfo.ParseCombiningCharacters(paragraph);
            int End(int i) => i < offsets.Length ? offsets[i] : paragraph.Length;
            bool Space(int i) => char.IsWhiteSpace(paragraph[offsets[i]]);
            int start = 0;
            while (start < offsets.Length)
            {
                // Exponential search keeps long, unbroken input cheap and never
                // splits a surrogate pair, combining mark or emoji sequence.
                string Slice(int end) => paragraph[End(start)..End(end)];
                int fit = start + 1, high = Math.Min(start + 16, offsets.Length);
                while (fit < high && Format(Slice(high)).Width <= width)
                {
                    fit = high;
                    high = Math.Min(offsets.Length, start + (high - start) * 2);
                }
                while (high - fit > 1)
                {
                    int mid = (fit + high) / 2;
                    if (Format(Slice(mid)).Width <= width) fit = mid;
                    else high = mid;
                }
                int end = fit;
                if (fit < offsets.Length && !Space(fit))
                {
                    while (end > start && !Space(end - 1)) end--;
                    if (end == start) end = fit;
                }
                while (end > start + 1 && Space(end - 1)) end--;
                if (phrases && end < offsets.Length)
                {
                    for (int i = end; i > start + (end - start) / 2; i--)
                    {
                        if (Space(i) && paragraph[offsets[i - 1]] is ',' or '.' or '!' or '?' or '…')
                        {
                            end = i;
                            break;
                        }
                    }
                }
                string text = Slice(end);
                var layout = Format(text);
                if (rows.Count > 0 && height + layout.Height > maxHeight) { clipped = true; break; }
                rows.Add(new(text, layout, StringInfo.ParseCombiningCharacters(text)));
                height += layout.Height;
                start = end;
                while (start < offsets.Length && Space(start)) start++;
            }
            if (clipped) break;
        }
        if (clipped)
        {
            var last = rows[^1];
            int take = last.Starts.Length;
            string tail = last.Text + "…";
            while (take > 0 && Format(tail).Width > width)
                tail = last.Text[..last.Starts[--take]].TrimEnd() + "…";
            rows[^1] = new(tail, Format(tail), StringInfo.ParseCombiningCharacters(tail));
        }
        return rows.ToArray();
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = Math.Max(1, Math.Min(available.Width, MaxWidth));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_dirty || _width != width || _dpi != dpi)
        {
            _width = width;
            _dpi = dpi;
            double height = Math.Max(_size * 1.5, Math.Min(320, SystemParameters.WorkArea.Height * .4));
            _lines = Wrap(width, height);
            // Avoid a tiny last line without adding a row or losing any text.
            if (_lines.Length > 1 && _lines[^1].Layout.Width <= width * .3 && !_lines[^1].Text.EndsWith('…'))
            {
                for (int percent = 95; percent > 50; percent -= 5)
                {
                    double narrower = width * percent / 100;
                    var candidate = Wrap(narrower, height);
                    if (candidate.Length > _lines.Length || candidate[^1].Text.EndsWith('…')) break;
                    _lines = candidate;
                    if (_lines[^1].Layout.Width > narrower * .5) break;
                }
            }
            _dirty = false;
            _count = _lines.Sum(l => l.Starts.Length);
            Reveal(_progress);
        }
        return _lines.Length == 0 ? new Size() :
            new Size(Math.Ceiling(_lines.Max(l => l.Layout.Width)), Math.Ceiling(_lines.Sum(l => l.Layout.Height)));
    }

    protected override void OnRender(DrawingContext dc)
    {
        int left = _shown;
        double y = 0;
        foreach (var line in _lines)
        {
            if (left <= 0) break;
            var visible = left >= line.Starts.Length ? line.Layout : Format(line.Text[..line.Starts[left]]);
            var origin = new Point((RenderSize.Width - line.Layout.Width) / 2, y);
            if (_outline != null) dc.DrawGeometry(null, _outline, visible.BuildGeometry(origin));
            dc.DrawText(visible, origin);
            left -= line.Starts.Length;
            y += line.Layout.Height;
        }
    }
}
