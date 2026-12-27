namespace MealPlanner.Shared.Models;

/// <summary>What Home offers below the days.</summary>
public enum HomeOffer { None, HomeScreen, Account }

public static class HomeOffers
{
    /// <summary>One offer at a time, and after an answer the other waits until the next day.</summary>
    /// <param name="shown">What is on screen now. It isn't swapped when the other becomes due too.</param>
    public static HomeOffer Pick(bool homeScreenDue, bool accountDue, bool isIos, bool answeredToday, HomeOffer shown)
    {
        if (answeredToday) return HomeOffer.None;
        if (!homeScreenDue || !accountDue) return homeScreenDue ? HomeOffer.HomeScreen : accountDue ? HomeOffer.Account : HomeOffer.None;
        if (shown != HomeOffer.None) return shown;
        // The Home Screen app on an iPhone starts empty. Only an account brings the plan along.
        return isIos ? HomeOffer.Account : HomeOffer.HomeScreen;
    }

    /// <summary>
    /// The first look at a device: when it was first used, and what was said to the offers before 4.9, the guide that came
    /// on the first start and the line on Home to protect the account. Each counts as the first no.
    /// </summary>
    /// <param name="usedBefore">The app was used here before it kept this. Then today isn't the first visit.</param>
    /// <param name="guideClosed">The old guide was shown and closed.</param>
    /// <param name="lineOpenedOn">When the old line was opened without protecting the account afterwards.</param>
    public static (InstallOffer Install, AccountOffer Account) Begin(DateOnly today, bool usedBefore, bool guideClosed, DateOnly? lineOpenedOn)
    {
        var install = new InstallOffer(usedBefore || guideClosed || lineOpenedOn is not null ? today.AddDays(-1) : today);
        return (guideClosed ? install.Refuse(today) : install,
                lineOpenedOn is { } day ? new AccountOffer().Refuse(day) : new AccountOffer());
    }
}
