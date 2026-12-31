using Microsoft.AspNetCore.Authorization;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal sealed record Droit(string Action, params string[] Profils)
{
    public bool Accorde(string? profil) => Profils.Contains(profil, StringComparer.Ordinal);

    public RouteHandlerBuilder Exiger(RouteHandlerBuilder route) =>
        route.WithMetadata(this).RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireRole(Profils).Build());

    public async Task<Refus.Motif?> Relire(NpgsqlConnection connexion, NpgsqlTransaction transaction,
        Identite identite, CancellationToken ct)
    {
        await using var commande = Sql(connexion, transaction, """
            WITH acces AS MATERIALIZED (
                SELECT p.profil, s.expiration FROM sessions s JOIN personnes p ON p.identifiant = s.personne
                WHERE s.empreinte = $1 AND s.personne = $2 AND p.client = $3 AND p.active FOR SHARE OF s, p
            )
            SELECT profil FROM acces WHERE expiration > clock_timestamp()
            """, identite.Empreinte, identite.Personne, identite.Client);
        var profil = await commande.ExecuteScalarAsync(ct) as string;
        return profil is null ? Refus.Identification : Accorde(profil) ? null : Refus.Interdit;
    }
}

internal sealed record PageMenu(string Titre, string Chemin, Droit[] Actions, Droit? Acces = null);

internal delegate IEnumerable<EntreeMenu> MenuDecrit(string agent, string client, string profil);
