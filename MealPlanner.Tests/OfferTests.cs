using MealPlanner.Shared.Models;

namespace MealPlanner.Tests;

public class InstallOfferTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(false, false, 0, false)] // just arrived
    [InlineData(false, true, 0, true)]   // the first planned meal
    [InlineData(true, false, 0, true)]   // signed in
    [InlineData(false, false, 1, true)]  // another day
    public void Waits_for_a_planned_meal_an_account_or_another_day(bool signedIn, bool planned, int daysLater, bool due) =>
        Assert.Equal(due, new InstallOffer(Today).IsDue(Today.AddDays(daysLater), signedIn, planned));

    [Fact]
    public void After_a_no_it_comes_back_once_a_week_later()
    {
        var refused = new InstallOffer(Today).Refuse(Today);
        Assert.False(refused.IsDue(Today, true, true));
        Assert.False(refused.IsDue(Today.AddDays(6), true, true));
        Assert.True(refused.IsDue(Today.AddDays(7), false, false));

        var again = refused.Refuse(Today.AddDays(7));
        Assert.False(again.IsDue(Today.AddDays(14), true, true));
        Assert.False(again.IsDue(Today.AddYears(1), true, true));
    }
}

public class AccountOfferTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(0, 0, false)]  // just arrived
    [InlineData(2, 0, false)]
    [InlineData(3, 0, true)]   // three meals
    [InlineData(1, 1, true)]   // some meals, another day
    [InlineData(0, 30, false)] // nothing to lose
    public void Waits_until_there_is_something_to_lose(int made, int daysLater, bool due) =>
        Assert.Equal(due, new AccountOffer().IsDue(Today.AddDays(daysLater), Today, made));

    [Fact]
    public void After_a_no_it_comes_back_once_two_weeks_later()
    {
        var refused = new AccountOffer().Refuse(Today);
        Assert.False(refused.IsDue(Today, Today, 10));
        Assert.False(refused.IsDue(Today.AddDays(13), Today, 10));
        Assert.True(refused.IsDue(Today.AddDays(14), Today, 1));
        Assert.False(refused.IsDue(Today.AddDays(14), Today, 0));

        var again = refused.Refuse(Today.AddDays(14));
        Assert.False(again.IsDue(Today.AddDays(28), Today, 10));
        Assert.False(again.IsDue(Today.AddYears(1), Today, 10));
    }
}

public class HomeOffersTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(false, false, false, HomeOffer.None)]
    [InlineData(true, false, true, HomeOffer.HomeScreen)]
    [InlineData(false, true, false, HomeOffer.Account)]
    [InlineData(true, true, true, HomeOffer.Account)]     // both, on an iPhone
    [InlineData(true, true, false, HomeOffer.HomeScreen)] // both, on Android
    public void Shows_one_at_a_time_and_on_an_iPhone_the_account_first(bool homeScreen, bool account, bool isIos, HomeOffer expected)
    {
        Assert.Equal(expected, HomeOffers.Pick(homeScreen, account, isIos, answeredToday: false, shown: HomeOffer.None));
        Assert.Equal(HomeOffer.None, HomeOffers.Pick(homeScreen, account, isIos, answeredToday: true, shown: HomeOffer.None));
    }

    [Theory]
    [InlineData(HomeOffer.HomeScreen, true)]
    [InlineData(HomeOffer.Account, false)]
    public void Does_not_swap_the_card_on_screen(HomeOffer shown, bool isIos)
    {
        Assert.Equal(shown, HomeOffers.Pick(true, true, isIos, answeredToday: false, shown));
        // Once it is no longer due, the other may come.
        Assert.NotEqual(shown, HomeOffers.Pick(shown == HomeOffer.Account, shown == HomeOffer.HomeScreen, isIos, answeredToday: false, shown));
    }

    [Fact]
    public void A_new_visitor_is_offered_nothing_yet()
    {
        var (install, account) = HomeOffers.Begin(Today, usedBefore: false, guideClosed: false, lineOpenedOn: null);
        Assert.Equal(new InstallOffer(Today), install);
        Assert.Equal(new AccountOffer(), account);
        Assert.False(install.IsDue(Today, false, false));
        Assert.False(account.IsDue(Today, install.FirstVisit, 2));
    }

    [Fact]
    public void Who_used_the_app_before_is_not_a_new_visitor()
    {
        var (install, account) = HomeOffers.Begin(Today, usedBefore: true, guideClosed: false, lineOpenedOn: null);
        Assert.True(install.IsDue(Today, false, false));
        Assert.True(account.IsDue(Today, install.FirstVisit, 1));
    }

    [Fact]
    public void An_older_no_counts_as_the_first()
    {
        var (install, account) = HomeOffers.Begin(Today, usedBefore: true, guideClosed: true, lineOpenedOn: Today.AddDays(-4));
        Assert.False(install.IsDue(Today.AddDays(6), true, true));
        Assert.True(install.IsDue(Today.AddDays(7), true, true));
        Assert.False(install.Refuse(Today.AddDays(7)).IsDue(Today.AddYears(1), true, true));

        // Fourteen days after the line was opened, not after the update.
        Assert.False(account.IsDue(Today.AddDays(9), install.FirstVisit, 10));
        Assert.True(account.IsDue(Today.AddDays(10), install.FirstVisit, 10));
        Assert.False(account.Refuse(Today.AddDays(10)).IsDue(Today.AddYears(1), install.FirstVisit, 10));
    }
}
