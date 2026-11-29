using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The glossary terms a text names, offered to the player as links on the lines of a fight, the rolls and the sheet
/// (<c>IGameRules.CompendiumLinks</c>).
/// </summary>
public sealed class CompendiumLinkTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private static IReadOnlyList<string> Links(string french, string english = "") =>
        [.. Rules.CompendiumLinks(new LocalizedText(french, english.Length == 0 ? french : english)).Select(l => l.Reference)];

    [Fact]
    public void ALineOfAFight_LinksTheTermsItNames()
    {
        Assert.Equal(["compendium:monsters/goblin-warrior", "compendium:items/greatsword", "compendium:rules/prone"],
            Links("Thorin frappe le Combattant gobelin de son Épée à deux mains : il subit l’état À terre.",
                "Thorin hits the Goblin Warrior with his Greatsword: it has the Prone condition."));

        // A spell and the condition it gives.
        Assert.Equal(["compendium:spells/hold-person", "compendium:rules/paralyzed"],
            Links("Elora lance Immobilisation de personne : le gobelin est Paralysé."));

        // Each term once, however often it is named.
        Assert.Equal(["compendium:rules/grappled"], Links("Agrippé puis Agrippé encore (état Agrippé)."));
    }

    [Fact]
    public void OnlyTermsWrittenAsTheSrdWritesThem_AreLinked()
    {
        // Ordinary prose: the engine and the SRD capitalize their terms, so a lowercase word is not one.
        Assert.Empty(Links("Thorin allume une torche et prend une corde dans son sac."));
        Assert.Equal(["compendium:items/torch"], Links("Thorin sort une Torche."));

        // Whole words only, and nothing shorter than four letters.
        Assert.Empty(Links("Les Tortues du lac."));
        Assert.Empty(Links("Sort"));

        // The longest term of a place wins: the weapon, not the rules term "Arme".
        Assert.Equal(["compendium:items/flame-tongue"], Links("Il tire son Arme ardente du fourreau."));

        // A rules term the SRD leaves untagged is an ordinary word: no link (only actions, areas of effect, attitudes,
        // conditions and hazards are linked).
        Assert.Empty(Links("Les Dégâts sont doublés."));
        Assert.Equal(["compendium:rules/dodge"], Links("Thorin entreprend l’action Esquive."));
    }

    [Fact]
    public void TheTermsOfEveryCategory_AreOffered()
    {
        Assert.Equal(["compendium:classes/fighter"], Links("un Guerrier"));
        Assert.Equal(["compendium:species/dwarf"], Links("un Nain"));
        Assert.Equal(["compendium:backgrounds/soldier"], Links("l’historique Soldat"));
        Assert.Equal(["compendium:feats/savage-attacker"], Links("le don Sauvagerie martiale"));
        Assert.Equal(["compendium:monsters/zombie"], Links("un Zombi"));
        Assert.Equal(["compendium:items/potion-of-healing"], Links("une Potion de guérison"));
        Assert.Equal(["compendium:spells/fireball"], Links("Boule de feu"));
        Assert.Equal(["compendium:rules/burning"], Links("le danger Embrasement"));
    }

    [Fact]
    public void ALinkPointsAtAnArticleOfTheGlossary()
    {
        foreach (var link in Rules.CompendiumLinks(new LocalizedText(
            "Le Combattant gobelin Agrippé lance Boule de feu sur le Nain avec son Épée longue +1.",
            "The Grappled Goblin Warrior casts Fireball at the Dwarf with its Longsword +1.")))
            Assert.NotNull(Rules.GlossaryArticle(link.Category, link.Id));
    }
}
