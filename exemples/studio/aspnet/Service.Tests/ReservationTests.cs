using Microsoft.VisualStudio.TestTools.UnitTesting;
using Npgsql;
using static Atelier.Operations;
using static Atelier.Postgres;

namespace Atelier.Tests;

[TestClass]
public sealed class ReservationTests
{
    private static readonly Identite Nora = new("nora", "nord", "membre", [1]);
    private static readonly Identite Noe = new("noe", "nord", "membre", [2]);
    private const string Creneau = "nord-proche";

    [TestMethod]
    public void T02_UnDebutEgalALaComparaisonEstFerme()
    {
        var instant = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        Assert.AreEqual(Studio.Commence, Evaluer(instant, instant, null, Nora.Personne));
        Assert.AreEqual(Studio.Commence, Evaluer(instant, instant, Noe.Personne, Nora.Personne));
        Assert.IsNull(Evaluer(instant, instant, Nora.Personne, Nora.Personne));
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
            var studio = new Operations(source);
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
            CollectionAssert.AreEquivalent(new[] { null, memePersonne ? null : Studio.Occupe }, issues);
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
            var studio = new Operations(source);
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
            Assert.IsNull(await studio.Reserver(Noe, Creneau, ct));
            Assert.AreEqual("1/1", await Ecritures(source, ct));
        }, ct);
    }

    [TestMethod]
    public async Task RetirerLeDroitPendantLAttenteInterditLaReservation()
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = delai.Token;
        await AvecBase(async source =>
        {
            var studio = new Operations(source);
            await using var controle = await source.OpenConnectionAsync(ct);
            await using var transaction = await controle.BeginTransactionAsync(ct);
            await using var verrou = Sql(controle, transaction, "LOCK TABLE reservations IN SHARE MODE");
            await verrou.ExecuteNonQueryAsync(ct);
            var appel = studio.Reserver(Nora, Creneau, ct);
            try
            {
                await AttendreVerrou(source, controle.ProcessID, 1, ct);
                await Preparation.Profil(source, Nora.Personne, "lecteur", ct);
            }
            finally
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            Assert.AreEqual(Refus.Interdit, await appel);
            Assert.AreEqual("0/0", await Ecritures(source, ct));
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

    private static Task AvecBase(Func<NpgsqlDataSource, Task> essai, CancellationToken ct) =>
        BaseEssai.AvecSchema(async source =>
        {
            await DonneesStudio.Preparer(source, [], ct);
            await using var sessions = source.CreateCommand("""
                INSERT INTO sessions (empreinte, personne, expiration)
                VALUES ('\x01', 'nora', now() + interval '1 hour'), ('\x02', 'noe', now() + interval '1 hour')
                """);
            await sessions.ExecuteNonQueryAsync(ct);
            await essai(source);
        }, ct);
}
