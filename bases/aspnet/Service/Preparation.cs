using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal sealed record Compte(string Identifiant, string Client, string Profil,
    [property: JsonPropertyName("mot_de_passe")] string MotDePasse);

internal static class Preparation
{
    public static async Task Migrer(NpgsqlDataSource source, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        await using var initialiser = Sql(connexion, transaction, """
            SELECT pg_advisory_xact_lock(304731996349065803);
            CREATE TABLE IF NOT EXISTS migrations_service (version text PRIMARY KEY)
            """);
        await initialiser.ExecuteNonQueryAsync(ct);
        var assembly = typeof(Preparation).Assembly;
        foreach (var nom in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order(StringComparer.Ordinal))
        {
            await using var noter = Sql(connexion, transaction, """
                INSERT INTO migrations_service VALUES ($1) ON CONFLICT DO NOTHING RETURNING version
                """, nom);
            if (await noter.ExecuteScalarAsync(ct) is null)
                continue;
            using var fichier = new StreamReader(assembly.GetManifestResourceStream(nom)!);
            await using var migration = Sql(connexion, transaction, await fichier.ReadToEndAsync(ct));
            await migration.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    private sealed record Donnees(Compte[] Personnes);

    public static async Task<object> Exemple(NpgsqlDataSource source, string[] options, CancellationToken ct)
    {
        if (options.Length != 0)
            throw new ArgumentException("La préparation de base ne prend aucun argument.");
        await using var fichier = File.OpenRead("attentes/donnees.json");
        var donnees = await JsonSerializer.DeserializeAsync<Donnees>(fichier, JsonSerializerOptions.Web, ct)
            ?? throw new InvalidOperationException("Données d’essai absentes.");
        return await Reinitialiser(source, donnees.Personnes, "",
            (_, _) => Task.FromResult<object>(new { instant = DateTime.UtcNow }), ct);
    }

    // La liste des tables supplémentaires est du SQL statique, fourni par le métier.
    public static async Task<object> Reinitialiser(NpgsqlDataSource source, Compte[] comptes, string tables,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<object>> charger, CancellationToken ct)
    {
        var hasher = new PasswordHasher<string>();
        var personnes = comptes.Select(compte => (Compte: compte, Hash: hasher.HashPassword(compte.Identifiant, compte.MotDePasse))).ToArray();
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        var supplement = tables.Length == 0 ? "" : ", " + tables;
        await using (var vider = Sql(connexion, transaction,
            $"TRUNCATE personnes, sessions, echecs_connexion{supplement} RESTART IDENTITY"))
            await vider.ExecuteNonQueryAsync(ct);
        foreach (var (compte, hash) in personnes)
        {
            await using var ajouter = Sql(connexion, transaction, """
                INSERT INTO personnes (identifiant, client, profil, mot_de_passe_hash) VALUES ($1, $2, $3, $4)
                """, compte.Identifiant, compte.Client, compte.Profil, hash);
            await ajouter.ExecuteNonQueryAsync(ct);
        }
        var resultat = await charger(connexion, transaction);
        await transaction.CommitAsync(ct);
        return resultat;
    }

    public static async Task Profil(NpgsqlDataSource source, string personne, string profil, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, "UPDATE personnes SET profil = $2 WHERE identifiant = $1", personne, profil);
        if (await commande.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("Personne inconnue.");
    }
}
