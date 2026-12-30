using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using static Studio.BaseStudio;

namespace Studio;

internal static class Preparation
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Donnees(double DebutProcheMinutes, ExemplePersonne[] Personnes, ExempleCreneau[] Creneaux);
    private sealed record ExemplePersonne(string Identifiant, string Client, string Profil,
        [property: JsonPropertyName("mot_de_passe")] string MotDePasse);
    private sealed record ExempleCreneau(string Creneau, string Client, double Debut);

    public static async Task Migrer(NpgsqlDataSource source, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        await using var initialiser = Sql(connexion, transaction, """
            SELECT pg_advisory_xact_lock(304731996349065803);
            CREATE TABLE IF NOT EXISTS migrations_studio (version text PRIMARY KEY)
            """);
        await initialiser.ExecuteNonQueryAsync(ct);
        var assembly = typeof(Preparation).Assembly;
        foreach (var nom in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).Order(StringComparer.Ordinal))
        {
            await using var noter = Sql(connexion, transaction, """
                INSERT INTO migrations_studio VALUES ($1) ON CONFLICT DO NOTHING RETURNING version
                """, nom);
            if (await noter.ExecuteScalarAsync(ct) is null)
                continue;
            using var fichier = new StreamReader(assembly.GetManifestResourceStream(nom)!);
            await using var migration = Sql(connexion, transaction, await fichier.ReadToEndAsync(ct));
            await migration.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public static async Task<string> Preparer(NpgsqlDataSource source, string chemin, bool proche, CancellationToken ct)
    {
        await using var fichier = File.OpenRead(chemin);
        var donnees = await JsonSerializer.DeserializeAsync<Donnees>(fichier, Json, ct)
            ?? throw new InvalidDataException("Données du studio vides.");
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var transaction = await connexion.BeginTransactionAsync(ct);
        await using (var vider = Sql(connexion, transaction, """
            TRUNCATE traces, reservations, sessions, echecs_connexion, personnes, creneaux RESTART IDENTITY
            """))
            await vider.ExecuteNonQueryAsync(ct);
        var hasher = new PasswordHasher<string>();
        foreach (var personne in donnees.Personnes)
        {
            await using var ajouter = Sql(connexion, transaction, """
                INSERT INTO personnes (identifiant, client, profil, mot_de_passe_hash) VALUES ($1, $2, $3, $4)
                """, personne.Identifiant, personne.Client, personne.Profil,
                hasher.HashPassword(personne.Identifiant, personne.MotDePasse));
            await ajouter.ExecuteNonQueryAsync(ct);
        }
        var instant = await Heure(connexion, transaction, ct);
        var debuts = new Dictionary<string, DateTime>();
        foreach (var creneau in donnees.Creneaux)
        {
            var minutes = proche && creneau.Creneau is "nord-proche" or "sud-proche"
                ? donnees.DebutProcheMinutes : creneau.Debut;
            var debut = instant.AddMinutes(minutes);
            await using var ajouter = Sql(connexion, transaction, """
                INSERT INTO creneaux (client, creneau, debut) VALUES ($1, $2, $3)
                """, creneau.Client, creneau.Creneau, debut);
            await ajouter.ExecuteNonQueryAsync(ct);
            debuts[creneau.Creneau] = debut;
        }
        await transaction.CommitAsync(ct);
        return JsonSerializer.Serialize(new { instant, debuts }, Json);
    }

    public static async Task Profil(NpgsqlDataSource source, string personne, string profil, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var commande = Sql(connexion, null, "UPDATE personnes SET profil = $2 WHERE identifiant = $1", personne, profil);
        if (await commande.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("Personne inconnue.");
    }
}
