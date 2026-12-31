using System.Windows;

namespace NeuroPet.Core;

// Input is an in-memory BGRX image. Only rectangles leave the detector.
public static class LedgeDetector
{
    public static bool EligibleTitle(string title) => !string.IsNullOrWhiteSpace(title) &&
        !new[] { "password", "passkey", "incognito", "inprivate", "private browsing", "private window",
            "sign in", "log in", "login", "checkout", "banking", "wallet", "credit card", "authentication" }
            .Any(word => title.Contains(word, StringComparison.OrdinalIgnoreCase));

    public static bool IsGame(string? topic, string windowClass) =>
        topic is "desktop.minecraft" or "desktop.starrail" or "desktop.gacha" or "desktop.shooter" or
            "desktop.horror" or "desktop.party" or "desktop.survival" or "desktop.cards" or "desktop.moba" or
            "desktop.wukong" or "desktop.wuxia" or "desktop.steam" || topic is null or "desktop.other" &&
            windowClass.ToLowerInvariant() is "unitywndclass" or "unrealwindow" or "sdl_app" or "glfw30" or
                "valve001" or "riotwindowclass" or "lwjgl";

    public static bool EligibleSmallWindow(string title, string windowClass, Rect window, Rect work,
        string? topic = null, bool games = false)
    {
        if (window.Width < 420 || window.Height < 300 || !work.Contains(window) || !EligibleTitle(title)) return false;
        if (topic is "desktop.music" or "desktop.video" or "desktop.youtube" or "desktop.twitch" or
            "desktop.chat" or "desktop.social" or "desktop.browser" or "desktop.neuro") return true;
        if (games && IsGame(topic, windowClass)) return true;
        bool browser = windowClass.StartsWith("Chrome_Widget", StringComparison.OrdinalIgnoreCase) ||
            windowClass.StartsWith("Mozilla", StringComparison.OrdinalIgnoreCase);
        return browser && new[] { "Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera", "Vivaldi", "Chromium", "Comet",
            "Discord", "WhatsApp", "Telegram", "Spotify" }.Any(app => title.EndsWith(app, StringComparison.OrdinalIgnoreCase))
            || windowClass == "Qt5QWindowIcon" && title.EndsWith("VLC media player", StringComparison.OrdinalIgnoreCase);
    }

    // Adapted from NeuroPet Edges.java. Check texture only for candidate runs,
    // avoiding a second full-screen buffer of prefix sums.
    private static int Difference(int a, int b) => Math.Max(Math.Abs((a & 255) - (b & 255)),
        Math.Max(Math.Abs((a >> 8 & 255) - (b >> 8 & 255)), Math.Abs((a >> 16 & 255) - (b >> 16 & 255))));

    public static IReadOnlyList<Rect> Find(int[] pixels, int width, int height, IReadOnlyList<Rect> covered,
        int top = 100, bool game = false)
    {
        if (width < 112 || height < 100 || (long)width * height != pixels.Length) return [];
        int At(int x, int y) => pixels[Math.Clamp(y, 0, height - 1) * width + Math.Clamp(x, 0, width - 1)];
        bool Plain(int row, int left, int right)
        {
            int budget = Math.Max(2, (right - left) / 20);
            for (int i = row * width + left + 1; i < row * width + right; i++)
                if (Difference(pixels[i], pixels[i - 1]) > 12 && --budget < 0) return false;
            return true;
        }

        int Side(int x, int row, int direction)
        {
            int best = 0;
            for (int offset = -4; offset <= 24; offset++)
            {
                int column = x + offset * direction;
                if (column < 1 || column >= width - 1) continue;
                // A rounded corner can begin below and outside the top edge.
                for (int start = row + 1; start <= row + 3 + Math.Max(0, offset); start += 4)
                {
                    int gap = 0, y = start;
                    for (; y < height - 1 && gap <= 2; y++)
                    {
                        int i = y * width + column;
                        gap = Difference(pixels[i - 1], pixels[i + 1]) > 16 ? 0 : gap + 1;
                    }
                    best = Math.Max(best, y - gap - start);
                    if (best >= height - row - 2) return best;
                    start += (y - start - 1) / 4 * 4;
                }
            }
            return best;
        }

        var candidates = new List<(Rect Edge, double Score)>();
        void Evaluate(int left, int right, int y)
        {
            var strip = new Rect(left, y - 2, right - left, 5);
            foreach (var pet in covered)
                if (pet.Bottom > y + 4 && pet.IntersectsWith(strip)) return;
            if (game && left > width * .3 && right < width * .7 && y > height * .42 && y < height * .68) return;

            int before = 0, after = 0;
            for (int x = left; x < right; x += 3)
            {
                int i = y * width + x;
                before += Difference(pixels[i - width], pixels[i]);
                after += Difference(pixels[i], pixels[i + width]);
            }
            int row = after > before ? y + 1 : y;
            bool plainAbove = Plain(row - 2, left, right) && Plain(row - 4, left, right);
            if (!plainAbove && !Plain(row, left, right) && !Plain(row + 1, left, right)) return;
            bool atLeft = left <= 3, atRight = right >= width - 3;
            if (atLeft && atRight && !plainAbove) return;
            int depth = Math.Min(atLeft ? height : Side(left, row, -1), atRight ? height : Side(right - 1, row, 1));

            bool isolated = false;
            if (plainAbove)
            {
                int background = At((left + right) / 2, row - 3);
                bool Margin(int x, int direction)
                {
                    for (int d = 6; d <= 30; d += 4)
                        if (Difference(At(x + d * direction, row + 5), background) <= 8 &&
                            Difference(At(x + d * direction, row + 14), background) <= 8) return true;
                    return false;
                }
                if ((atLeft || Margin(left, -1)) && (atRight || Margin(right - 1, 1)))
                {
                    int total = 0, changed = 0;
                    for (int x = left + 4; x < right - 4; x += 7)
                    {
                        total++;
                        if (Difference(At(x, row + 3), background) > 8 || Difference(At(x, row + 6), background) > 8 ||
                            Difference(At(x, row + 12), background) > 8) changed++;
                    }
                    isolated = changed > total * 6 / 10;
                }
            }
            if (depth < 22 && !isolated) return;
            int extent = 1;
            if (depth >= 22 && !atLeft && !atRight)
            {
                for (int lower = Math.Min(height - 3, row + depth + 14); lower > row + 26; lower--)
                {
                    int n = 0, hits = 0;
                    for (int x = left + 8; x < right - 8; x += 5)
                    {
                        int i = lower * width + x;
                        n++;
                        if (Difference(pixels[i - width], pixels[i + width]) > 16) hits++;
                    }
                    if (hits < n * 8 / 10) continue;
                    if (depth >= (lower - row) * 7 / 10) extent = lower - row;
                    break;
                }
            }
            int span = right - left;
            double strength = Math.Min(1, Math.Max(before, after) * 3d / span / 70);
            double score = (.35 + .65 * strength) * (span < 130 ? .7 : span > 900 ? .8 : 1)
                * (depth >= 22 && isolated ? 1.2 : 1) * (extent > 1 ? 1.1 : 1);
            left = Math.Max(10, left);
            right = Math.Min(width - 10, right);
            candidates.Add((new Rect(left, row, right - left, extent), score));
        }

        for (int y = Math.Max(4, top); y < height - 34; y++)
        {
            int start = -1, end = 0, hits = 0;
            for (int x = 0; x <= width; x++)
            {
                int i = y * width + x;
                if (x < width && Difference(pixels[i - width], pixels[i + width]) > 16)
                {
                    if (start < 0) start = x;
                    end = x + 1;
                    hits++;
                    continue;
                }
                if (start < 0 || x < width && x - end < 2) continue;
                int span = end - start;
                if (span >= 112 && span - hits <= span * 6 / 100) Evaluate(start, end, y);
                start = -1;
                hits = 0;
            }
        }
        var result = new List<Rect>(24);
        foreach (var candidate in candidates.OrderByDescending(c => c.Score))
        {
            var edge = candidate.Edge;
            if (result.Any(other => Math.Abs(other.Y - edge.Y) <= 14 &&
                Math.Min(edge.Right, other.Right) - Math.Max(edge.Left, other.Left) > Math.Min(edge.Width, other.Width) / 2)) continue;
            result.Add(edge);
            if (result.Count == 24) break;
        }
        return result;
    }

    public static Rect Match(Rect old, IReadOnlyList<Rect> current, double maxScroll = 180) =>
        current.Where(r => Math.Abs(r.Left - old.Left) < 8 && Math.Abs(r.Width - old.Width) < 12 &&
            Math.Abs(r.Height - old.Height) < 12 && Math.Abs(r.Top - old.Top) <= maxScroll)
            .OrderBy(r => Math.Abs(r.Top - old.Top)).FirstOrDefault();
}
