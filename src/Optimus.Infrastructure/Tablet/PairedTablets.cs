using Optimus.Core.Api;
using Optimus.Core.Diagnostics;
using Optimus.Infrastructure.Api;

namespace Optimus.Infrastructure.Tablet;

/// <summary>
/// Les tablettes appairées, chiffrées au compte Windows courant comme les jetons de l'API — mais dans
/// un autre fichier : une tablette n'ouvre pas l'API, et un jeton de l'API n'ouvre pas la tablette.
/// </summary>
public sealed class PairedTablets
{
    private readonly string _path;
    private readonly object _lock = new();
    private volatile IReadOnlyList<ApiToken> _tablets;

    public PairedTablets() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimus", "tablet", "paired.dat"))
    {
    }

    internal PairedTablets(string path)
    {
        _path = path;
        _tablets = ApiTokenStore.Load(path);
    }

    public int Count => _tablets.Count;

    public ApiToken? Find(string? secret) => _tablets.FirstOrDefault(t => t.Matches(secret));

    internal ApiToken Add()
    {
        lock (_lock)
        {
            ApiToken tablet = ApiToken.Issue($"tablet-{Guid.NewGuid():N}", ApiScope.Read | ApiScope.Execute);
            IReadOnlyList<ApiToken> all = [.. _tablets, tablet];

            ApiTokenStore.Save(all, _path);
            _tablets = all;
            DiagnosticLog.Info("tablet paired", $"{all.Count} in total");
            return tablet;
        }
    }

    /// <summary>Oublie toutes les tablettes. Leurs pages se ferment dans la seconde.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            // La memoire d'abord : meme si le disque refuse, plus aucune n'entre d'ici la fermeture.
            _tablets = [];
            ApiTokenStore.Save([], _path);
            DiagnosticLog.Info("tablets forgotten");
        }
    }
}
