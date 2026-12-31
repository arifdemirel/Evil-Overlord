using System.Windows;
using NeuroPet.Core;
using Point = System.Windows.Point;

namespace NeuroPet.App;

public partial class MainWindow
{
    private static readonly ThrowCollisions Bumps = new();

    private Rect BodyBounds()
    {
        double w = PetImage.Width, h = PetImage.Height;
        if (!double.IsFinite(w) || !double.IsFinite(h)) return Rect.Empty;
        var area = _mascot.WorkArea;
        double x = Math.Clamp(_mascot.Anchor.X, area.Left + w / 2, Math.Max(area.Left + w / 2, area.Right - w / 2));
        double y = _mascot.Anchor.Y;
        if (_mascot.IsDangling && y < area.Bottom - 20 * _scale) y += 19 * _scale;
        return ThrowCollisions.Hitbox(new Point(x, y), w, h);
    }

    private bool FreeForBump => AvailableForPair && !_menuPressed && !ContextMenu.IsOpen &&
        _skit == null && !HasConversation && !HasAudienceRole && !HasQueuedInterjection &&
        _mascot.Meal == null && _mascot.Tasting == null && !HasPendingRps && _choiceCard == null;

    private void CheckThrowCollision()
    {
        if (_gameMode || _busy || _locked || !FreeForBump) return;
        long now = Environment.TickCount64;
        var body = BodyBounds();
        foreach (var target in Pets)
        {
            if (target == this || !target.FreeForBump || target._mascot.WorkArea != _mascot.WorkArea) continue;
            if (Bumps.TryHit(_mascot, body, target._mascot, target.BodyBounds(), now)) break;
        }
    }
}
