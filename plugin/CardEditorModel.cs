using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// The card editor's pure arithmetic: the clamp of every value the editor can write, and the numbers inside a card's
// description text. Client-free, so the public suites can check it without a game.
internal static class CardEditorModel
{
    internal const int MinCost = 0, MaxCost = 99, MinAttack = 0, MaxAttack = 999, MinHealth = 1, MaxHealth = 999;
    internal const int MaxTextLength = 512;

    // A number in a card's description: its place in the string and its value. The editor changes the value in place, so
    // every mark around it ($ for spell damage, # for a numbered counter, {0}, |4(...)) stays exactly as shipped.
    internal readonly struct TextNumber
    {
        internal readonly int Start, Length, Value;
        internal TextNumber(int start, int length, int value) { Start = start; Length = length; Value = value; }
    }

    private static readonly Regex Numeric = new Regex("[0-9]+", RegexOptions.CultureInvariant);

    internal static int Cost(int value) => Clamp(value, MinCost, MaxCost);
    internal static int Attack(int value) => Clamp(value, MinAttack, MaxAttack);
    internal static int Health(int value) => Clamp(value, MinHealth, MaxHealth);

    internal static int Step(int value, int delta, int min, int max) => Clamp(value + delta, min, max);

    /// <summary>Every number in the text, in order. Empty for null or blank text.</summary>
    internal static List<TextNumber> Numbers(string text)
    {
        var found = new List<TextNumber>();
        if (string.IsNullOrEmpty(text)) return found;
        foreach (Match match in Numeric.Matches(text))
        {
            if (!int.TryParse(match.Value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int value)) continue;
            found.Add(new TextNumber(match.Index, match.Length, value));
        }
        return found;
    }

    /// <summary>
    /// The same text with the number at <paramref name="index"/> (an index into <see cref="Numbers"/>) set to
    /// <paramref name="value"/>. Out-of-range indexes and non-positive values return the text unchanged: the editor never
    /// writes a zero or negative count into a card.
    /// </summary>
    internal static string Replace(string text, int index, int value)
    {
        if (string.IsNullOrEmpty(text) || value < 0) return text;
        var numbers = Numbers(text);
        if (index < 0 || index >= numbers.Count) return text;
        var number = numbers[index];
        var builder = new StringBuilder(text.Length + 4);
        builder.Append(text, 0, number.Start);
        builder.Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.Append(text, number.Start + number.Length, text.Length - number.Start - number.Length);
        return builder.ToString();
    }

    /// <summary>A description this build will store, or null when nothing usable is left.</summary>
    internal static string CleanText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string trimmed = text.Trim();
        if (trimmed.Length > MaxTextLength) trimmed = trimmed.Substring(0, MaxTextLength);
        var builder = new StringBuilder(trimmed.Length);
        foreach (char one in trimmed)
        {
            if (one == '\n' || one == '\r' || one == '\t' || !char.IsControl(one)) builder.Append(one);
        }
        string clean = builder.ToString();
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
    }

    private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
}
