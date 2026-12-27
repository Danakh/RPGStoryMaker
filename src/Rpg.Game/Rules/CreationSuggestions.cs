using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>Answers proposed to the free texts of a creation that every rule system asks (<see cref="CreationQuestion.Suggestions"/>).</summary>
public static class CreationSuggestions
{
    /// <summary>Names of no land in particular, the same in both languages.</summary>
    public static readonly IReadOnlyList<LocalizedText> Names =
        [.. new[] { "Aldwin", "Calia", "Joren", "Odile", "Perrin", "Tessa", "Doran", "Ysolt" }.Select(LocalizedText.Invariant)];

    /// <summary>Where a hero of our world may arrive: places found in any world.</summary>
    public static readonly IReadOnlyList<LocalizedText> Arrivals =
    [
        new("Une clairière à l’aube, au milieu d’un cercle de pierres", "A clearing at dawn, in the middle of a ring of stones"),
        new("Une ruelle, un jour de marché, sous les yeux d’un marchand stupéfait", "An alley on market day, before the eyes of a stunned merchant"),
        new("La grange d’une ferme isolée, par une nuit d’orage", "The barn of a lonely farm, on a stormy night"),
        new("Le bord d’une route de campagne, non loin d’un village", "The side of a country road, not far from a village"),
        new("Les ruines d’un vieux sanctuaire, à demi mangées par la forêt", "The ruins of an old shrine, half eaten by the forest"),
        new("La rive d’un lac, trempé, au petit matin", "The shore of a lake, soaking wet, in the early morning"),
    ];

    /// <summary>Who may have summoned a hero of our world, and why.</summary>
    public static readonly IReadOnlyList<LocalizedText> Summoners =
    [
        new("Une vieille mage, pour protéger son village d’une menace que personne ne prend au sérieux", "An old mage, to protect her village from a threat nobody takes seriously"),
        new("Un apprenti maladroit, qui voulait appeler tout autre chose", "A clumsy apprentice, who meant to call something else entirely"),
        new("Les prêtres d’un temple oublié, pour accomplir une ancienne promesse", "The priests of a forgotten temple, to fulfill an ancient promise"),
        new("Une noble ruinée, pour retrouver son frère disparu", "A ruined noblewoman, to find her missing brother"),
        new("Un inconnu masqué, qui a disparu avant de dire pourquoi", "A masked stranger, who vanished before saying why"),
    ];
}
