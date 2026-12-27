using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>Where a hero comes from: the world they play in, or ours (isekai) in one of three ways.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HeroOriginKind>))]
public enum HeroOriginKind
{
    /// <summary>Born in the world of the game, nothing more.</summary>
    Native,
    /// <summary>Died in our world and was born again in this one: a family, a childhood here, and the memory of a past life.</summary>
    Reincarnated,
    /// <summary>Brought from our world as they were: they know nothing of this one.</summary>
    Transported,
    /// <summary>Called from our world by someone, for a reason: they know nothing of this one either.</summary>
    Summoned,
}

/// <param name="Detail">In the player's words: where a <see cref="HeroOriginKind.Transported"/> hero arrived, who summoned a <see cref="HeroOriginKind.Summoned"/> one and why.</param>
public sealed record HeroOrigin(HeroOriginKind Kind, string? Detail = null)
{
    /// <summary>An isekai hero: the GM is told so, and the system may give them powers (<see cref="GmContext.Isekai"/>).</summary>
    public bool FromOurWorld => Kind != HeroOriginKind.Native;

    /// <summary>Why the summoned origin is not the one to pick without thinking.</summary>
    public static readonly LocalizedText SummonedWarning = new(
        "⚠ Prévu pour une campagne dédiée ; reste jouable partout.", "⚠ Meant for a dedicated campaign; still playable anywhere.");

    /// <summary>"Reincarnated", "Transported"…</summary>
    public LocalizedText Name => NameOf(Kind);

    /// <summary>For a sheet: "Transported (a clearing at dawn)".</summary>
    public LocalizedText Text => LocalizedText.Create(l => Name[l] + (Detail is null ? "" : $" ({Detail})"));

    private static LocalizedText NameOf(HeroOriginKind kind) => kind switch
    {
        HeroOriginKind.Reincarnated => new("Réincarné de notre monde", "Reincarnated from our world"),
        HeroOriginKind.Transported => new("Transfuge de notre monde", "Transported from our world"),
        HeroOriginKind.Summoned => new("Invoqué depuis notre monde", "Summoned from our world"),
        _ => new("Natif de ce monde", "Native of this world"),
    };

    private const string Native = "native", Isekai = "isekai";

    /// <summary>The questions on the origin, the same in every rule system: isekai or not, which way, and what it leaves to decide.</summary>
    /// <param name="usual">The isekai way this system proposes first.</param>
    public static HeroOrigin Ask<TSheet>(CreationReplay<TSheet> replay, HeroOriginKind usual, TSheet? sheet = null) where TSheet : class
    {
        LocalizedText section = new("Origine", "Origin");
        var world = replay.Answer(new(section, new("De quel monde vient-il ?", "Which world do they come from?"), CreationInputKind.Choice)
            {
                Options =
                [
                    new(Native, new("Ce monde-ci", "This one"), new("Il y est né et n'en connaît pas d'autre.", "They were born here and know no other.")),
                    new(Isekai, new("Le nôtre (isekai)", "Ours (isekai)"),
                        new("Il se souvient de notre monde moderne, sans aucun de ses objets.",
                            "They remember our modern world, without any of its objects.")),
                ],
                Default = Native,
            }, sheet: sheet)[0];
        if (world == Native)
            return new(HeroOriginKind.Native);

        HeroOriginKind[] ways = [HeroOriginKind.Reincarnated, HeroOriginKind.Transported, HeroOriginKind.Summoned];
        var way = replay.Answer(new(section, new("Comment est-il arrivé ici ?", "How did they come here?"), CreationInputKind.Choice)
            {
                Options = [.. ways.OrderBy(w => w != usual).Select(w => new CreationOption(IdOf(w), NameOf(w), Description(w)))],
                Default = IdOf(usual),
            }, sheet: sheet)[0];
        var kind = ways.Single(w => IdOf(w) == way);
        return kind switch
        {
            HeroOriginKind.Transported => new(kind, Text(new("Où est-il arrivé ?", "Where did they arrive?"),
                new("Un lieu en quelques mots : une clairière à l'aube, une ruelle un jour de marché…", "A place in a few words: a clearing at dawn, an alley on market day…"), CreationSuggestions.Arrivals)),
            HeroOriginKind.Summoned => new(kind, Text(new("Qui l'a invoqué, et pourquoi ?", "Who summoned them, and why?"), SummonedWarning, CreationSuggestions.Summoners)),
            _ => new(kind),
        };

        string Text(LocalizedText prompt, LocalizedText help, IReadOnlyList<LocalizedText> suggestions) =>
            replay.Answer(new(section, prompt, CreationInputKind.Text) { Help = help, Suggestions = suggestions }, sheet: sheet)[0].Trim();
    }

    private static string IdOf(HeroOriginKind kind) => kind.ToString().ToLowerInvariant();

    private static LocalizedText Description(HeroOriginKind kind) => kind switch
    {
        HeroOriginKind.Reincarnated => new("Mort dans notre monde, né de nouveau dans celui-ci : il y a grandi, il y a une famille, et il en connaît les usages.",
            "Dead in our world, born again in this one: they grew up here, have a family here and know its customs."),
        HeroOriginKind.Transported => new("Arrivé tel qu'il était, sans savoir comment. Il ne connaît rien de ce monde ni personne ; vous choisissez où il arrive.",
            "Arrived as they were, without knowing how. They know nothing of this world and nobody in it; you choose where they arrive."),
        _ => LocalizedText.Create(l => l.Pick("Appelé ici par quelqu'un, dans un but : vous décidez qui et pourquoi. Il ne connaît rien de ce monde. ",
            "Called here by someone, for a purpose: you decide who and why. They know nothing of this world. ") + SummonedWarning[l]),
    };
}
