using DottoressaIorio.App.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using AuthorizationExtensions = DottoressaIorio.App.Middleware.AuthorizationExtensions;

namespace DottoressaIorio.App.Tests;

[Trait("Category", "Unit")]
public class AuthorizationExtensionsTests
{
    private const string Allowed = @"DOMAIN\user";

    [Theory]
    [InlineData(Allowed, Allowed, true, true)]
    [InlineData(Allowed, @"domain\USER", true, true)]
    [InlineData(Allowed, @"OTHER\user", true, false)]
    [InlineData(Allowed, "user", true, false)]
    [InlineData(Allowed, Allowed + " ", true, false)]
    [InlineData(Allowed, null, true, false)]
    [InlineData(Allowed, "", true, false)]
    [InlineData(Allowed, "  ", true, false)]
    [InlineData(null, Allowed, true, false)]
    [InlineData("", Allowed, true, false)]
    [InlineData("  ", Allowed, true, false)]
    [InlineData(Allowed, null, false, false)]
    [InlineData(Allowed, Allowed, false, false)]
    public async Task SpecificUserOnly_RequiresAuthenticatedFullNameMatch(
        string? allowed, string? name, bool authenticated, bool expected)
    {
        using var provider = CreateProvider(true, allowed);
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var result = await authorization.AuthorizeAsync(Principal(name, authenticated), null, "SpecificUserOnly");

        Assert.Equal(expected, result.Succeeded);
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, true, true)]
    public async Task DefaultAndFallbackPolicies_EvaluateAuthenticationIndependentlyOfName(
        bool negotiate, bool authenticated, bool expectedDefault, bool expectedFallback)
    {
        using var provider = CreateProvider(negotiate, Allowed);
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        var user = Principal(@"DOMAIN\other", authenticated);
        var fallback = await policies.GetFallbackPolicyAsync();
        Assert.NotNull(fallback);
        var defaultResult = await authorization.AuthorizeAsync(user, null, await policies.GetDefaultPolicyAsync());
        var fallbackResult = await authorization.AuthorizeAsync(user, null, fallback);

        Assert.Equal(expectedDefault, defaultResult.Succeeded);
        Assert.Equal(expectedFallback, fallbackResult.Succeeded);
    }

    private static ClaimsPrincipal Principal(string? name, bool authenticated)
    {
        var identity = new ClaimsIdentity(authenticated ? "Test" : null);
        if (name != null) identity.AddClaim(new Claim(ClaimTypes.Name, name));
        return new ClaimsPrincipal(identity);
    }

    private static ServiceProvider CreateProvider(bool negotiate, string? allowed) =>
        new ServiceCollection().AddLogging()
            .AddDottoressaIorioAuthorization(new ConfigurationBuilder().Build(), negotiate, allowed!)
            .BuildServiceProvider();

    [Fact]
    public void IsSpecificUserAllowed_WhenNegotiateDisabled_ReturnsTrue()
    {
        var result = AuthorizationExtensions.IsSpecificUserAllowed(
            useNegotiate: false,
            allowedUsername: "DOMAIN\\user",
            identityName: null,
            isAuthenticated: false);

        Assert.True(result);
    }

    [Fact]
    public void IsSpecificUserAllowed_WhenNegotiateEnabledAndUserMatches_IgnoresCase()
    {
        var result = AuthorizationExtensions.IsSpecificUserAllowed(
            useNegotiate: true,
            allowedUsername: "DOMAIN\\User",
            identityName: "domain\\user",
            isAuthenticated: true);

        Assert.True(result);
    }

    [Fact]
    public void IsSpecificUserAllowed_WhenNegotiateEnabledAndUserDoesNotMatch_ReturnsFalse()
    {
        var result = AuthorizationExtensions.IsSpecificUserAllowed(
            useNegotiate: true,
            allowedUsername: "DOMAIN\\user1",
            identityName: "DOMAIN\\user2",
            isAuthenticated: true);

        Assert.False(result);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void IsFallbackAuthorized_ReturnsExpected(bool useNegotiate, bool isAuthenticated, bool expected)
    {
        var result = AuthorizationExtensions.IsFallbackAuthorized(useNegotiate, isAuthenticated);

        Assert.Equal(expected, result);
    }
}
