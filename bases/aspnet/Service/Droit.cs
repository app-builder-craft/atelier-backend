using Microsoft.AspNetCore.Authorization;

namespace Atelier;

internal sealed record Droit(string Action, params string[] Profils)
{
    public bool Accorde(string? profil) => Profils.Contains(profil, StringComparer.Ordinal);

    public RouteHandlerBuilder Exiger(RouteHandlerBuilder route) =>
        route.RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireRole(Profils).Build());
}

internal sealed record PageMenu(string Titre, string Chemin, Droit[] Actions, Droit? Acces = null);
