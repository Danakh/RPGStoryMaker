using Rpg.Localization;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Tests.Content;

/// <summary>
/// Spot checks of terms against the two official documents (docs/SRD_CC_v5.2.1.pdf and docs/FR_SRD_CC_v5.2.1.pdf).
/// These are the terms most easily confused with older or unofficial translations.
/// </summary>
public class OfficialTerminologyTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static void AssertTerms(LocalizedText text, string french, string english)
    {
        Assert.Equal(french, text.French);
        Assert.Equal(english, text.English);
    }

    [Fact]
    public void RuleTerms()
    {
        AssertTerms(RulesText.Name(Skill.Insight), "Intuition", "Insight");
        AssertTerms(RulesText.Name(Skill.AnimalHandling), "Dressage", "Animal Handling");
        AssertTerms(RulesText.Abbreviation(Ability.Strength), "For", "Str");
        AssertTerms(RulesText.Abbreviation(Ability.Wisdom), "Sag", "Wis");
        AssertTerms(RulesText.Name(Condition.Incapacitated), "Neutralisé", "Incapacitated");
        AssertTerms(RulesText.Name(Condition.Prone), "À terre", "Prone");
        AssertTerms(RulesText.Name(DamageType.Bludgeoning), "contondants", "Bludgeoning");
        AssertTerms(RulesText.Name(WeaponProperty.Thrown), "Lancer", "Thrown");
        AssertTerms(RulesText.Name(WeaponMastery.Nick), "Coup double", "Nick");
        AssertTerms(RulesText.Name(WeaponMastery.Vex), "Ouverture", "Vex");
        AssertTerms(RulesText.Name(Size.Small), "Petite (P)", "Small");
    }

    [Theory]
    [InlineData("quarterstaff", "Bâton de combat", "Quarterstaff")]
    [InlineData("hide-armor", "Armure de peaux", "Hide Armor")]
    [InlineData("tinderbox", "Boîte à amadou", "Tinderbox")]
    [InlineData("ink-pen", "Porte-plume", "Ink Pen")]
    [InlineData("travelers-clothes", "Tenue de voyage", "Traveler’s Clothes")]
    [InlineData("needles", "Dards (50)", "Needles (50)")]
    [InlineData("dungeoneers-pack", "Paquetage d’exploration souterraine", "Dungeoneer’s Pack")]
    [InlineData("dice-set", "Boîte de jeux (dés)", "Gaming Set (Dice)")]
    public void Items(string id, string french, string english) =>
        AssertTerms(Catalog.Items[id].Name, french, english);

    [Fact]
    public void Origins()
    {
        AssertTerms(Catalog.Feats["savage-attacker"].Name, "Sauvagerie martiale", "Savage Attacker");
        AssertTerms(Catalog.Feats["alert"].Name, "Vigilant", "Alert");
        AssertTerms(Catalog.Feats["skilled"].Name, "Doué", "Skilled");
        AssertTerms(Catalog.Feats["fighting-style-great-weapon-fighting"].Name, "Armes à deux mains", "Great Weapon Fighting");
        AssertTerms(Catalog.Languages["giant"].Name, "Gigant", "Giant");
        AssertTerms(Catalog.Languages["common-sign-language"].Name, "Langue multiverselle des signes", "Common Sign Language");

        var dwarf = Catalog.Species["dwarf"].Traits.ToDictionary(t => t.Id);
        AssertTerms(dwarf["dwarven-resilience"].Name, "Résistance naine", "Dwarven Resilience");
        AssertTerms(dwarf["dwarven-toughness"].Name, "Ténacité naine", "Dwarven Toughness");
        AssertTerms(Catalog.Species["human"].Traits.Single(t => t.Id == "skillful").Name, "Compétent", "Skillful");
    }

    [Fact]
    public void ClassFeatures()
    {
        var features = Catalog.Classes.Values.SelectMany(c => c.Features).Select(f => f.Feature).ToList();
        AssertTerms(features.First(f => f.Id == "weapon-mastery").Name, "Bottes d’arme", "Weapon Mastery");
        AssertTerms(features.First(f => f.Id == "ritual-adept").Name, "Savoir rituel", "Ritual Adept");
        AssertTerms(features.First(f => f.Id == "arcane-recovery").Name, "Restauration magique", "Arcane Recovery");
        AssertTerms(features.First(f => f.Id == "spellcasting").Name, "Sorts", "Spellcasting");
        // Levels 6 to 10 of the martial classes.
        AssertTerms(features.First(f => f.Id == "brutal-strike").Name, "Coup brutal", "Brutal Strike");
        AssertTerms(features.First(f => f.Id == "feral-instinct").Name, "Instinct sauvage", "Feral Instinct");
        AssertTerms(features.First(f => f.Id == "instinctive-pounce").Name, "Bond instinctif", "Instinctive Pounce");
        AssertTerms(features.First(f => f.Id == "indomitable").Name, "Inflexible", "Indomitable");
        AssertTerms(features.First(f => f.Id == "tactical-master").Name, "Botte tactique", "Tactical Master");
        AssertTerms(features.First(f => f.Id == "empowered-strikes").Name, "Frappes renforcées", "Empowered Strikes");
        AssertTerms(features.First(f => f.Id == "heightened-focus").Name, "Credo accru", "Heightened Focus");
        AssertTerms(features.First(f => f.Id == "self-restoration").Name, "Autosubsistance", "Self-Restoration");
        AssertTerms(features.First(f => f.Id == "reliable-talent").Name, "Savoir-faire", "Reliable Talent");
        Assert.All(features.Where(f => f.Id == "evasion"), f => AssertTerms(f.Name, "Esquive totale", "Evasion"));
        var subclassFeatures = Catalog.Classes.Values.SelectMany(c => c.Features).SelectMany(f => f.Feature.Grants).OfType<OptionChoiceGrant>()
            .SelectMany(g => g.Options).SelectMany(o => o.Features).Select(f => f.Feature).ToDictionary(f => f.Id);
        AssertTerms(subclassFeatures["mindless-rage"].Name, "Rage aveugle", "Mindless Rage");
        AssertTerms(subclassFeatures["retaliation"].Name, "Représailles", "Retaliation");
        AssertTerms(subclassFeatures["heroic-warrior"].Name, "Héros du champ d’honneur", "Heroic Warrior");
        AssertTerms(subclassFeatures["wholeness-of-body"].Name, "Plénitude physique", "Wholeness of Body");
        AssertTerms(subclassFeatures["supreme-sneak"].Name, "Furtivité suprême", "Supreme Sneak");
    }

    [Fact]
    public void ValuesCheckedAgainstTheEnglishSrd()
    {
        Assert.Equal(Money.Sp(1), Catalog.Items["parchment"].Price);
        Assert.Equal(0, Catalog.Items["dragonchess-set"].Weight);
        var staff = Catalog.Item<WeaponDefinition>("arcane-focus-staff");
        Assert.Equal((Money.Gp(5), 4m, "quarterstaff"), (staff.Price, staff.Weight, staff.Kind));
    }
}
