using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal enum IssueReservation { Confirmee, Interdit, Introuvable, Commence, Occupe }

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
        if (demande.Creneau.Contains('\0'))
            return Refus.Resultat(Refus.Invalide);

        return await new Operations(source).Reserver(contexte.Features.Get<Identite>()!, demande.Creneau, ct) switch
        {
            IssueReservation.Confirmee => TypedResults.Ok(new Reservation(demande.Creneau, EtatReservation.Moi)),
            IssueReservation.Interdit => Refus.Resultat(Refus.Interdit),
            IssueReservation.Introuvable => Refus.Resultat(Studio.Introuvable),
            IssueReservation.Commence => Refus.Resultat(Studio.Commence),
            _ => Refus.Resultat(Studio.Occupe)
        };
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

    public async Task<IssueReservation> Reserver(Identite identite, string creneau, CancellationToken ct)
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
        await using var droit = Sql(connexion, transaction, """
            SELECT profil FROM personnes WHERE identifiant = $1 AND client = $2 FOR SHARE
            """, identite.Personne, identite.Client);
        if (!Studio.Reserver.Accorde(await droit.ExecuteScalarAsync(ct) as string))
            return IssueReservation.Interdit;
        if (cible is not DateTime debut)
            return IssueReservation.Introuvable;

        await using var lecture = Sql(connexion, transaction, """
            SELECT personne FROM reservations WHERE client = $1 AND creneau = $2
            """, identite.Client, creneau);
        var titulaire = await lecture.ExecuteScalarAsync(ct) as string;
        var maintenant = await Heure(connexion, transaction, ct);
        var issue = Evaluer(debut, maintenant, titulaire, identite.Personne);
        if (issue is not IssueReservation.Confirmee || titulaire is not null)
            return issue;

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
        return IssueReservation.Confirmee;
    }

    internal static IssueReservation Evaluer(DateTime debut, DateTime maintenant, string? titulaire, string personne)
    {
        if (titulaire == personne)
            return IssueReservation.Confirmee;
        if (debut <= maintenant)
            return IssueReservation.Commence;
        return titulaire is null ? IssueReservation.Confirmee : IssueReservation.Occupe;
    }
}
