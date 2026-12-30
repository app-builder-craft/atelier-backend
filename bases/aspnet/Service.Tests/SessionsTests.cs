using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]

namespace Atelier.Tests;

[TestClass]
public sealed class SessionsTests
{
    [TestMethod]
    public async Task GarderLesOperationsFermeesEtRelireLeProfilMalgreLeMemeJeton()
    {
        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = delai.Token;
        await BaseEssai.AvecSchema(async source =>
        {
            var hash = new PasswordHasher<string>().HashPassword("demo", "EXEMPLE-demo");
            await using (var compte = source.CreateCommand("""
                INSERT INTO personnes (identifiant, client, profil, mot_de_passe_hash) VALUES ('demo', 'exemple', 'lecteur', $1)
                """))
            {
                compte.Parameters.Add(new() { Value = hash });
                await compte.ExecuteNonQueryAsync(ct);
            }
            var droit = new Droit("agir", "responsable");
            await using var app = Hote.Construire(["--SERVICE_PORT", "0"], new("Essai", "https://essai.example", "urn:essai"),
                routes =>
                {
                    routes.MapGet("/sans-declaration", () => Results.NoContent());
                    droit.Exiger(routes.MapPost("/action", (HttpContext _) => Results.NoContent()));
                }, [new("Accueil", "/accueil", [droit])], source);
            await app.StartAsync(ct);
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            using var anonyme = await http.GetAsync("/sans-declaration", ct);
            Assert.AreEqual(HttpStatusCode.Unauthorized, anonyme.StatusCode);

            using var entree = await http.PostAsJsonAsync("/sessions", new { identifiant = "demo", mot_de_passe = "EXEMPLE-demo" }, ct);
            Assert.AreEqual(HttpStatusCode.OK, entree.StatusCode);
            var session = await entree.Content.ReadFromJsonAsync<Session>(ct);
            Assert.IsNotNull(session);
            Assert.IsEmpty(session.Menu.Single().Actions);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Jeton);

            using var identifie = await http.GetAsync("/sans-declaration", ct);
            Assert.AreEqual(HttpStatusCode.NoContent, identifie.StatusCode);
            using var interdit = await http.PostAsync("/action", null, ct);
            Assert.AreEqual(HttpStatusCode.Forbidden, interdit.StatusCode);
            await Preparation.Profil(source, "demo", "responsable", ct);
            using var permis = await http.PostAsync("/action", null, ct);
            Assert.AreEqual(HttpStatusCode.NoContent, permis.StatusCode);

            using var sortie = await http.DeleteAsync("/sessions", ct);
            Assert.AreEqual(HttpStatusCode.NoContent, sortie.StatusCode);
            using var revoque = await http.GetAsync("/sans-declaration", ct);
            Assert.AreEqual(HttpStatusCode.Unauthorized, revoque.StatusCode);
            await app.StopAsync(ct);
        }, ct);
    }
}
