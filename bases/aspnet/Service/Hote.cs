using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace Atelier;

internal sealed record ServicePublie(string Nom, string Adresse, string Prefixe, string? Description = null)
{
    public string Type(Refus.Motif motif) => $"{Prefixe}:{motif.Code}";
}

internal static class Hote
{
    public static async Task Executer(string[] args, ServicePublie service, Action<WebApplication>? routes = null,
        PageMenu[]? menu = null, Func<NpgsqlDataSource, string[], CancellationToken, Task<object>>? preparer = null,
        IReadOnlyDictionary<string, string>? lectures = null, MenuDecrit? menuDecrit = null)
    {
        if (args is not ["banc", .. var commande])
        {
            await using var app = Construire(args, service, routes, menu, menuDecrit: menuDecrit);
            // La compilation lance aussi ce programme, sans base, pour exporter le contrat.
            if (Assembly.GetEntryAssembly()?.GetName().Name != "GetDocument.Insider")
                await Preparation.Migrer(app.Services.GetRequiredService<NpgsqlDataSource>(), CancellationToken.None);
            await app.RunAsync();
            return;
        }

        if (Environment.GetEnvironmentVariable("SERVICE_BANC") != "1")
        {
            Console.Error.WriteLine("Lancer cette commande avec le script banc.");
            Environment.ExitCode = 1;
            return;
        }

        using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            if (commande is ["decrire", var adresse])
            {
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    adresses = new[] { adresse, adresse },
                    tables = lectures?.Keys.ToDictionary(nom => nom) ?? [],
                    lectures = lectures ?? new Dictionary<string, string>()
                }));
                return;
            }

            await using var source = Postgres.CreerSource();
            var ct = delai.Token;
            switch (commande)
            {
                case ["preparer", .. var options]:
                    var resultat = await (preparer ?? Preparation.Exemple)(source, options, ct);
                    Console.WriteLine(JsonSerializer.Serialize(resultat));
                    break;
                case ["profil", var personne, var profil]:
                    await Preparation.Profil(source, personne, profil, ct);
                    break;
                default:
                    throw new ArgumentException("Commande de banc invalide.");
            }
        }
        catch (Exception erreur)
        {
            Console.Error.WriteLine(erreur.Message);
            Environment.ExitCode = 1;
        }
    }

    internal static WebApplication Construire(string[] args, ServicePublie service,
        Action<WebApplication>? routes = null, PageMenu[]? menu = null, NpgsqlDataSource? source = null, MenuDecrit? menuDecrit = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Hote).Assembly.GetName().Name
        });
        var port = int.Parse(builder.Configuration["SERVICE_PORT"] ?? "8210", CultureInfo.InvariantCulture);
        var hote = IPAddress.Parse(builder.Configuration["SERVICE_HOTE"] ?? "127.0.0.1");
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = Corps.TailleMaximale;
            options.Listen(hote, port);
        });
        var secondes = int.Parse(builder.Configuration["SessionSecondes"] ?? "3600", CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(secondes);
        builder.Services.AddSingleton(new DureeSession(secondes));
        builder.Services.AddSingleton(service);
        builder.Services.AddSingleton(menu ?? []);
        if (source is null)
            builder.Services.AddSingleton(_ => Postgres.CreerSource());
        else
            builder.Services.AddSingleton(source);
        builder.Services.AddSingleton<PasswordHasher<string>>();
        if (menuDecrit is not null)
            builder.Services.AddSingleton(menuDecrit);
        builder.Services.AddSingleton<Sessions>();
        builder.Services.AddSingleton<Signaux>();
        builder.Services.AddHostedService(services => services.GetRequiredService<Signaux>());
        builder.Services.AddSingleton<IProblemDetailsWriter, Refus.Ecrivain>();
        builder.Services.AddProblemDetails();
        builder.Services.AddWebEncoders();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddAuthenticationCore(options => options.DefaultScheme = Jeton.Schema);
        new AuthenticationBuilder(builder.Services).AddScheme<AuthenticationSchemeOptions, Jeton>(Jeton.Schema, null);
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        builder.Services.AddOpenApi(options => Contrat.Configurer(options, service));

        var app = builder.Build();
        Langues langues = null!;
        app.Use((ctx, suite) => langues.Traiter(ctx, suite));
        app.UseExceptionHandler(erreur => erreur.Run(contexte => Refus.Ecrire(contexte,
            contexte.Features.Get<IExceptionHandlerFeature>()?.Error is BadHttpRequestException refusee
                ? Refus.PourStatut(refusee.StatusCode) : Refus.Interne)));
        app.UseStatusCodePages(page => Refus.Ecrire(page.HttpContext, Refus.PourStatut(page.HttpContext.Response.StatusCode)));
        app.UseAuthentication();
        app.UseAuthorization();
        Api.Routes(app);
        Instantane.Routes(app);
        routes?.Invoke(app);
        var motifs = ((IEndpointRouteBuilder)app).DataSources.SelectMany(donnees => donnees.Endpoints)
            .SelectMany(endpoint => endpoint.Metadata.GetOrderedMetadata<Refus.Motif>());
        langues = new Langues(Refus.Documentes.Concat(motifs)
            .Concat(new[] { Refus.Methode, Refus.Volumineux, Refus.Format, Signaux.TropDeFlux, Signaux.Indisponible })
            .Select(motif => motif.Titre).Concat((menu ?? []).Select(page => page.Titre)));
        return app;
    }
}
