using Optimus.Core.Intent;

namespace Optimus.Core.Speech;

/// <summary>
/// Reconnaît la voix d'Optimus revenue par le micro.
///
/// Optimus lit à voix haute des noms qui viennent du jeu : un lieu, un contrat. Personne ne choisit
/// ces mots, et l'un d'eux peut être un ordre. En push-to-talk, où le mot d'éveil n'est pas exigé,
/// le micro ouvert pourrait alors faire agir le vaisseau sur un texte du jeu — ce que la licence de
/// CIG interdit, et que personne n'a demandé.
/// </summary>
public sealed class EchoGuard
{
    /// <summary>La reconnaissance rend son verdict un peu après le son.</summary>
    private static readonly TimeSpan Tail = TimeSpan.FromSeconds(2);

    private readonly object _lock = new();
    private string _said = string.Empty;
    private DateTimeOffset _until;

    public void Speaking(string text)
    {
        lock (_lock)
        {
            _said = $" {TextNormalizer.Normalize(text)} ";
            _until = DateTimeOffset.MaxValue;
        }
    }

    public void Finished(DateTimeOffset now)
    {
        lock (_lock)
        {
            _until = now + Tail;
        }
    }

    /// <summary>
    /// Ces mots se trouvent-ils, dans cet ordre, dans ce qu'Optimus vient de dire ? Un ordre du
    /// pilote précédé du mot d'éveil n'y est jamais : il passe toujours.
    /// </summary>
    public bool IsEcho(string heard, DateTimeOffset now)
    {
        string words = TextNormalizer.Normalize(heard);

        lock (_lock)
        {
            return words.Length > 0 && now <= _until && _said.Contains($" {words} ", StringComparison.Ordinal);
        }
    }
}
