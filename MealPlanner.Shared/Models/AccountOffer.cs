namespace MealPlanner.Shared.Models;

/// <summary>When Home offers to protect the account: once there is something to lose, and at most twice.</summary>
public sealed record AccountOffer(int Refusals = 0, DateOnly? RefusedOn = null)
{
    private const int DaysUntilSecond = 14;
    private const int WorthKeeping = 3;

    /// <param name="made">How many meals somebody has planned or added.</param>
    public bool IsDue(DateOnly today, DateOnly firstVisit, int made) => made > 0 && Refusals switch
    {
        0 => made >= WorthKeeping || today > firstVisit,
        1 => today >= RefusedOn?.AddDays(DaysUntilSecond),
        _ => false
    };

    public AccountOffer Refuse(DateOnly today) => new(Refusals + 1, today);
}
