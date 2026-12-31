using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Npgsql;

namespace Atelier;

internal sealed class Signaux(NpgsqlDataSource source, ILogger<Signaux> journal) : BackgroundService
{
    private readonly object _verrou = new();
    private readonly Dictionary<string, HashSet<Channel<bool>>> _flux = [];
    private bool _disponible;

    public static readonly Refus.Motif TropDeFlux = new(429, "trop-de-flux", "Trop de flux");
    public static readonly Refus.Motif Indisponible = new(503, "signal-indisponible", "Signal indisponible");

    public (Abonnement? Flux, Refus.Motif? Refus) Abonner(string personne)
    {
        var cible = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(personne)));
        lock (_verrou)
        {
            if (!_disponible)
                return (null, Indisponible);
            if (!_flux.TryGetValue(cible, out var flux))
                _flux[cible] = flux = [];
            if (flux.Count >= 4)
                return (null, TropDeFlux);
            var canal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
            flux.Add(canal);
            return (new(canal.Reader, () =>
            {
                lock (_verrou)
                {
                    flux.Remove(canal);
                    if (flux.Count == 0 && _flux.TryGetValue(cible, out var presents) && ReferenceEquals(presents, flux))
                        _flux.Remove(cible);
                }
            }), null);
        }
    }

    private void Diffuser(string cible)
    {
        lock (_verrou)
        {
            foreach (var (personne, flux) in _flux)
                if (cible.Length == 0 || personne == cible)
                    foreach (var canal in flux)
                        canal.Writer.TryWrite(true);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var reglages = new NpgsqlConnectionStringBuilder(source.ConnectionString) { Pooling = false };
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connexion = new NpgsqlConnection(reglages.ConnectionString);
                await connexion.OpenAsync(ct);
                connexion.Notification += (_, e) => Diffuser(e.Payload);
                await using var commande = new NpgsqlCommand("LISTEN atelier_sessions", connexion);
                await commande.ExecuteNonQueryAsync(ct);
                lock (_verrou)
                    _disponible = true;
                while (!ct.IsCancellationRequested)
                    await connexion.WaitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (NpgsqlException e) { journal.LogWarning("Écoute des sessions interrompue ({Type})", e.GetType().Name); }
            finally
            {
                lock (_verrou)
                {
                    _disponible = false;
                    foreach (var flux in _flux.Values)
                        foreach (var canal in flux)
                            canal.Writer.TryComplete();
                    _flux.Clear();
                }
            }
            if (!ct.IsCancellationRequested)
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }
}

internal sealed record Abonnement(ChannelReader<bool> Messages, Action Liberer) : IDisposable
{
    public void Dispose() => Liberer();
}
