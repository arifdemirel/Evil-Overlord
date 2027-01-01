using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using NeuroPet.App;
using NeuroPet.Core;

static partial class Program
{
    static void CheckSpeechLayout()
    {
        var caption = new PetCaption();
        var frame = new Border { Child = caption };
        var settings = new PetSettings { BubbleWidth = 160, BubbleFontSize = 16, CaptionStyle = true,
            CaptionOutline = 1, CaptionShadow = false };
        caption.Configure(frame, settings, "Eviling");
        void Layout(string text)
        {
            caption.Text = text;
            frame.Measure(new Size(300, 500));
            frame.Arrange(new Rect(frame.DesiredSize));
        }
        int Draw(double fraction)
        {
            caption.Reveal(fraction);
            frame.UpdateLayout();
            var bitmap = new RenderTargetBitmap(300, 500, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(frame);
            var pixels = new int[300 * 500];
            bitmap.CopyPixels(pixels, 300 * 4, 0);
            return pixels.Count(p => p != 0);
        }
        Layout("This little message should keep all its words together.");
        Check(caption.Lines.Count() > 1 && string.Join(" ", caption.Lines) == caption.Text,
            "English caption wraps at word boundaries");
        Size initial = frame.DesiredSize;
        var lines = caption.Lines.ToArray();
        var start = Draw(0);
        Check(start > 0 && caption.VisibleCount == 1, "typewriter immediately draws its first letter");
        int middle = Draw(.5);
        int end = Draw(1);
        Check(frame.Background == System.Windows.Media.Brushes.Transparent &&
            System.Windows.Media.VisualTreeHelper.HitTest(frame, new Point(frame.ActualWidth / 2, 5))?.VisualHit == frame,
            "outlined captions have a transparent target for dismissing speech");
        Check(start < middle && middle < end && caption.VisibleCount == caption.ElementCount,
            "typewriter draws progressively more caption pixels");
        Check(frame.IsMeasureValid && initial == frame.DesiredSize && lines.SequenceEqual(caption.Lines),
            "revealing a message leaves caption size and line breaks fixed");
        Layout("  First!\r\n\n  Second.   ");
        Check(caption.Lines.SequenceEqual(new[] {"First!", "Second."}), "explicit line breaks and punctuation");
        Layout("A\u0301👩‍🔧!");
        Check(caption.ElementCount == 3, "one step per combined letter or joined emoji");
        Layout(new string('W', 10000));
        Check(caption.Lines.Last().EndsWith('…') && caption.DesiredSize.Height <= 320 && caption.DesiredSize.Width <= settings.BubbleWidth,
            "long unbroken input is bounded and ends in an ellipsis");
        Layout("  ");
        Check(caption.ElementCount == 0 && Draw(1) == 0, "blank caption never shows stale text");
        settings.BubbleFont = "Consolas";
        settings.BubbleWidth = 145;
        caption.Configure(frame, settings, "Eviling");
        Layout("Hello there, my good friend");
        Check(caption.Lines.SequenceEqual(new[] { "Hello there,", "my good friend" }),
            "captions break at a natural pause when it fits in the same number of rows");
        Layout("Hello there, my very good friend");
        Check(caption.Lines.SequenceEqual(new[] { "Hello there, my", "very good friend" }),
            "punctuation cannot force an extra row");
        Check(PetCaption.RevealSeconds(10, 4) is > .54 and < .56 && PetCaption.RevealSeconds(800, 60) == 9 &&
            PetCaption.RevealSeconds(300, 1) == .65, "English reveal cadence and lifetime limits");
        Rect work = new(-1600, -200, 1600, 900);
        Check(MainWindow.CaptionBelow(-185, -40, 60, work) && !MainWindow.CaptionBelow(450, 610, 60, work)
            && !MainWindow.CaptionBelow(-140, 0, 60, work), "captions switch below a high pet on offset displays");
        Rect first = new(-1500, 125, 150, 40), second = new(-1400, 140, 120, 50);
        Check(MainWindow.ClearCaption(second, first, work, false) == new Rect(-1400, 73, 120, 50) &&
            MainWindow.ClearCaption(second, first, work, true) == new Rect(-1400, 167, 120, 50),
            "newer captions clear an earlier pet above or below with a two-pixel gap");
        Check(MainWindow.ClearCaption(second, new Rect(-900, 120, 80, 80), work, true) == second &&
            MainWindow.ClearCaption(new Rect(-1400, -180, 120, 50), new Rect(-1410, -190, 140, 55), work, false).Top == work.Top &&
            MainWindow.ClearCaption(new Rect(-1400, 630, 120, 50), new Rect(-1410, 650, 140, 50), work, true).Bottom == work.Bottom,
            "caption collision handling respects monitor limits and separate speech");

        var clock = new CaptionTiming(1000, 100, 4, true, true);
        Check(Math.Abs(clock.Lifetime - 10.3) < .001 && new CaptionTiming(0, 5, 4, true, true).Lifetime == 4 &&
            new CaptionTiming(0, 900, 4, true, true).Lifetime == 60, "spoken dialogue respects reading time and duration limits");
        Check(new CaptionTiming(0, 100, 4, true, false).Lifetime == 4, "status messages keep their original timeout");
        double before = clock.Progress(1800);
        Check(before is > 0 and < 1 && clock.SyncVoice(1800, 2) == 3.8 && clock.Progress(1800) == before &&
            clock.Progress(2700) > before && clock.Progress(3599) < 1 && clock.Progress(3600) == 1,
            "late audio paces the remaining letters from the current position");
        Check(clock.SyncVoice(4000, 5) == 6.8 && !clock.Typing && clock.Progress(4000) == 1,
            "a delayed recording never restarts finished text");
        var instant = new CaptionTiming(0, 30, 5, false, true);
        Check(instant.SyncVoice(50, 1) == 2.8 && !instant.Typing && instant.Progress(50) == 1,
            "voice timing respects disabled typing");
        var invalid = new CaptionTiming(0, 10, 4, true, true);
        Check(invalid.SyncVoice(50, double.NaN) == 0 && invalid.SyncVoice(100, -1) == 0 &&
            invalid.SyncVoice(150, 301) == 0 && invalid.Progress(551) == 1,
            "invalid voice durations leave natural timing intact");
        var prerecorded = new CaptionTiming(1000, 100, 4, true, true);
        prerecorded.Hold(1000);
        Check(prerecorded.Progress(1800) == 0, "recorded dialogue waits for the media to open before revealing text");
        prerecorded.SyncVoice(1800, 2);
        Check(prerecorded.Progress(1800) == 0 && prerecorded.Progress(2700) > .49 && prerecorded.Progress(3600) == 1,
            "recorded dialogue reveals alongside the clip from playback start");
        var stalled = new CaptionTiming(1000, 100, 4, true, true);
        stalled.Hold(1000);
        Check(stalled.Progress(2499) == 0 && stalled.Progress(3000) > 0,
            "a stalled media open cannot hold the caption indefinitely");
        var failed = new CaptionTiming(1000, 100, 4, true, true);
        failed.Hold(1000); failed.Release(1400);
        Check(failed.Progress(1500) > 0, "failed recording releases caption timing for fallback speech");
        var due = DateTimeOffset.UtcNow;
        var turn = new SpeechTurn(due).Postpone(due);
        Check(turn.Due == due.AddMilliseconds(300), "a busy speaker postpones a reply without blocking the UI");
        for (int i = 0; i < 32; i++) turn = turn.Postpone(turn.Due);
        Check(turn.Due == due.AddSeconds(9) && turn.Deadline == turn.Due, "social voice retries have a fixed deadline");
    }
}

