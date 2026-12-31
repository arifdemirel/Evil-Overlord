namespace NeuroPet.Core;

public enum RpsResult { Draw, Foul, Rematch, FirstWins, SecondWins }

/// <summary>One wager spans all void rounds. Signs are rock, scissors, paper.</summary>
public sealed class RpsMatch(Random random, bool wager)
{
    public bool Wager { get; } = wager;
    public int First { get; private set; }
    public int Second { get; private set; }
    public bool Late { get; private set; }
    public int Round { get; private set; }
    public RpsResult Result { get; private set; }
    public bool Finished => Round > 0 && Result is RpsResult.FirstWins or RpsResult.SecondWins;
    // A rematch can have a winner for the referee to show without settling the wager.
    public bool? FirstWonRound => Round == 0 || Result is RpsResult.Draw or RpsResult.Foul
        ? null : (First + 1) % 3 == Second;
    private int _draws;
    private bool _caught, _rematched;

    public void Next(int? userSign = null, bool evilSecond = false)
    {
        if (Finished) throw new InvalidOperationException("Match already finished.");
        if (userSign is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(userSign));
        Round++;
        First = userSign ?? random.Next(3);
        Late = !userSign.HasValue && evilSecond && !_caught && random.NextDouble() < .18;
        Second = Late ? (First + 2) % 3 : random.Next(3);
        if (Late) { _caught = true; Result = RpsResult.Foul; return; }
        if (First == Second)
        {
            if (++_draws <= 3) { Result = RpsResult.Draw; return; }
            Second = (First + 1 + random.Next(2)) % 3;
        }
        if (!userSign.HasValue && !_rematched && random.NextDouble() < .35)
        {
            _rematched = true;
            Result = RpsResult.Rematch;
            return;
        }
        Result = (First + 1) % 3 == Second ? RpsResult.FirstWins : RpsResult.SecondWins;
    }
}
