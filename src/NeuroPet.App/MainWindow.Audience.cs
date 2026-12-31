using System.Windows;
using NeuroPet.Core;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private readonly Dictionary<MainWindow, Point> _audienceSeats = new();
    private readonly Dictionary<MainWindow, long> _audienceRetry = new();
    private MainWindow? _audienceGoingTo;
    private long _nextAudienceUpdate;

    internal bool HasAudienceRole => _listeningTo != null || _audienceGoingTo != null;
    internal bool HasReachedAudienceSeat => _listeningTo != null && _mascot.IsListening;

    private bool AudienceAvailable(MainWindow pet) =>
        !pet.IsHiding && pet != this && pet != _duetPartner && pet != _rider && pet.IsVisible &&
        !pet._paused && !pet._dragging && pet._sceneHost == null && pet._sceneGuest == null &&
        pet._mount == null && pet._rider == null && !pet._mascot.IsSinging && !pet._mascot.IsChanging &&
        !pet._mascot.IsFollowing && pet._mascot.CanListen && pet._mascot.WorkArea == _mascot.WorkArea &&
        !pet.HasConversation;

    private void ClearAudience()
    {
        foreach (var (pet, seat) in _audienceSeats)
        {
            if (pet._audienceGoingTo == this)
            {
                pet._audienceGoingTo = null;
                pet._mascot.CancelErrandTo(seat.X);
            }
            if (pet._listeningTo == this)
            {
                pet._listeningTo = null;
                pet._mascot.StopListening();
            }
        }
        _audienceSeats.Clear();
        _audienceRetry.Clear();
        _nextAudienceUpdate = 0;
    }

    private void CancelAudienceApproach()
    {
        if (_audienceGoingTo is { } leader && leader._audienceSeats.TryGetValue(this, out var seat))
            _mascot.CancelErrandTo(seat.X);
        _audienceGoingTo = null;
    }

    private void UpdateAudience()
    {
        if (!_settings.Audience || _gameMode || _busy || Memory.Silent(DateTimeOffset.Now))
        { if (_audienceSeats.Count > 0) ClearAudience(); return; }
        if (_songPlayer?.CurrentTitle == null || !_mascot.IsSinging) return;
        long now = Environment.TickCount64;
        if (now < _nextAudienceUpdate) return;
        _nextAudienceUpdate = now + 400;
        foreach (var gone in _audienceRetry.Where(pair => pair.Value <= now || !pair.Key.IsVisible).Select(pair => pair.Key).ToArray())
            _audienceRetry.Remove(gone);
        var area = _mascot.WorkArea;
        var stage = _duetPartner != null
            ? new[] { _mascot.StagePosition.X, _duetPartner._mascot.StagePosition.X } : new[] { _mascot.StagePosition.X };
        double center = stage.Average(), stageY = _mascot.StagePosition.Y;
        // Keep the reserved height as well as the horizontal position so a
        // singer on a narrow ledge can have listeners on both levels.

        foreach (var (pet, seat) in _audienceSeats.ToArray())
        {
            if (AudienceAvailable(pet) && pet._listeningTo == this && pet._mascot.IsListening &&
                pet._mascot.IsOnGround(pet._mascot.Anchor)) continue;
            if (AudienceAvailable(pet) && pet._audienceGoingTo == this)
            {
                if (Math.Abs(pet._mascot.Anchor.X - seat.X) <= 18 * pet._scale &&
                    Math.Abs(pet._mascot.Anchor.Y - seat.Y) <= 2 && pet._mascot.CurrentOnGround &&
                    (pet._mascot.IsFree || pet._mascot.ErrandTo(seat.X)))
                {
                    pet._audienceGoingTo = null;
                    if (pet._mascot.Listen(center)) { pet._listeningTo = this; continue; }
                }
                else if (pet._mascot.ErrandTo(seat.X) || pet._mascot.Jumping) continue;
            }
            if (pet._audienceGoingTo == this)
            {
                pet._audienceGoingTo = null;
                pet._mascot.CancelErrandTo(seat.X);
            }
            if (pet._listeningTo == this) { pet._listeningTo = null; pet._mascot.StopListening(); }
            _audienceSeats.Remove(pet);
            // A new user action wins. Don't keep pulling an interrupted listener back.
            if (pet.IsVisible) _audienceRetry[pet] = now + (pet._dragging || pet._mascot.Activity is "falling" or "petted" ? 600 : 20000);
        }

        if (_songPlayer.NearEnd) return;
        foreach (var pet in Pets.Where(p => AudienceAvailable(p) && p._mascot.IsFree &&
            p._listeningTo == null && p._audienceGoingTo == null && !_audienceSeats.ContainsKey(p) &&
            _audienceRetry.GetValueOrDefault(p) <= now)
            .OrderBy(p => Math.Abs(p._mascot.Anchor.X - center)).ToArray())
        {
            var spot = StageSeating.AudienceSpot(area, stage, _audienceSeats.Values.Select(s => s.X),
                pet._mascot.Anchor.X, _scale, stageY, pet._mascot.IsOnGround);
            if (spot is not Point seat) continue;
            _audienceSeats[pet] = seat;
            if (Math.Abs(pet._mascot.Anchor.X - seat.X) <= 18 * pet._scale &&
                Math.Abs(pet._mascot.Anchor.Y - seat.Y) <= 2 && pet._mascot.CurrentOnGround)
            {
                if (pet._mascot.Listen(center)) pet._listeningTo = this;
            }
            else
            {
                pet._audienceGoingTo = this;
                if (Math.Abs(pet._mascot.Anchor.Y - seat.Y) > 2) pet._mascot.JumpTo(seat);
                else pet._mascot.ComeTo(seat);
            }
        }
    }
}
