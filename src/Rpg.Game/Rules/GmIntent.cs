using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// One thing the player attempts in their last message: a few words, and its kind from a closed list. A model reads the message
/// apart from the game master (<see cref="Engine.IntentReader"/>); the engine compares the kinds with the actions of the answer,
/// so that it reads no sentence and no language.
/// </summary>
/// <param name="Kind">One of <see cref="Kinds"/>.</param>
public sealed record GmIntent(string Text, string Kind)
{
    public const string Go = "go", Talk = "talk", Search = "search", Take = "take", Give = "give", Rest = "rest", Sleep = "sleep",
        Cast = "cast", Use = "use", Attack = "attack", Other = "other";

    /// <summary>
    /// The kinds and what they mean, in the order of the prompt. The names are the same in every language: only the meanings are
    /// translated (Qwen4 35B A3B sorts French inputs as well as English ones with them, trial of 2026-12-27).
    /// </summary>
    public static IReadOnlyList<(string Kind, LocalizedText Meaning)> Kinds { get; } =
    [
        (Go, new("le personnage part vers un autre lieu", "the character leaves for another place")),
        (Talk, new("parle à quelqu'un : demande, dit, montre, promet", "speaks to someone: asks, tells, shows, promises")),
        (Search, new("regarde, examine ou cherche quelque chose ici", "looks at, examines or looks for something here")),
        (Take, new("ramasse ou prend un objet", "picks up or takes an object")),
        (Give, new("se sépare d'un objet : le remet, le pose, le laisse", "parts with an object: hands it over, puts it down, leaves it")),
        (Rest, new("le personnage lui-même se repose un moment ou soigne ses blessures", "the character themselves rests for a while or tends their wounds")),
        (Sleep, new("le personnage lui-même dort ou campe pour la nuit", "the character themselves sleeps or makes camp for the night")),
        (Cast, new("lance un sort", "casts a spell")),
        (Use, new("utilise un objet qu'il porte et garde : outil, torche, potion, clé", "uses an object they carry and keep: tool, torch, potion, key")),
        (Attack, new("attaque quelqu'un", "attacks someone")),
        (Other, new("autre chose, fait ici", "anything else done here")),
    ];
}
