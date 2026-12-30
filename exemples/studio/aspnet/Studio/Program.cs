using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Studio;

if (args is ["migrer"] or ["preparer", ..] or ["profil", ..])
{
    await using var source = BaseStudio.CreerSource();
    using var delai = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    try
    {
        switch (args)
        {
            case ["migrer"]:
                await Preparation.Migrer(source, delai.Token);
                break;
            case ["preparer", _] or ["preparer", _, "--proche"]:
                Console.WriteLine(await Preparation.Preparer(source, args[1], args.Length == 3, delai.Token));
                break;
            case ["profil", var personne, var profil]:
                await Preparation.Profil(source, personne, profil, delai.Token);
                break;
            default:
                throw new ArgumentException("Commande de préparation invalide.");
        }
    }
    catch (Exception erreur)
    {
        Console.Error.WriteLine(erreur.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
var sessionSecondes = int.Parse(builder.Configuration["SessionSecondes"] ?? "3600", CultureInfo.InvariantCulture);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sessionSecondes);
builder.Services.AddSingleton(new DureeSession(sessionSecondes));
builder.Services.AddSingleton(_ => BaseStudio.CreerSource());
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddSingleton<BaseStudio>();
builder.Services.AddSingleton<IProblemDetailsWriter, Refus.Ecrivain>();
builder.Services.AddProblemDetails();
builder.Services.AddWebEncoders();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddAuthenticationCore(options => options.DefaultScheme = Jeton.Schema);
new AuthenticationBuilder(builder.Services).AddScheme<AuthenticationSchemeOptions, Jeton>(Jeton.Schema, null);
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Identite.Droit, politique => politique.RequireAuthenticatedUser()
        .RequireClaim(Identite.Revendication, Identite.Droit));
builder.Services.AddOpenApi(Contrat.Configurer);

var app = builder.Build();
// Une demande que Kestrel refuse, trop volumineuse par exemple, garde son statut.
app.UseExceptionHandler(erreur => erreur.Run(contexte => Refus.Ecrire(contexte,
    contexte.Features.Get<IExceptionHandlerFeature>()?.Error is BadHttpRequestException refusee
        ? Refus.PourStatut(refusee.StatusCode) : Refus.Interne)));
app.UseStatusCodePages(page => Refus.Ecrire(page.HttpContext, Refus.PourStatut(page.HttpContext.Response.StatusCode)));
app.UseAuthentication();
app.UseAuthorization();
Api.Routes(app);
app.Run();
