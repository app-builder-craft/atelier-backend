using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Studio;

internal sealed class Jeton(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory journal,
    UrlEncoder encodeur, BaseStudio baseStudio) : AuthenticationHandler<AuthenticationSchemeOptions>(options, journal, encodeur)
{
    public const string Schema = "Bearer";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var entete)
            || !entete.Scheme.Equals(Schema, StringComparison.OrdinalIgnoreCase)
            || entete.Parameter is not { Length: 64 } jeton)
            return AuthenticateResult.NoResult();

        var identite = await baseStudio.Identifier(jeton, Context.RequestAborted);
        if (identite is null)
            return AuthenticateResult.Fail("Session inconnue.");

        Context.Features.Set(identite);
        var revendications = new List<Claim> { new(ClaimTypes.NameIdentifier, identite.Personne) };
        if (Identite.PeutReserver(identite.Profil))
            revendications.Add(new(Identite.Revendication, Identite.Droit));
        return AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity(revendications, Schema)), Schema));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = Schema;
        return base.HandleChallengeAsync(properties);
    }
}
