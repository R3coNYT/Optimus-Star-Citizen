namespace Optimus.Core.Mining;

/// <summary>Un nombre écrit comme il se dit : c'est ainsi que le micro l'attend.</summary>
public static class SpokenNumber
{
    private static readonly string[] French =
        ["", "un", "deux", "trois", "quatre", "cinq", "six", "sept", "huit", "neuf", "dix", "onze", "douze",
         "treize", "quatorze", "quinze", "seize", "dix-sept", "dix-huit", "dix-neuf"];

    private static readonly string[] FrenchTens =
        ["", "", "vingt", "trente", "quarante", "cinquante", "soixante", "", "quatre-vingt"];

    private static readonly string[] English =
        ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
         "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];

    private static readonly string[] EnglishTens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    public static string InWords(int number, bool english)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 999_999);

        (int thousands, int rest) = Math.DivRem(number, 1000);

        string head = thousands == 0 ? string.Empty
            : english ? $"{InEnglish(thousands)} thousand"
            : thousands == 1 ? "mille"
            : $"{InFrench(thousands, last: false)} mille";

        return $"{head} {(english ? InEnglish(rest) : InFrench(rest, last: true))}".Trim();
    }

    /// <summary>« seventeen two hundred » : l'autre façon de dire 17200 en anglais. <c>null</c> sous dix mille.</summary>
    internal static string? InEnglishShort(int number) =>
        number >= 10_000 && number % 1000 != 0 ? $"{InEnglish(number / 1000)} {InEnglish(number % 1000)}" : null;

    private static string InEnglish(int number)
    {
        (int hundreds, int rest) = Math.DivRem(number, 100);
        string tail = rest < 20 ? English[rest]
            : rest % 10 == 0 ? EnglishTens[rest / 10]
            : $"{EnglishTens[rest / 10]}-{English[rest % 10]}";

        return hundreds == 0 ? tail : $"{English[hundreds]} hundred {tail}".TrimEnd();
    }

    /// <param name="last">Rien ne suit : « deux cents », mais « deux cent mille ».</param>
    private static string InFrench(int number, bool last)
    {
        (int hundreds, int rest) = Math.DivRem(number, 100);

        if (hundreds == 0)
        {
            return Tens(rest, last);
        }

        string plural = hundreds > 1 && rest == 0 && last ? "s" : string.Empty;
        return $"{(hundreds == 1 ? string.Empty : French[hundreds])} cent{plural} {Tens(rest, last)}".Trim();
    }

    private static string Tens(int number, bool last)
    {
        if (number < 20)
        {
            return French[number];
        }

        (int tens, int unit) = Math.DivRem(number, 10);

        // Soixante-dix et quatre-vingt-dix comptent sur la dizaine d'avant.
        if (tens is 7 or 9)
        {
            tens--;
            unit += 10;
        }

        return unit == 0 ? FrenchTens[tens] + (tens == 8 && last ? "s" : string.Empty)
            : unit is 1 or 11 && tens != 8 ? $"{FrenchTens[tens]} et {French[unit]}"
            : $"{FrenchTens[tens]}-{French[unit]}";
    }
}
