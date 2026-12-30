# Service ASP.NET

Installer le SDK de `global.json`, PostgreSQL, `curl` et `jq`. Configurer une base d’essai jetable. Si le besoin fixe une taille de corps, configurer `Kestrel:Limits:MaxRequestBodySize` et déclarer le refus 413 sur les opérations concernées.

## Écrire le métier

Remplacer `Service/Program.cs` par cet exemple. Le client et la personne viennent de la session.
Une opération sans droit déclaré est ouverte à **toute** session. L’écran lit le droit posé par `Exiger` sous la forme `chemin#action` si le menu porte l’action, ou `action` seule. Réserver `AllowAnonymous()` aux opérations publiques.

```csharp
using Atelier;
using Microsoft.AspNetCore.Http.HttpResults;
using Npgsql;
using System.Text.Json.Serialization;
using static Atelier.Postgres;

var modifier = new Droit("modifier", "responsable");
var archivee = new Refus.Motif(409, "archivee", "Fiche archivée");
await Hote.Executer(args, new("Fiches", "https://fiches.example", "urn:fiches"), app =>
    modifier.Exiger(app.MapPost("/fiches/{id}", Modifier)).DecrireCorps<Modification>().DecrireRefus(
        Refus.Identification, Refus.Interdit, Refus.Illisible, Refus.Format,
        Refus.Invalide, Refus.Introuvable, archivee, Refus.Interne),
    [new("Fiches", "/fiches", [modifier])]);

async Task<Results<Ok<Fiche>, ProblemHttpResult>> Modifier(string id, HttpContext http, NpgsqlDataSource source, CancellationToken ct)
{
    var (corps, refus) = await Corps.Lire<Modification>(http.Request, ct);
    if (corps?.Titre is not { Length: > 0 }) return Refus.Resultat(refus ?? Refus.Invalide);
    var identite = http.Features.Get<Identite>()!;
    await using var c = await source.OpenConnectionAsync(ct);
    await using var t = await c.BeginTransactionAsync(ct);
    await using var lire = Sql(c, t, "SELECT archivee FROM fiches WHERE id = $1 AND client = $2 FOR UPDATE", id, identite.Client);
    var cible = await lire.ExecuteScalarAsync(ct);
    if (await modifier.Relire(c, t, identite, ct) is { } acces) return Refus.Resultat(acces);
    if (cible is not bool close) return Refus.Resultat(Refus.Introuvable);
    if (close) return Refus.Resultat(archivee);
    await using var ecrire = Sql(c, t, "UPDATE fiches SET titre = $3 WHERE id = $1 AND client = $2", id, identite.Client, corps.Titre);
    await ecrire.ExecuteNonQueryAsync(ct);
    await t.CommitAsync(ct);
    return TypedResults.Ok(new Fiche(id, corps.Titre));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
record Modification([property: JsonRequired] string Titre);
record Fiche(string Id, string Titre);
```

Ajouter `Service/Migrations/002_fiches.sql` avec
`CREATE TABLE fiches (client text, id text, titre text NOT NULL, archivee boolean NOT NULL DEFAULT false, PRIMARY KEY (client, id));`

Réutiliser le même `Droit` dans les actions des `PageMenu` et dans `Acces` pour filtrer une page.
Passer le menu, la préparation d’essai et les lectures de preuve à `Hote.Executer`.

## Contrôler

`./banc demarrer --session 3600`, `./banc preparer`, puis `./banc arreter`.
Sur la base seule, se connecter avec `demo` et `EXEMPLE-demo`.
Exporter avec `dotnet build -t:Rebuild -p:OpenApiGenerateDocumentsOnBuild=true`, puis lancer `./verifier`.

## Mettre en ligne

Publier avec `dotnet publish Service -c Release -o publication`.
Lancer `dotnet publication/Service.dll` avec l’adresse IP `SERVICE_HOTE` voulue, par défaut `127.0.0.1`.
Régler `SERVICE_PORT` si le port 8210 est pris.
Renseigner `PGHOST`, `PGPORT`, `PGUSER` et `PGDATABASE` pour le compte PostgreSQL du service.
Au démarrage, les migrations intégrées s’appliquent sous verrou avant l’écoute.
Provisionner le premier compte dans `personnes` avec son client et son profil,
et renseigner `mot_de_passe_hash` avec l’empreinte produite par `PasswordHasher<string>`.
Les commandes d’essai, qui effacent la base, ne marchent que lancées par `banc` : ne livre pas ce script.
Placer un relais HTTPS devant le service et configurer son URL publique dans `ServicePublie`.
