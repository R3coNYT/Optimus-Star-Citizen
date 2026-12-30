using System.Globalization;
using System.Security.Cryptography;

namespace Optimus.Core.Tablet;

/// <summary>
/// Le code que le pilote recopie de son écran sur sa tablette.
///
/// Il n'existe que si le pilote l'a demandé, ne sert qu'une fois, et meurt au bout de cinq minutes ou
/// de cinq erreurs : six chiffres se tapent facilement, mais se devineraient à force d'essais.
/// </summary>
public sealed class PairingDesk(TimeProvider? time = null)
{
    private const int Tries = 5;

    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly object _lock = new();
    private string? _code;
    private DateTimeOffset _until;
    private int _triesLeft;

    /// <summary>Le code en cours, ou <c>null</c> s'il n'y en a pas, ou plus.</summary>
    public string? Current
    {
        get
        {
            lock (_lock)
            {
                return _code is not null && _time.GetUtcNow() < _until ? _code : _code = null;
            }
        }
    }

    /// <summary>Donne un code neuf. Le précédent ne vaut plus rien.</summary>
    public string Open()
    {
        lock (_lock)
        {
            _until = _time.GetUtcNow() + Lifetime;
            _triesLeft = Tries;
            return _code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        }
    }

    public bool Redeem(string? code)
    {
        lock (_lock)
        {
            if (Current is not string expected)
            {
                return false;
            }

            bool right = string.Concat((code ?? string.Empty).Where(c => !char.IsWhiteSpace(c))) == expected;

            if (right || --_triesLeft == 0)
            {
                _code = null;
            }

            return right;
        }
    }
}
