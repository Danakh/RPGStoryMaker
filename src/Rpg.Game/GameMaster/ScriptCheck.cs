using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Letters of another script than the game's in a narration: small models (Qwen) sometimes let Chinese tokens slip into a
/// French or English text. Both game languages are written in the Latin script; letters of any other script are stray.
/// </summary>
public static class ScriptCheck
{
    /// <summary>The stray letters of <paramref name="text"/> (each once, in order), empty when it is all Latin.</summary>
    public static IReadOnlyList<string> ForeignLetters(string text)
    {
        var found = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            var c = text[i];
            string letter;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                // Outside the Basic Multilingual Plane: never Latin (rare CJK ideographs…); emoji and symbols are not letters.
                if (!char.IsLetter(text, i))
                {
                    i++;
                    continue;
                }
                letter = text.Substring(i, 2);
                i++;
            }
            else if (!char.IsLetter(c) || IsLatin(c))
                continue;
            else
                letter = c.ToString();
            if (!found.Contains(letter))
                found.Add(letter);
        }
        return found;
    }

    private static bool IsLatin(char c) => c <= 'ɏ' || c is >= 'Ḁ' and <= 'ỿ' || c is >= 'Ⱡ' and <= 'Ɀ' || c is >= '꜠' and <= 'ꟿ'
        || c is >= 'ﬀ' and <= 'ﬆ';

    /// <summary>The message for the GM when the narration holds stray letters, else null.</summary>
    public static string? Check(string narration, Language l)
    {
        var letters = ForeignLetters(narration);
        if (letters.Count == 0)
            return null;
        var sample = string.Concat(letters.Take(10));
        return l.Pick(
            $"La narration contient des caractères d'une autre écriture que le français ({sample}) : réécris-la entièrement en français, sans aucun de ces caractères, et garde le reste de ta réponse.",
            $"The narration holds characters of another script than English ({sample}): rewrite it entirely in English, without any of them, and keep the rest of your answer.");
    }
}
