namespace MealPlanner.Shared.Models;

/// <summary>When Home offers to put the app on the Home Screen: not to somebody who just arrived, and at most twice.</summary>
public sealed record InstallOffer(DateOnly FirstVisit, int Refusals = 0, DateOnly? RefusedOn = null)
{
    private const int DaysUntilSecond = 7;

    /// <param name="hasPlanned">Somebody has planned a meal or added one of their own.</param>
    public bool IsDue(DateOnly today, bool isSignedIn, bool hasPlanned) => Refusals switch
    {
        0 => isSignedIn || hasPlanned || today > FirstVisit,
        1 => today >= RefusedOn?.AddDays(DaysUntilSecond),
        _ => false
    };

    public InstallOffer Refuse(DateOnly today) => this with { Refusals = Refusals + 1, RefusedOn = today };
}
