using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Studio;

internal sealed record Identite(string Personne, string Client, string Profil, byte[] Empreinte)
{
    public const string Droit = "/studio#reserver";
    public const string Revendication = "droit";
    public static bool PeutReserver(string profil) => profil == "membre";
}

internal enum IssueReservation { Confirmee, Introuvable, Commence, Occupe }
internal sealed record Connexion(Session? Session, int? RetryAfter = null);

internal sealed class BaseStudio(NpgsqlDataSource source, PasswordHasher<string> motsDePasse)
{
    private const int LimiteEchecs = 5;
    private const int FenetreSecondes = 60;
    private readonly string _hashInconnu = motsDePasse.HashPassword("", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public static NpgsqlDataSource CreerSource() => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = Environment.GetEnvironmentVariable("PGHOST") ?? "localhost",
        Port = int.Parse(Environment.GetEnvironmentVariable("PGPORT") ?? "5432"),
        Username = Environment.GetEnvironmentVariable("PGUSER") ?? "studio",
        Database = Environment.GetEnvironmentVariable("PGDATABASE") ?? "studio",
        ApplicationName = "studio-aspnet",
        Timeout = 5,
        CommandTimeout = 15
    }.ConnectionString);

    // Vérifier un mot de passe prend du temps, exprès. Aucune connexion à la base n'est
    // tenue pendant ce calcul : la limite est lue avant, puis relue avant d'écrire.
    public async Task<Connexion> Entrer(Entree entree, int sessionSecondes, CancellationToken ct)
    {
        string profil, hash;
        bool existe;
        await using (var lecture = await source.OpenConnectionAsync(ct))
        {
            if (await Attente(lecture, null, entree.Identifiant, ct) is { } attente)
                return new(null, attente);
            await using var commande = Sql(lecture, null,
                "SELECT profil, mot_de_passe_hash FROM personnes WHERE identifiant = $1", entree.Identifiant);
            await using var lecteur = await commande.ExecuteReaderAsync(ct);
            existe = await lecteur.ReadAsync(ct);
            profil = existe ? lecteur.GetString(0) : "";
            hash = existe ? lecteur.GetString(1) : _hashInconnu;
        }

        var accepte = motsDePasse.VerifyHashedPassword(entree.Identifiant, hash, entree.MotDePasse)
            != PasswordVerificationResult.Failed && existe;

        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        await using (var verrou = Sql(connexion, transaction,
            "SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", entree.Identifiant))
            await verrou.ExecuteNonQueryAsync(ct);
        if (await Attente(connexion, transaction, entree.Identifiant, ct) is { } delai)
            return new(null, delai);
        if (!accepte)
        {
            await using var echec = Sql(connexion, transaction, """
                INSERT INTO echecs_connexion (identifiant, instants) VALUES ($1, ARRAY[clock_timestamp()])
                ON CONFLICT (identifiant) DO UPDATE SET instants = ARRAY(
                    SELECT i FROM unnest(echecs_connexion.instants) AS i
                    WHERE i > clock_timestamp() - make_interval(secs => $2) ORDER BY i) || clock_timestamp()
                """, entree.Identifiant, (double)FenetreSecondes);
            await echec.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return new(null);
        }

        var jeton = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var creation = Sql(connexion, transaction, """
            INSERT INTO sessions (empreinte, personne, expiration)
            VALUES ($1, $2, clock_timestamp() + make_interval(secs => $3))
            """, Empreinte(jeton), entree.Identifiant, (double)sessionSecondes);
        await creation.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        string[] actions = Identite.PeutReserver(profil) ? ["reserver"] : [];
        return new(new(jeton, new(entree.Identifiant), [new("Studio", "/studio", actions)], ["/studio"]));
    }

    // Secondes à attendre après cinq échecs dans la dernière minute, sinon rien.
    private static async Task<int?> Attente(NpgsqlConnection connexion, NpgsqlTransaction? transaction, string identifiant, CancellationToken ct)
    {
        await using var commande = Sql(connexion, transaction, """
            SELECT ceil(extract(epoch FROM min(i) + make_interval(secs => $2) - clock_timestamp()))::integer
            FROM echecs_connexion, unnest(instants) AS i
            WHERE identifiant = $1 AND i > clock_timestamp() - make_interval(secs => $2)
            HAVING count(*) >= $3
            """, identifiant, (double)FenetreSecondes, LimiteEchecs);
        return await commande.ExecuteScalarAsync(ct) is int secondes ? Math.Max(1, secondes) : null;
    }

    public async Task<Identite?> Identifier(string jeton, CancellationToken ct)
    {
        var empreinte = Empreinte(jeton);
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, """
            SELECT p.identifiant, p.client, p.profil
            FROM sessions s JOIN personnes p ON p.identifiant = s.personne
            WHERE s.empreinte = $1 AND s.expiration > clock_timestamp()
            """, empreinte);
        await using var lecteur = await commande.ExecuteReaderAsync(ct);
        return await lecteur.ReadAsync(ct)
            ? new(lecteur.GetString(0), lecteur.GetString(1), lecteur.GetString(2), empreinte) : null;
    }

    public async Task Sortir(Identite identite, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, "DELETE FROM sessions WHERE empreinte = $1", identite.Empreinte);
        await commande.ExecuteNonQueryAsync(ct);
    }

    public async Task<Creneau[]> Lister(Identite identite, CancellationToken ct)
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
        if (await verrouCreneau.ExecuteScalarAsync(ct) is not DateTime debut)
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

    internal static NpgsqlCommand Sql(NpgsqlConnection connexion, NpgsqlTransaction? transaction, string sql, params object[] valeurs)
    {
        var commande = new NpgsqlCommand(sql, connexion, transaction);
        foreach (var valeur in valeurs)
            commande.Parameters.Add(new NpgsqlParameter { Value = valeur });
        return commande;
    }

    internal static async Task<DateTime> Heure(NpgsqlConnection connexion, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var commande = Sql(connexion, transaction, "SELECT clock_timestamp()");
        return (DateTime)(await commande.ExecuteScalarAsync(ct))!;
    }

    private static byte[] Empreinte(string jeton) => SHA256.HashData(Encoding.UTF8.GetBytes(jeton));
}
