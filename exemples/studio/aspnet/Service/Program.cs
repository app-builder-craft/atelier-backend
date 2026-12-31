using Atelier;

await Hote.Executer(args, new("Studio des lucioles", "https://studio-lucioles.example", "urn:studio",
        "Créneaux de 30 minutes, débuts en UTC. Les paramètres de requête inconnus sont ignorés."),
    Studio.Routes, [new("Studio", "/studio", [Studio.Reserver])], DonneesStudio.Preparer,
    new Dictionary<string, string>
    {
        ["reservations"] = "SELECT id, client, creneau, personne, date FROM reservations ORDER BY id",
        ["traces"] = "SELECT id, client, creneau, personne, date, reservation FROM traces ORDER BY id"
    }, Pages.Menu);

internal static class Studio
{
    internal static readonly Droit Reserver = new("reserver", "membre");
    internal static readonly Refus.Motif Introuvable = new(404, "introuvable", "Créneau introuvable");
    internal static readonly Refus.Motif Occupe = new(409, "occupe", "Créneau occupé");
    internal static readonly Refus.Motif Commence = new(409, "commence", "Créneau commencé");

    internal static void Routes(WebApplication app)
    {
        Pages.Routes(app);
        app.MapGet("/creneaux", Operations.Lire).WithName("lister")
            .WithDescription("Créneaux strictement futurs du client de la session, dans l’ordre des débuts.")
            .DecrireRefus(Refus.Identification, Refus.Interne);
        Reserver.Exiger(app.MapPost("/reservations", Operations.Ajouter)).WithName("reserver")
            .DecrireCorps<Demande>()
            .WithDescription("Vérifie la session, le droit actuel, le corps puis le client. La reprise personnelle précède le contrôle du début et de l’occupation. La réservation et la trace sont atomiques.")
            .DecrireRefus(Refus.Illisible, Refus.Identification, Refus.Interdit, Introuvable, Commence,
                Occupe, Refus.Volumineux, Refus.Format, Refus.Invalide, Refus.Interne);
    }
}
