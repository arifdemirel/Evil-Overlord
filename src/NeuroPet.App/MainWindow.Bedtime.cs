using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NeuroPet.Core;

namespace NeuroPet.App;

public partial class MainWindow
{
    private readonly Bedtime _bedtime = new();
    private long _sleepStart;
    private TextBlock[]? _sleepMarks;

    private bool FreeForBed() => DialogueAllowed && AvailableForPair && _settings.IdleChatter &&
        (_settings.DialogueBubbles || _settings.VoiceEnabled) && !_menuPressed && !ContextMenu.IsOpen &&
        !HasAudienceRole && !HasConversation && !HasQueuedInterjection && !_mascot.IsFollowing &&
        !_mascot.PursuingSnack && !VoiceInProgress() && Bubble.Visibility != Visibility.Visible;

    private bool ReadyForBed() => _mascot.IsFree && _mascot.IsOnGround(_mascot.Anchor) && FreeForBed();
    private bool CanComeDown() => _mascot.BorderPhase is "wall" or "grabWall" or "ceiling" or "grabCeiling" && FreeForBed();

    private void TickBedtime(DateTimeOffset now)
    {
        int hour = _settings.BedHour;
        if (!Bedtime.InWindow(now, hour))
        {
            _bedtime.Tick(now, hour, false, 0, false, 0);
            return;
        }
        bool blocked = _gameMode || _busy || Memory.Silent(now) || _paused || !IsVisible ||
            _celebration != null || _conversation != null || !_settings.IdleChatter ||
            Pets.Any(p => p._mascot.IsSinging);
        var candidates = blocked ? Array.Empty<MainWindow>() :
            Pets.Where(p => p.Account is "Neuron" or "Eviling").ToArray();
        var pair = candidates.Where(p => p.ReadyForBed()).DistinctBy(p => p.Account).ToArray();
        bool climbing = candidates.Any(p => p.CanComeDown());
        var cue = _bedtime.Tick(now, hour, blocked, pair.Length == 0 && !climbing ? 0 : DesktopActivity.IdleMilliseconds() ?? 0,
            pair.Length > 0, Random.Shared.NextDouble(), climbing);
        if (cue == BedCue.None) return;
        var available = cue is BedCue.Sleep or BedCue.Nap && climbing ?
            pair.Concat(candidates.Where(p => p.CanComeDown())).DistinctBy(p => p.Account).ToArray() : pair;
        if (available.Length == 0) return;
        if (cue == BedCue.Nap)
        {
            foreach (var pet in available) pet._mascot.Doze(45);
            return;
        }
        var speakers = pair.Length == 0 ? available : pair;
        var first = speakers.FirstOrDefault(p => p.Account == (_bedtime.NeuroFirst ? "Neuron" : "Eviling")) ?? speakers[0];
        var second = available.FirstOrDefault(p => p != first);
        first._freeAfter = now.AddSeconds(7);
        if (cue == BedCue.Urge) first._mascot.ChaseCursor(requested: true);
        else if (first._mascot.IsOnGround(first._mascot.Anchor)) first._mascot.Yawn();
        if (second != null && cue != BedCue.Urge) second._freeAfter = first._freeAfter;
        _ = FinishBedtimeAsync(first, second, cue);
    }

    private async Task FinishBedtimeAsync(MainWindow first, MainWindow? second, BedCue cue)
    {
        int generation = _bedtime.Generation, spoken = first._speechGeneration;
        int? otherSpoken = second?._speechGeneration;
        var delays = Bedtime.DelayMs(cue);
        bool Safe() => _bedtime.Generation == generation && _bedtime.Begun && _settings.BedHour >= 0 && _settings.IdleChatter &&
            !_locked && !Resting && !_gameMode && !_busy && !_originalRunning && IsVisible &&
            _celebration == null && !Memory.Silent(DateTimeOffset.Now) && !Pets.Any(p => p._mascot.IsSinging);
        await Task.Delay(delays.First);
        if (!Safe()) return;
        if (first._speechGeneration == spoken && first.FreeForBed())
        {
            if (cue == BedCue.Yawn && first._mascot.IsYawning) first.SayCategory("bed.yawn");
            if (cue == BedCue.Urge && (first._mascot.ChasingCursor || first.ReadyForBed())) first.SayCategory("bed.urge");
            if (cue == BedCue.Sleep && (first._mascot.IsYawning || first.CanComeDown() || first.ReadyForBed()))
            {
                first.SayCategory("bed.sleep");
                first._mascot.Doze(45);
            }
        }
        if (second == null || delays.Second == 0) return;
        await Task.Delay(delays.Second - delays.First);
        if (!Safe() || second._speechGeneration != otherSpoken) return;
        if (cue == BedCue.Yawn && second.ReadyForBed()) second._mascot.Yawn();
        if (cue == BedCue.Sleep && (second.ReadyForBed() || second.CanComeDown())) second._mascot.Doze(45);
    }

    private void DrawSleepMarks(double center, double above, double height)
    {
        if (!_mascot.IsAsleep || _gameMode || _busy)
        {
            if (_sleepMarks == null) return;
            foreach (var mark in _sleepMarks) Hearts.Children.Remove(mark);
            _sleepMarks = null;
            return;
        }
        if (_sleepMarks == null)
        {
            _sleepStart = Environment.TickCount64;
            _sleepMarks = new TextBlock[3];
            for (int i = 0; i < _sleepMarks.Length; i++)
            {
                var mark = _sleepMarks[i] = new TextBlock { Text = "Z", FontSize = 16, FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White, RenderTransform = new ScaleTransform(),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 0, BlurRadius = 3,
                        Color = System.Windows.Media.Colors.DarkSlateBlue } };
                Hearts.Children.Add(mark);
            }
        }
        double elapsed = (Environment.TickCount64 - _sleepStart - 900) / 3300d;
        for (int i = 0; i < _sleepMarks.Length; i++)
        {
            var mark = _sleepMarks[i];
            double t = Math.Max(0, elapsed - i / 3d) % 1;
            mark.Opacity = Math.Min(1, Math.Min(t * 5, (1 - t) * 3));
            var scale = (ScaleTransform)mark.RenderTransform;
            scale.ScaleX = scale.ScaleY = (.55 + .6 * t) * _scale;
            double drift = 14 + 24 * t + 2.4 * Math.Sin(7 * t);
            Canvas.SetLeft(mark, center + (_mascot.LookRight ? drift : -drift - 10) * _scale);
            Canvas.SetTop(mark, Math.Max(0, above + height - (65 + 44 * t) * _scale));
        }
    }
}
