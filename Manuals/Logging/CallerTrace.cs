namespace Manuals.Logging;

using System.Diagnostics;
using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

internal static class CallerTrace
{
    internal const string UserTagName = "enduser.id";

    internal const string ClientTagName = "oauth.client.id";

    internal const string TokenTagName = "oauth.token.id";

    internal static void Tag(Activity? activity, ClaimsPrincipal user) => activity
        ?.SetTag(UserTagName, user.FindFirstValue(JwtRegisteredClaimNames.Sub))
        .SetTag(ClientTagName, user.FindFirstValue(OpenIdConnectParameterNames.ClientId))
        .SetTag(TokenTagName, user.FindFirstValue(JwtRegisteredClaimNames.Jti));
}
