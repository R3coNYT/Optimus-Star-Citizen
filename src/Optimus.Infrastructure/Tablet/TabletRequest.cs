using System.Globalization;
using System.Net;
using System.Text;

namespace Optimus.Infrastructure.Tablet;

/// <summary>Une requête à refuser, avec la réponse qui va avec.</summary>
internal sealed class TabletRefusal(HttpStatusCode status) : Exception(status.ToString())
{
    public HttpStatusCode Status => status;
}

/// <summary>
/// Une requête HTTP, lue avec méfiance.
///
/// Écrite à la main parce que <c>HttpListener</c> exige les droits administrateur dès qu'on sort de la
/// boucle locale, et qu'embarquer ASP.NET Core pour huit adresses serait disproportionné. En échange,
/// elle ne sait presque rien faire : pas de corps en morceaux, pas de connexion réutilisée, et des
/// tailles très basses. Ce qu'elle ne comprend pas, elle le refuse.
/// </summary>
internal sealed record TabletRequest(
    string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    private const int LargestHead = 16 * 1024;

    private const int LargestBody = 4 * 1024;

    public string? this[string header] => Headers.GetValueOrDefault(header);

    /// <summary>Rend <c>null</c> si le client est parti sans rien demander.</summary>
    public static async Task<TabletRequest?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[LargestHead];
        int read = 0;
        int end;

        while ((end = buffer.AsSpan(0, read).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (read == buffer.Length)
            {
                throw new TabletRefusal(HttpStatusCode.RequestHeaderFieldsTooLarge);
            }

            int got = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);

            if (got == 0)
            {
                return null;
            }

            read += got;
        }

        string[] lines = Encoding.Latin1.GetString(buffer, 0, end).Split("\r\n");
        string[] first = lines[0].Split(' ');

        if (first.Length != 3 || !first[1].StartsWith('/') || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
        {
            throw new TabletRefusal(HttpStatusCode.BadRequest);
        }

        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);

        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);

            // Un en-tete en double est toujours suspect ici : on ne choisit pas lequel croire.
            if (colon < 1 || !headers.TryAdd(line[..colon], line[(colon + 1)..].Trim()))
            {
                throw new TabletRefusal(HttpStatusCode.BadRequest);
            }
        }

        int length = 0;

        if (headers.ContainsKey("Transfer-Encoding")
            || (headers.TryGetValue("Content-Length", out string? declared)
                && !int.TryParse(declared, NumberStyles.None, CultureInfo.InvariantCulture, out length)))
        {
            throw new TabletRefusal(HttpStatusCode.BadRequest);
        }

        if (length > LargestBody)
        {
            throw new TabletRefusal(HttpStatusCode.RequestEntityTooLarge);
        }

        byte[] body = new byte[length];
        int early = Math.Min(length, read - end - 4);
        buffer.AsSpan(end + 4, early).CopyTo(body);
        await stream.ReadExactlyAsync(body.AsMemory(early), cancellationToken).ConfigureAwait(false);

        return new TabletRequest(first[0], first[1].Split('?')[0], headers, body);
    }
}
