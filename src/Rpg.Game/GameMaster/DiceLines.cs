using System.Text;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// Dice lines a model writes into its narration, imitating the engine's display ("&gt; 🎲 jet de dés / &gt; Sagesse contre DD 10 :
/// succès", Qwen4 35B A3B on 2026-12-21, then "&gt; 🎲 jet de dés / &gt; Aucun" on the next turns, copied from its own history):
/// only the engine rolls and shows dice. A line starting with 🎲 (after quote or emphasis marks) and the quoted lines that
/// follow it are taken out, chunk by chunk, so that the player does not see them in the stream either.
/// </summary>
public sealed class DiceLines
{
    private const string Die = "🎲";
    private readonly StringBuilder _start = new();
    private readonly StringBuilder _removed = new();
    private bool _atStart = true, _dropping, _inBlock, _emitted;

    /// <summary>The dice lines taken out so far, without their marks; empty when there were none.</summary>
    public string Removed => _removed.ToString().Trim();

    /// <summary>Takes the next piece of the narration; returns what can be shown of it.</summary>
    public string Feed(string text)
    {
        var shown = new StringBuilder();
        foreach (char c in text)
        {
            if (_dropping)
            {
                _removed.Append(c);
                if (c == '\n')
                    (_dropping, _atStart) = (false, true);
            }
            else if (!_atStart)
            {
                shown.Append(c);
                _atStart = c == '\n';
            }
            else
                LineStart(c, shown);
        }
        // Nothing shown yet: the blank lines left by a block at the top go with it.
        var result = _emitted ? shown.ToString() : _removed.Length > 0 ? shown.ToString().TrimStart() : shown.ToString();
        _emitted |= result.Length > 0;
        return result;
    }

    /// <summary>The end of the narration: what was held back while its line could still be a dice line.</summary>
    public string Flush()
    {
        var held = _start.ToString();
        _start.Clear();
        return _inBlock && held.Contains('>') ? "" : held;
    }

    /// <summary>A line whose nature is not known yet: its marks are held until its first real character.</summary>
    private void LineStart(char c, StringBuilder shown)
    {
        _start.Append(c);
        // Half of the die's surrogate pair: wait for the other one.
        if (c is ' ' or '\t' or '>' or '*' or '_' || c == Die[0])
            return;
        var start = _start.ToString();
        _start.Clear();
        bool die = start.EndsWith(Die, StringComparison.Ordinal);
        if (die || _inBlock && start.Contains('>'))
        {
            _inBlock = true;
            _removed.Append(start.Replace(Die, "").TrimStart(' ', '\t', '>', '*', '_'));
            _dropping = c != '\n';
            return;
        }
        _inBlock = false;
        shown.Append(start);
        _atStart = c == '\n';
    }

    /// <summary>A whole narration without its dice lines, and those lines (null: there were none).</summary>
    public static (string Text, string? Removed) Strip(string narration)
    {
        if (!narration.Contains(Die, StringComparison.Ordinal))
            return (narration, null);
        var lines = new DiceLines();
        var text = (lines.Feed(narration) + lines.Flush()).Trim();
        // "" when only the die itself was there.
        return text.Length == narration.Trim().Length ? (narration, null) : (text, lines.Removed);
    }

    /// <summary>Whether <paramref name="removed"/> tells a roll and its result, not only the "roll" field's value ("jet de dés", "Aucun").</summary>
    public static bool TellsARoll(string removed) => removed.Split('\n').Select(line => line.Trim(' ', '\t', '\r', '>', '*', '_', ':', '.'))
        .Any(line => line.Length > 0 && !Languages.All.Any(l => GmResponse.RollChoices(l).Any(c => World.WorldState.SameName(c, line))));
}
