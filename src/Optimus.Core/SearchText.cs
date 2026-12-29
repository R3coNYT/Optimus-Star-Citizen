using System.Text;

namespace Optimus.Core;

/// <summary>Ce qu'on tape et ce qui est écrit, ramenés à la même forme.</summary>
internal static class SearchText
{
    /// <summary>Minuscules, sans accent ni signe ; les espaces restent, pour séparer les mots.</summary>
    public static string Simplify(string text)
    {
        StringBuilder simple = new(text.Length);

        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                simple.Append(char.ToLowerInvariant(c));
            }
            else if (char.IsWhiteSpace(c) && simple.Length > 0 && simple[^1] != ' ')
            {
                simple.Append(' ');
            }
        }

        return simple.ToString().TrimEnd();
    }
}
