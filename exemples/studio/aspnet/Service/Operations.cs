using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal sealed class Operations(NpgsqlDataSource source)
{
    public static async Task<Ok<Creneau[]>> Lire(HttpContext contexte, NpgsqlDataSource source, CancellationToken ct) =>
        TypedResults.Ok(await new Operations(source).Lister(contexte.Features.Get<Identite>()!, ct));

    public static async Task<Results<Ok<Reservation>, ProblemHttpResult>> Ajouter(HttpContext contexte,
        NpgsqlDataSource source, CancellationToken ct)
    {
        var (demande, refus) = await Corps.Lire<Demande>(contexte.Request, ct);
        if (demande is null)
            return Refus.Resultat(refus!);

        return await new Operations(source).Reserver(contexte.Features.Get<Identite>()!, demande.Creneau, ct) is { } motif
            ? Refus.Resultat(motif)
            : TypedResults.Ok(new Reservation(demande.Creneau, EtatReservation.Moi));
    }

    private async Task<Creneau[]> Lister(Identite identite, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, """
            SELECT c.creneau, c.debut, r.personne
            FROM creneaux c LEFT JOIN reservations r USING (client, creneau)
            WHERE c.client = $1 AND c.debut > statement_timestamp()
            ORDER BY c.debut, c.creneau
            """, identite.Client);
        await using var lecteur = await commande.ExecuteReaderAsync(ct);
        var liste = new List<Creneau>();
        while (await lecteur.ReadAsync(ct))
        {
            var etat = lecteur.IsDBNull(2) ? EtatCreneau.Libre
                : lecteur.GetString(2) == identite.Personne ? EtatCreneau.Moi : EtatCreneau.Autre;
            liste.Add(new(lecteur.GetString(0), lecteur.GetDateTime(1), etat));
        }
        return [.. liste];
    }

    // Rend le refus, ou rien quand la réservation est confirmée.
    public async Task<Refus.Motif?> Reserver(Identite identite, string creneau, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        // Prendre dès maintenant le verrou de table que l'insertion demanderait.
        await using (var verrouTable = Sql(connexion, transaction, "LOCK TABLE reservations IN ROW EXCLUSIVE MODE"))
            await verrouTable.ExecuteNonQueryAsync(ct);
        await using var verrouCreneau = Sql(connexion, transaction, """
            SELECT debut FROM creneaux WHERE client = $1 AND creneau = $2 FOR UPDATE
            """, identite.Client, creneau);
        var cible = await verrouCreneau.ExecuteScalarAsync(ct);
        if (await Studio.Reserver.Relire(connexion, transaction, identite, ct) is { } acces)
            return acces;
        if (cible is not DateTime debut)
            return Studio.Introuvable;

        await using var lecture = Sql(connexion, transaction, """
            SELECT personne FROM reservations WHERE client = $1 AND creneau = $2
            """, identite.Client, creneau);
        var titulaire = await lecture.ExecuteScalarAsync(ct) as string;
        await using var horloge = Sql(connexion, transaction, "SELECT clock_timestamp()");
        var maintenant = (DateTime)(await horloge.ExecuteScalarAsync(ct))!;
        var refus = Evaluer(debut, maintenant, titulaire, identite.Personne);
        if (refus is not null || titulaire is not null)
            return refus;

        await using var ajout = Sql(connexion, transaction, """
            INSERT INTO reservations (client, creneau, personne, date) VALUES ($1, $2, $3, $4)
            RETURNING id
            """, identite.Client, creneau, identite.Personne, maintenant);
        var id = (long)(await ajout.ExecuteScalarAsync(ct))!;
        await using var trace = Sql(connexion, transaction, """
            INSERT INTO traces (reservation, client, creneau, personne, date) VALUES ($1, $2, $3, $4, $5)
            """, id, identite.Client, creneau, identite.Personne, maintenant);
        await trace.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return null;
    }

    internal static Refus.Motif? Evaluer(DateTime debut, DateTime maintenant, string? titulaire, string personne)
    {
        if (titulaire == personne)
            return null;
        if (debut <= maintenant)
            return Studio.Commence;
        return titulaire is null ? null : Studio.Occupe;
    }
}
