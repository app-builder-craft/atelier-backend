using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Atelier.Postgres;

namespace Atelier.Tests;

[TestClass]
public sealed class RegressionsSessionsTests
{
    [TestMethod]
    public async Task UnMotDePasseRemplacePendantLaConnexionNeCreePasDeSession()
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = delai.Token;
        await BaseEssai.AvecSchema(async source =>
        {
            var hasher = new PasswordHasher<string>();
            await using var ajouter = source.CreateCommand("""
                INSERT INTO personnes (identifiant, client, profil, mot_de_passe_hash) VALUES ('alice', 'test', 'lecteur', $1)
                """);
            ajouter.Parameters.Add(new() { Value = hasher.HashPassword("alice", "avant") });
            await ajouter.ExecuteNonQueryAsync(ct);
            await using var controle = await source.OpenConnectionAsync(ct);
            await using var transaction = await controle.BeginTransactionAsync(ct);
            await using var verrou = Sql(controle, transaction,
                "SELECT pg_advisory_xact_lock(hashtextextended('alice', 0))");
            await verrou.ExecuteNonQueryAsync(ct);

            var appel = new Sessions(source, hasher, []).Entrer(new("alice", "avant"), 3600, ct);
            await using var attente = source.CreateCommand("SELECT count(*) FROM pg_stat_activity WHERE $1 = ANY(pg_blocking_pids(pid))");
            attente.Parameters.Add(new() { Value = controle.ProcessID });
            while ((long)(await attente.ExecuteScalarAsync(ct))! != 1)
                await Task.Delay(25, ct);

            await using var remplacer = Sql(controle, transaction,
                "UPDATE personnes SET mot_de_passe_hash = $1 WHERE identifiant = 'alice'", hasher.HashPassword("alice", "apres"));
            await remplacer.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);

            Assert.IsNull((await appel).Session);
            await using var compte = source.CreateCommand("SELECT count(*) FROM sessions");
            Assert.AreEqual(0L, await compte.ExecuteScalarAsync(ct));
        }, ct);
    }

    [TestMethod]
    public async Task UnIdentifiantLongCompteDansLaLimiteDEchecs()
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = delai.Token;
        await BaseEssai.AvecSchema(async source =>
        {
            var identifiant = new string(new Random(42).GetItems("abcdefghijklmnopqrstuvwxyz0123456789".ToCharArray(), 5000));
            var sessions = new Sessions(source, new(), []);
            for (var i = 0; i < 5; i++)
                Assert.AreEqual(new Connexion(null), await sessions.Entrer(new(identifiant, "essai"), 3600, ct));
            var limite = await sessions.Entrer(new(identifiant, "essai"), 3600, ct);
            Assert.IsNull(limite.Session);
            Assert.IsTrue(limite.RetryAfter > 0);
            await using var compte = source.CreateCommand("SELECT cardinality(instants) FROM echecs_connexion");
            Assert.AreEqual(5, await compte.ExecuteScalarAsync(ct));
        }, ct);
    }

    [TestMethod]
    [DataRow("""{"donnees":[{"nom":"a\u0000b"}]}""", false)]
    [DataRow("""{"donnees":[{"a\u0000b":"c"}]}""", false)]
    [DataRow("""{"donnees":[{"nom":"a\\u0000b"}]}""", true)]
    public async Task LeCorpsRefuseLeNulMaisAccepteLAntislashLitteral(string json, bool valide)
    {
        var contexte = new DefaultHttpContext();
        contexte.Features.Set<IHttpRequestBodyDetectionFeature>(new CorpsPresent());
        contexte.Request.ContentType = "application/json";
        using var corps = new MemoryStream(Encoding.UTF8.GetBytes(json));
        contexte.Request.Body = corps;
        var (valeur, refus) = await Corps.Lire<Charge>(contexte.Request, CancellationToken.None);
        Assert.AreEqual(valide, valeur is not null);
        Assert.AreEqual(valide ? null : Refus.Invalide, refus);
    }

    private sealed class CorpsPresent : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private sealed record Charge(JsonElement Donnees);
}
