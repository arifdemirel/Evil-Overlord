using System.Windows;
using NeuroPet.Core.Actions;

namespace NeuroPet.Core;

// Own only the walk to the marks. An interrupted player can never be
// pulled back into a match by a delayed render or a pending wager.
public sealed class RpsFormation
{
    public enum State { Gathering, Ready, Cancelled }
    private sealed class Place(Mascot pet, double x, double scale, bool right)
    {
        private readonly StageAction _walk = pet.TakeRpsPlace(x, scale);
        public bool Active(Rect area) => pet.WorkArea == area && pet.OwnsRpsPlace(_walk);
        public bool Ready => _walk.Ready;
        public void Face() { if (Ready) pet.LookRight = right; }
        public void Release() { if (pet.OwnsRpsPlace(_walk)) pet.StopRps(); }
    }

    private readonly Rect _area;
    private readonly long _deadline;
    private readonly Place _player;
    private readonly Place? _other;
    private Place? _referee;
    private bool _cancelled;
    public bool HasReferee => _referee?.Active(_area) == true;

    public RpsFormation(Mascot player, Mascot? other, Mascot? referee, double scale, long now)
    {
        _area = player.WorkArea;
        _deadline = now + 20000;
        if (other != null && (other == player || other.WorkArea != _area))
            throw new ArgumentException("Players must be distinct and on the same monitor.", nameof(other));
        double offset = Math.Min(92 * scale, _area.Width / 4);
        double margin = Math.Min(_area.Width / 2, offset + (other == null ? 50 : 70) * scale);
        double middle = Math.Clamp(other == null ? player.Anchor.X : (player.Anchor.X + other.Anchor.X) / 2,
            _area.Left + margin, _area.Right - margin);
        bool left = other == null ? middle < _area.Left + _area.Width / 2 : player.Anchor.X <= other.Anchor.X;
        _player = new(player, other == null ? middle : middle + (left ? -offset : offset), scale, left);
        if (other != null) _other = new(other, middle + (left ? offset : -offset), scale, !left);
        if (referee != null && referee != other && referee != player && referee.WorkArea == _area)
        {
            double x = other != null ? middle : middle + (referee.Anchor.X > middle ? offset : -offset);
            _referee = new(referee, x, scale, x < middle);
        }
    }

    public State Advance(long now, bool refereeAvailable)
    {
        if (_cancelled || !_player.Active(_area) || _other?.Active(_area) == false || now >= _deadline)
        {
            Release();
            return State.Cancelled;
        }
        if (_referee != null && (!refereeAvailable || !_referee.Active(_area)))
        {
            _referee.Release();
            _referee = null;
        }
        _player.Face();
        _other?.Face();
        _referee?.Face();
        return _player.Ready && _other?.Ready != false && _referee?.Ready != false ? State.Ready : State.Gathering;
    }

    public void Release()
    {
        _cancelled = true;
        _player.Release();
        _other?.Release();
        _referee?.Release();
        _referee = null;
    }
}
