using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal sealed record Identite(string Personne, string Client, string Profil, byte[] Empreinte)
{
    public long Debut { get; init; }
    public TimeSpan DureeRestante { get; init; }
}
internal sealed record Connexion(Session? Session, int? RetryAfter = null);

internal sealed class Sessions(NpgsqlDataSource source, PasswordHasher<string> motsDePasse, PageMenu[] menu, MenuDecrit? menuDecrit = null)
{
    private const int LimiteEchecs = 5;
    private const int FenetreSecondes = 60;
    private readonly string _hashInconnu = motsDePasse.HashPassword("", Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    // Vérifier un mot de passe prend du temps, exprès. Aucune connexion à la base n'est
    // tenue pendant ce calcul : la limite est lue avant, puis relue avant d'écrire.
    public async Task<Connexion> Entrer(Entree entree, int sessionSecondes, CancellationToken ct, string agent = "")
    {
        var cle = Empreinte(entree.Identifiant);
        string hash;
        bool existe;
        await using (var lecture = await source.OpenConnectionAsync(ct))
        {
            if (await Attente(lecture, null, cle, ct) is { } attente)
                return new(null, attente);
            await using var commande = Sql(lecture, null,
                "SELECT mot_de_passe_hash FROM personnes WHERE identifiant = $1 AND active", entree.Identifiant);
            await using var lecteur = await commande.ExecuteReaderAsync(ct);
            existe = await lecteur.ReadAsync(ct);
            hash = existe ? lecteur.GetString(0) : _hashInconnu;
        }

        var accepte = motsDePasse.VerifyHashedPassword(entree.Identifiant, hash, entree.MotDePasse)
            != PasswordVerificationResult.Failed && existe;

        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        await using (var verrou = Sql(connexion, transaction,
            "SELECT pg_advisory_xact_lock(hashtextextended($1, 0))", entree.Identifiant))
            await verrou.ExecuteNonQueryAsync(ct);
        if (await Attente(connexion, transaction, cle, ct) is { } delai)
            return new(null, delai);
        await using var relire = Sql(connexion, transaction, """
            SELECT profil, client FROM personnes WHERE identifiant = $1 AND mot_de_passe_hash = $2 AND active FOR SHARE
            """, entree.Identifiant, hash);
        string? profil = null;
        var client = "";
        if (accepte)
        {
            await using var lecteur = await relire.ExecuteReaderAsync(ct);
            if (await lecteur.ReadAsync(ct))
                (profil, client) = (lecteur.GetString(0), lecteur.GetString(1));
        }
        if (profil is null)
        {
            await using var echec = Sql(connexion, transaction, """
                INSERT INTO echecs_connexion (empreinte, instants) VALUES ($1, ARRAY[clock_timestamp()])
                ON CONFLICT (empreinte) DO UPDATE SET instants = ARRAY(
                    SELECT i FROM unnest(echecs_connexion.instants) AS i
                    WHERE i > clock_timestamp() - make_interval(secs => $2) ORDER BY i) || clock_timestamp()
                """, cle, (double)FenetreSecondes);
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
        var projection = Projeter(entree.Identifiant, profil, client, agent);
        return new(new(jeton, projection.Personne, projection.Menu, projection.Chemins));
    }

    public Projection Projeter(string personne, string profil, string client = "", string agent = "")
    {
        var pages = menu.Where(page => page.Acces?.Accorde(profil) != false)
            .Select(page => new EntreeMenu(page.Titre, page.Chemin,
                page.Actions.Where(droit => droit.Accorde(profil)).Select(droit => droit.Action).ToArray()))
            .Concat(menuDecrit?.Invoke(agent, client, profil) ?? []).ToArray();
        return new(new(personne), pages, pages.Select(page => page.Chemin).ToArray());
    }

    // Secondes à attendre après cinq échecs dans la dernière minute, sinon rien.
    private static async Task<int?> Attente(NpgsqlConnection connexion, NpgsqlTransaction? transaction, byte[] cle, CancellationToken ct)
    {
        await using var commande = Sql(connexion, transaction, """
            SELECT ceil(extract(epoch FROM min(i) + make_interval(secs => $2) - clock_timestamp()))::integer
            FROM echecs_connexion, unnest(instants) AS i
            WHERE empreinte = $1 AND i > clock_timestamp() - make_interval(secs => $2)
            HAVING count(*) >= $3
            """, cle, (double)FenetreSecondes, LimiteEchecs);
        return await commande.ExecuteScalarAsync(ct) is int secondes ? Math.Max(1, secondes) : null;
    }

    public Task<Identite?> Identifier(string jeton, CancellationToken ct) => Identifier(Empreinte(jeton), ct);

    public async Task<Identite?> Identifier(byte[] empreinte, CancellationToken ct)
    {
        var debut = System.Diagnostics.Stopwatch.GetTimestamp();
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, """
            SELECT p.identifiant, p.client, p.profil,
                   least(extract(epoch FROM s.expiration - clock_timestamp())::double precision, 300)
            FROM sessions s JOIN personnes p ON p.identifiant = s.personne
            WHERE s.empreinte = $1 AND s.expiration > clock_timestamp() AND p.active
            """, empreinte);
        await using var lecteur = await commande.ExecuteReaderAsync(ct);
        return await lecteur.ReadAsync(ct)
            ? new(lecteur.GetString(0), lecteur.GetString(1), lecteur.GetString(2), empreinte)
            {
                Debut = debut,
                DureeRestante = TimeSpan.FromSeconds(Math.Max(0, lecteur.GetDouble(3)))
            } : null;
    }

    public async Task Sortir(Identite identite, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, "DELETE FROM sessions WHERE empreinte = $1", identite.Empreinte);
        await commande.ExecuteNonQueryAsync(ct);
    }

    private static byte[] Empreinte(string jeton) => SHA256.HashData(Encoding.UTF8.GetBytes(jeton));
}
