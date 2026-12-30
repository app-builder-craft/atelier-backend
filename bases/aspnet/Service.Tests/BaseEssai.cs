using Npgsql;

namespace Atelier.Tests;

internal static class BaseEssai
{
    internal static async Task AvecSchema(Func<NpgsqlDataSource, Task> essai, CancellationToken ct)
    {
        await using var standard = Postgres.CreerSource();
        var schema = $"essai_{Guid.NewGuid():N}";
        var configuration = new NpgsqlConnectionStringBuilder(standard.ConnectionString) { SearchPath = schema };
        await using (var creation = standard.CreateCommand($"CREATE SCHEMA {schema}"))
            await creation.ExecuteNonQueryAsync(ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(configuration.ConnectionString);
            await Preparation.Migrer(source, ct);
            await essai(source);
        }
        finally
        {
            await using var suppression = standard.CreateCommand($"DROP SCHEMA {schema} CASCADE");
            await suppression.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
