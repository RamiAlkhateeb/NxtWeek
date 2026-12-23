namespace MealPlanner.Shared.Services;

public static class EmailUtils
{
    /// <summary>Looks like an e-mail address. Whether it exists is found out by writing to it.</summary>
    public static bool IsValid(string email) =>
        System.Net.Mail.MailAddress.TryCreate(email, out var address) && address.Address == email && address.Host.Contains('.');
}
