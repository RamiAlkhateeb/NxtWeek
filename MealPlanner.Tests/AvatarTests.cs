using System.Net;
using System.Text;
using MealPlanner.Shared.Services;

namespace MealPlanner.Tests;

public class AvatarTests
{
    private const string Photo = "data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQABAAD";

    private sealed class Fake(Func<HttpRequestMessage, string?> answer) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Seen { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Seen.Add((request.Method.Method, request.RequestUri!.AbsolutePath, request.Content is null ? null : await request.Content.ReadAsStringAsync(token)));
            var text = answer(request) ?? throw new HttpRequestException("offline");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (AvatarService Service, Fake Fake) Make(Func<HttpRequestMessage, string?> answer)
    {
        var fake = new Fake(answer);
        return (new AvatarService(new FirebaseRest(new HttpClient(fake), new FirebaseOptions { DatabaseUrl = "https://db.example/" })), fake);
    }

    [Fact]
    public void Every_avatar_has_a_drawing_and_a_name()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "MealPlanner.Web"))) root = Path.GetDirectoryName(root)!;
        var words = File.ReadAllText(Path.Combine(root, "MealPlanner.Shared/Services/LocalizationService.cs"));
        Assert.Equal(Avatars.All.Count, Avatars.All.Distinct().Count());
        foreach (var id in Avatars.All)
        {
            Assert.True(File.Exists(Path.Combine(root, "MealPlanner.Web/wwwroot", Avatars.Url(id)!)), id);
            Assert.Contains($"[\"avatar_{id}\"]", words);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("robot")]
    [InlineData("../meals/soup")]
    [InlineData("photo:1")]
    public void Only_known_ids_have_a_drawing(string? value) => Assert.Null(Avatars.Url(value));

    [Theory]
    [InlineData(Photo, true)]
    [InlineData("https://example.com/who-looked-at-me.jpg", false)]
    [InlineData("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciLz4=", false)]
    [InlineData("data:image/jpeg;base64,", false)]
    [InlineData(null, false)]
    public void Only_embedded_jpegs_are_photos(string? value, bool safe) => Assert.Equal(safe, Avatars.IsSafePhoto(value));

    [Fact]
    public void Too_large_a_photo_is_not_shown() => Assert.False(Avatars.IsSafePhoto(Photo + new string('A', 300_000)));

    [Theory]
    [InlineData("rami", "R")]
    [InlineData(" سارة", "س")]
    [InlineData("  ", "?")]
    [InlineData(null, "?")]
    public void Initial_is_the_first_letter(string? name, string expected) => Assert.Equal(expected, Avatars.Initial(name));

    [Fact]
    public async Task Picking_an_avatar_deletes_the_photo_in_the_same_write()
    {
        var (service, fake) = Make(_ => "null");
        await service.SetAsync("a b", "lemon");
        Assert.Equal(("PATCH", "/users/a%20b.json", "{\"avatar\":\"lemon\",\"avatarPhoto\":null}"), fake.Seen.Single());
    }

    [Fact]
    public async Task A_photo_is_saved_before_the_avatar_points_to_it_and_is_not_read_again()
    {
        var (service, fake) = Make(_ => "null");
        var avatar = await service.SetPhotoAsync("me", Photo);
        Assert.True(Avatars.IsPhoto(avatar));
        Assert.Equal(["/users/me/avatarPhoto.json", "/users/me/avatar.json"], fake.Seen.Select(s => s.Path));
        Assert.Equal(Photo, await service.GetPhotoAsync("me", avatar));
        Assert.Equal(2, fake.Seen.Count);
    }

    [Fact]
    public async Task Without_a_connection_the_avatar_stays_as_it_was()
    {
        var (service, fake) = Make(_ => null);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.SetPhotoAsync("me", Photo));
        Assert.DoesNotContain(fake.Seen, s => s.Path == "/users/me/avatar.json");
    }

    [Fact]
    public async Task A_photo_that_could_not_be_read_is_tried_again()
    {
        string? answer = null;
        var (service, _) = Make(_ => answer);
        Assert.Null(await service.GetPhotoAsync("bob", "photo:1"));
        answer = $"\"{Photo}\"";
        Assert.Equal(Photo, await service.GetPhotoAsync("bob", "photo:1"));
        answer = "\"https://example.com/x.jpg\"";
        Assert.Equal(Photo, await service.GetPhotoAsync("bob", "photo:1"));
        Assert.Null(await service.GetPhotoAsync("bob", "photo:2"));
    }
}
