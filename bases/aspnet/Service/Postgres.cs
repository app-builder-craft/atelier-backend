using Npgsql;

namespace Atelier;

internal static class Postgres
{
    public static NpgsqlDataSource CreerSource() => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = Environment.GetEnvironmentVariable("PGHOST") ?? "localhost",
        Port = int.Parse(Environment.GetEnvironmentVariable("PGPORT") ?? "5432"),
        Username = Environment.GetEnvironmentVariable("PGUSER") ?? "postgres",
        Database = Environment.GetEnvironmentVariable("PGDATABASE") ?? "postgres",
        ApplicationName = "service-aspnet",
        Timeout = 5,
        CommandTimeout = 15
    }.ConnectionString);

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
}
