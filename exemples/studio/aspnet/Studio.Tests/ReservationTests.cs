using Microsoft.AspNetCore.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Npgsql;
using static Studio.BaseStudio;

[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]

namespace Studio.Tests;

[TestClass]
public sealed class ReservationTests
{
    private static readonly Identite Nora = new("nora", "nord", "membre", []);
    private static readonly Identite Noe = new("noe", "nord", "membre", []);
    private const string Creneau = "nord-proche";

    [TestMethod]
    public void T02_UnDebutEgalALaComparaisonEstFerme()
    {
        var instant = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.AreEqual(IssueReservation.Commence, Evaluer(instant, instant, null, Nora.Personne));
        Assert.AreEqual(IssueReservation.Commence, Evaluer(instant, instant, Noe.Personne, Nora.Personne));
        Assert.AreEqual(IssueReservation.Confirmee, Evaluer(instant, instant, Nora.Personne, Nora.Personne));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DeuxConnexionsAttenduesNeCreentQuUneReservation(bool memePersonne)
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = delai.Token;
        await AvecBase(async source =>
        {
            var studio = new BaseStudio(source, new PasswordHasher<string>());
            await using var controle = await source.OpenConnectionAsync(ct);
            await using var transaction = await controle.BeginTransactionAsync(ct);
            await using var verrou = Sql(controle, transaction, "LOCK TABLE reservations IN SHARE MODE");
            await verrou.ExecuteNonQueryAsync(ct);
            var appels = new[] { studio.Reserver(Nora, Creneau, ct), studio.Reserver(memePersonne ? Nora : Noe, Creneau, ct) };
            try
            {
                await AttendreVerrou(source, controle.ProcessID, 2, ct);
                Assert.AreEqual("0/0", await Ecritures(source, ct));
            }
            finally
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            var issues = await Task.WhenAll(appels);
            CollectionAssert.AreEquivalent(new[]
            {
                IssueReservation.Confirmee, memePersonne ? IssueReservation.Confirmee : IssueReservation.Occupe
            }, issues);
            Assert.AreEqual("1/1", await Ecritures(source, ct));
        }, ct);
    }

    [TestMethod]
    public async Task AnnulerPendantLaTraceAnnuleAussiLaReservation()
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = delai.Token;
        await AvecBase(async source =>
        {
            var studio = new BaseStudio(source, new PasswordHasher<string>());
            await using var controle = await source.OpenConnectionAsync(ct);
            await using var transaction = await controle.BeginTransactionAsync(ct);
            await using var verrou = Sql(controle, transaction, "LOCK TABLE traces IN SHARE MODE");
            await verrou.ExecuteNonQueryAsync(ct);
            using var abandon = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var appel = studio.Reserver(Nora, Creneau, abandon.Token);
            try
            {
                await AttendreVerrou(source, controle.ProcessID, 1, ct);
                await abandon.CancelAsync();
                await Assert.ThrowsAsync<OperationCanceledException>(async () => await appel);
                Assert.AreEqual("0/0", await Ecritures(source, ct));
            }
            finally
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            Assert.AreEqual(IssueReservation.Confirmee, await studio.Reserver(Noe, Creneau, ct));
            Assert.AreEqual("1/1", await Ecritures(source, ct));
        }, ct);
    }

    private static async Task AttendreVerrou(NpgsqlDataSource source, int pid, int nombre, CancellationToken ct)
    {
        await using var connexion = await source.OpenConnectionAsync(ct);
        await using var lecteurs = Sql(connexion, null, """
            SELECT count(*) FROM pg_stat_activity
            WHERE wait_event_type = 'Lock' AND $1 = ANY(pg_blocking_pids(pid))
            """, pid);
        while ((long)(await lecteurs.ExecuteScalarAsync(ct))! != nombre)
            await Task.Delay(30, ct);
    }

    private static async Task<string> Ecritures(NpgsqlDataSource source, CancellationToken ct)
    {
        await using var requete = source.CreateCommand("SELECT (SELECT count(*) FROM reservations) || '/' || (SELECT count(*) FROM traces)");
        return (string)(await requete.ExecuteScalarAsync(ct))!;
    }

    private static async Task AvecBase(Func<NpgsqlDataSource, Task> essai, CancellationToken ct)
    {
        await using var standard = CreerSource();
        var schema = $"essai_{Guid.NewGuid():N}";
        var configuration = new NpgsqlConnectionStringBuilder(standard.ConnectionString) { SearchPath = schema };
        await using (var creation = standard.CreateCommand($"CREATE SCHEMA {schema}"))
            await creation.ExecuteNonQueryAsync(ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(configuration.ConnectionString);
            await Preparation.Migrer(source, ct);
            await Preparation.Preparer(source, Path.Combine(AppContext.BaseDirectory, "donnees.json"), false, ct);
            await essai(source);
        }
        finally
        {
            await using var suppression = standard.CreateCommand($"DROP SCHEMA {schema} CASCADE");
            await suppression.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }
}
