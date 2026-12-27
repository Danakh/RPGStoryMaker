using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// One thing the player attempts in their last message: a few words, and its kind from a closed list. A model reads the message
/// apart from the game master (<see cref="Engine.IntentReader"/>); the engine compares the kinds with the actions of the answer,
/// so that it reads no sentence and no language.
/// </summary>
/// <param name="Text">What they attempt, with the names the player gave (object, spell, place, person).</param>
/// <param name="Kind">One of <see cref="Kinds"/>.</param>
/// <param name="By">The companion the player has do it ("Mira, light your lamp"); null: the player's character.</param>
public sealed record GmIntent(string Text, string Kind, string? By = null)
{
    public const string Go = "go", Talk = "talk", Search = "search", Take = "take", Give = "give", Rest = "rest", Sleep = "sleep",
        Cast = "cast", Use = "use", Attack = "attack", Other = "other";

    /// <summary>
    /// The kinds and what they mean, in the order of the prompt. The names are the same in every language: only the meanings are
    /// translated (Qwen4 35B A3B sorts French inputs as well as English ones with them, trial of 2026-12-27).
    /// </summary>
    public static IReadOnlyList<(string Kind, LocalizedText Meaning)> Kinds { get; } =
    [
        (Go, new("part vers un autre lieu (pas un départ remis à plus tard : « avant de partir », « avant de descendre »)",
            "leaves for another place (not a departure put off: \"before leaving\", \"before going down\")")),
        (Talk, new("parle à quelqu'un : demande, dit, montre, promet", "speaks to someone: asks, tells, shows, promises")),
        (Search, new("regarde, examine ou cherche quelque chose ici", "looks at, examines or looks for something here")),
        (Take, new("ramasse ou prend un objet", "picks up or takes an object")),
        (Give, new("se sépare d'un objet : le remet, le pose, le laisse", "parts with an object: hands it over, puts it down, leaves it")),
        (Rest, new("se repose un moment ou soigne ses blessures", "rests for a while or tends their wounds")),
        (Sleep, new("dort ou campe pour la nuit, jusqu'au matin", "sleeps or makes camp for the night, until morning")),
        (Cast, new("lance un sort", "casts a spell")),
        (Use, new("utilise un objet qu'il porte : boit une potion, allume une torche, lit un parchemin, tourne une clé",
            "uses an object they carry: drinks a potion, lights a torch, reads a scroll, turns a key")),
        (Attack, new("attaque quelqu'un", "attacks someone")),
        (Other, new("autre chose, fait ici : attend, se cache, déplace un meuble", "anything else done here: waits, hides, moves a piece of furniture")),
    ];
}
