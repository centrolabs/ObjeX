using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ObjeX.Core.Models;

namespace ObjeX.Tests.Integration;

/// <summary>The forced password is set over HTTP, so the response carries a cookie with the new security stamp.</summary>
public class ChangePasswordTests(ObjeXFactory factory) : IClassFixture<ObjeXFactory>
{
    [Fact]
    public async Task ForcedPassword_IsSet_AndTheCookieIsReissued()
    {
        var session = await NewUserSessionAsync("forced-ok");
        var page = await session.Client.GetStringAsync("/change-password", TestContext.Current.CancellationToken);
        Assert.Contains("action=\"/account/change-password\"", page);
        var pageToken = Regex.Match(page, $"name=\"{FormFieldName}\" value=\"([^\"]+)\"").Groups[1].Value;

        var response = await PostAsync(session, "new-pass", "new-pass", pageToken);

        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith($".AspNetCore.{IdentityConstants.ApplicationScheme}="));
        using var scope = factory.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = (await users.FindByNameAsync("forced-ok"))!;
        Assert.False(user.MustChangePassword);
        Assert.True(await users.CheckPasswordAsync(user, "new-pass"));
    }

    [Fact]
    public async Task WithoutAntiforgeryToken_IsRejected()
    {
        var session = await NewUserSessionAsync("forced-csrf");

        var response = await PostAsync(session, "new-pass", "new-pass", token: null);

        Assert.Equal("/not-found", response.Headers.Location?.OriginalString); // the 400 through the status code pages
        using var scope = factory.CreateScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByNameAsync("forced-csrf"))!.MustChangePassword);
    }

    [Fact]
    public async Task MismatchedConfirmation_ReturnsToTheFormWithAnError()
    {
        var session = await NewUserSessionAsync("forced-mismatch");

        var response = await PostAsync(session, "new-pass", "other", session.Token);

        Assert.StartsWith("/change-password?error=", response.Headers.Location?.OriginalString);
    }

    private string FormFieldName => factory.Services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.FormFieldName;

    private async Task<UiSession> NewUserSessionAsync(string name)
    {
        using (var scope = factory.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Assert.True((await users.CreateAsync(new User { UserName = name, Email = $"{name}@test.local", MustChangePassword = true }, "test1234")).Succeeded);
        }
        return await UiSession.LoginAsync(factory, name, "test1234");
    }

    private Task<HttpResponseMessage> PostAsync(UiSession session, string password, string confirm, string? token)
    {
        var fields = new List<KeyValuePair<string, string>> { new("password", password), new("confirm", confirm) };
        if (token is not null)
            fields.Add(new(FormFieldName, token));
        return session.Client.PostAsync("/account/change-password", new FormUrlEncodedContent(fields), TestContext.Current.CancellationToken);
    }
}
