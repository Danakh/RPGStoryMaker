using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Extracts the value of the "narration" property from a GM answer while it is being generated, chunk by chunk,
/// so that the player can read it as it comes. Handles JSON escapes split across chunks; a leading
/// <c>&lt;think&gt;…&lt;/think&gt;</c> block (reasoning models) is ignored, and so are dice lines (<see cref="DiceLines"/>).
/// </summary>
/// <param name="withholds">Given each string property written before the narration (name, value): true when its value means
/// the narration will be dropped (e.g. a roll is announced), in which case nothing is extracted (<see cref="Withheld"/>).</param>
public sealed partial class NarrationExtractor(Func<string, string, bool>? withholds = null)
{
    private const string Key = "\"narration\"";
    private readonly StringBuilder _raw = new();
    private readonly DiceLines _dice = new();
    private int _position = -1;
    private bool _done;

    /// <summary>A property written before the narration announced that it will be dropped: it is not extracted.</summary>
    public bool Withheld { get; private set; }

    /// <summary>A string property of the answer (not preceded by a backslash: not inside another string).</summary>
    [GeneratedRegex(@"(?<!\\)""(\w+)""\s*:\s*""((?:[^""\\]|\\.)*)""")]
    private static partial Regex StringProperty();

    /// <summary>Adds a chunk of the answer; returns the narration text decoded from it (possibly empty).</summary>
    public string Feed(string chunk)
    {
        _raw.Append(chunk);
        if (_done)
            return "";
        if (_position < 0 && !TryFindStart())
            return "";

        var text = new StringBuilder();
        while (_position < _raw.Length)
        {
            char c = _raw[_position];
            if (c == '"')
            {
                _done = true;
                break;
            }
            if (c != '\\')
            {
                text.Append(c);
                _position++;
                continue;
            }

            // Escape sequence: wait for the rest of it if the chunk ends in the middle.
            if (_position + 1 >= _raw.Length)
                break;
            char escaped = _raw[_position + 1];
            if (escaped == 'u')
            {
                if (_position + 6 > _raw.Length)
                    break;
                if (int.TryParse(_raw.ToString(_position + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                    text.Append((char)code);
                _position += 6;
                continue;
            }
            text.Append(escaped switch
            {
                'n' => '\n',
                't' => '\t',
                'r' => '\r',
                'b' => '\b',
                'f' => '\f',
                _ => escaped, // \" \\ \/
            });
            _position += 2;
        }
        var shown = _dice.Feed(text.ToString());
        return _done ? shown + _dice.Flush() : shown;
    }

    /// <summary>Finds the opening quote of the narration value; false while it has not been generated yet.</summary>
    private bool TryFindStart()
    {
        var raw = _raw.ToString();
        int from = 0;
        if (raw.TrimStart().StartsWith("<think>", StringComparison.Ordinal))
        {
            int end = raw.IndexOf("</think>", StringComparison.Ordinal);
            if (end < 0)
                return false;
            from = end + "</think>".Length;
        }

        int key = raw.IndexOf(Key, from, StringComparison.Ordinal);
        if (key < 0)
            return false;
        int i = key + Key.Length;
        while (i < raw.Length && char.IsWhiteSpace(raw[i]))
            i++;
        if (i >= raw.Length)
            return false;
        if (raw[i] != ':')
        {
            _done = true; // Not a property name: give up streaming, the final answer will be shown as usual.
            return false;
        }
        i++;
        while (i < raw.Length && char.IsWhiteSpace(raw[i]))
            i++;
        if (i >= raw.Length)
            return false;
        if (raw[i] != '"')
        {
            _done = true;
            return false;
        }
        if (withholds is not null && StringProperty().Matches(raw[from..key]).Any(m => withholds(m.Groups[1].Value, m.Groups[2].Value)))
        {
            Withheld = true;
            _done = true;
            return false;
        }
        _position = i + 1;
        return true;
    }
}
