using System.Text.Json;
using Npgsql;
using static Atelier.Postgres;

namespace Atelier;

internal static class DonneesStudio
{
    private sealed record Donnees(double DebutProcheMinutes, Compte[] Personnes, ExempleCreneau[] Creneaux);
    private sealed record ExempleCreneau(string Creneau, string Client, double Debut);

    public static async Task<object> Preparer(NpgsqlDataSource source, string[] options, CancellationToken ct)
    {
        if (options is not ([] or ["--proche"]))
            throw new ArgumentException("Usage : banc preparer [--proche]");
        await using var fichier = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "donnees.json"));
        var donnees = await JsonSerializer.DeserializeAsync<Donnees>(fichier, JsonSerializerOptions.Web, ct)
            ?? throw new InvalidDataException("Données du studio vides.");
        return await Preparation.Reinitialiser(source, donnees.Personnes, "traces, reservations, creneaux",
            async (connexion, transaction) =>
            {
                await using var horloge = Sql(connexion, transaction, "SELECT clock_timestamp()");
                var instant = (DateTime)(await horloge.ExecuteScalarAsync(ct))!;
                var debuts = new Dictionary<string, DateTime>();
                foreach (var creneau in donnees.Creneaux)
                {
                    var minutes = options is ["--proche"] && creneau.Creneau is "nord-proche" or "sud-proche"
                        ? donnees.DebutProcheMinutes : creneau.Debut;
                    var debut = instant.AddMinutes(minutes);
                    await using var ajouter = Sql(connexion, transaction,
                        "INSERT INTO creneaux (client, creneau, debut) VALUES ($1, $2, $3)", creneau.Client, creneau.Creneau, debut);
                    await ajouter.ExecuteNonQueryAsync(ct);
                    debuts[creneau.Creneau] = debut;
                }
                return new { instant, debuts };
            }, ct);
    }
}
