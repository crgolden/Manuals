namespace Manuals.Tests.Unit.Logging;

using System.Diagnostics;
using System.Security.Claims;
using Manuals.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

[Trait("Category", "Unit")]
public sealed class CallerTraceTests
{
    [Fact]
    public void Tag_NamesTheUserTheClientAndTheToken()
    {
        // Arrange
        string userId = Generated.NewUserId().ToString(),
            clientId = Generated.NewName(),
            tokenId = Generated.NewName();
        var user = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtRegisteredClaimNames.Sub, userId),
            new Claim(OpenIdConnectParameterNames.ClientId, clientId),
            new Claim(JwtRegisteredClaimNames.Jti, tokenId)
        ]));
        using var activity = new Activity(Generated.NewName());

        // Act
        CallerTrace.Tag(activity, user);

        // Assert
        Assert.Equal(userId, activity.GetTagItem(CallerTrace.UserTagName));
        Assert.Equal(clientId, activity.GetTagItem(CallerTrace.ClientTagName));
        Assert.Equal(tokenId, activity.GetTagItem(CallerTrace.TokenTagName));
    }

    [Fact]
    public void Tag_LeavesAnAnonymousRequestUntagged()
    {
        // Arrange
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        using var activity = new Activity(Generated.NewName());

        // Act
        CallerTrace.Tag(activity, anonymous);

        // Assert
        Assert.Empty(activity.TagObjects);
    }

    [Fact]
    public void Tag_AcceptsARequestThatIsNotTraced()
    {
        // Arrange
        var user = new ClaimsPrincipal(new ClaimsIdentity());

        // Act
        var exception = Record.Exception(() => CallerTrace.Tag(activity: null, user));

        // Assert
        Assert.Null(exception);
    }
}
