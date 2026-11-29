using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Content;

namespace Rpg.Systems.Srd521.Tests.Content;

public class ContentLoaderTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    [Fact]
    public void LoadSrd_LoadsAllContentAndPassesValidation()
    {
        Assert.Empty(ContentValidator.Validate(Catalog));
        Assert.Equal(38, Catalog.ItemsOf<WeaponDefinition>().Count(w => w.WeaponKind is null));
        Assert.Equal(13, Catalog.ItemsOf<ArmorDefinition>().Count(a => a.Rarity is null));
        // Armor and shields +1, +2 and +3, generated from the mundane ones.
        Assert.Equal(13 * 3, Catalog.ItemsOf<ArmorDefinition>().Count(a => a.Rarity is not null && MagicItems.IsGenerated(a)));
        // The SRD's other magic armors and shields, written by hand (Dragon Scale Mail and Armor of Resistance are 10 items each).
        Assert.Equal(35, Catalog.ItemsOf<ArmorDefinition>().Count(a => a.Rarity is not null && !MagicItems.IsGenerated(a)));
        // Every magic item of "Magic Items A–Z" (Data/magic-items/<rarity>.json), the generated ones (+1/+2/+3 weapons, armor, shields and ammunition, Spell Scrolls) and the Potions of Healing aside.
        Assert.Equal(335, Catalog.Items.Values.Count(i => i.Rarity is not null && !MagicItems.IsGenerated(i)));
        // The SRD's "Rules Glossary" (Data/rules.json): its 156 terms, "Save" aside (it only points to "Saving Throw").
        Assert.Equal(155, Catalog.Rules.Count);
        Assert.Equal([RuleTag.Action, RuleTag.AreaOfEffect, RuleTag.Attitude, RuleTag.Condition, RuleTag.Hazard],
            Catalog.Rules.Values.Select(r => r.Tag).OfType<RuleTag>().Distinct().Order());
        Assert.Equal(12, Catalog.Rules.Values.Count(r => r.Tag == RuleTag.Action));
        // Every definition is the text of its document, in both languages: a few words at the very least.
        Assert.All(Catalog.Rules.Values, r => Assert.True(r.Description.French.Length > 40 && r.Description.English.Length > 40, r.Id));
        Assert.Equal(["Attaque à mains nues", "Unarmed Strike"], new[] { Catalog.Rules["unarmed-strike"].Name.French, Catalog.Rules["unarmed-strike"].Name.English });
        Assert.Equal(["dragonborn", "dwarf", "elf", "gnome", "goliath", "halfling", "human", "orc", "tiefling"], Catalog.Species.Keys.Order());
        Assert.Equal(["acolyte", "criminal", "sage", "soldier"], Catalog.Backgrounds.Keys.Order());
        Assert.Equal(["barbarian", "bard", "cleric", "druid", "fighter", "monk", "paladin", "ranger", "rogue", "sorcerer", "warlock", "wizard"], Catalog.Classes.Keys.Order());
    }

    [Fact]
    public void Weapons_AreDeserializedWithAllFields()
    {
        var longbow = Catalog.Item<WeaponDefinition>("longbow");

        Assert.Equal(("Arc long", "Longbow"), (longbow.Name.French, longbow.Name.English));
        Assert.Equal(WeaponCategory.Martial, longbow.Category);
        Assert.True(longbow.Ranged);
        Assert.Equal("1d8", longbow.Damage);
        Assert.Equal(DamageType.Piercing, longbow.DamageType);
        Assert.Equal([WeaponProperty.Ammunition, WeaponProperty.Heavy, WeaponProperty.TwoHanded], longbow.Properties);
        Assert.Equal(WeaponMastery.Slow, longbow.Mastery);
        Assert.Equal((150, 600), (longbow.RangeNormal, longbow.RangeLong));
        Assert.Equal(Money.Gp(50), longbow.Price);
    }

    [Fact]
    public void Armor_IsDeserializedWithAllFields()
    {
        var chainMail = Catalog.Item<ArmorDefinition>("chain-mail");

        Assert.Equal(ArmorCategory.Heavy, chainMail.Category);
        Assert.Equal(16, chainMail.ArmorClass);
        Assert.False(chainMail.AddDexterity);
        Assert.Equal(13, chainMail.StrengthRequirement);
        Assert.True(chainMail.StealthDisadvantage);
        Assert.Equal(2, Catalog.Item<ArmorDefinition>("hide-armor").MaxDexterityBonus);
    }

    [Fact]
    public void PolymorphicGrants_AreDeserialized()
    {
        var elf = Catalog.Species["elf"];
        var lineage = elf.Traits.Single(t => t.Id == "elven-lineage").Grants.OfType<OptionChoiceGrant>().Single();
        var woodElf = lineage.Options.Single(o => o.Id == "wood-elf");

        Assert.Equal([new SpeedGrant(35), new KnownSpellGrant("druidcraft", "species.elf.spellcastingAbility")], woodElf.Grants.Take(2));
        Assert.Equal([3, 5], woodElf.Grants.OfType<AtLevelGrant>().Select(g => g.Level));
        Assert.IsType<RerollNaturalOnesGrant>(Assert.Single(Catalog.Species["halfling"].Traits.Single(t => t.Id == "luck").Grants));
    }

    [Fact]
    public void Validator_ReportsBrokenReferences()
    {
        var broken = new RulesCatalog(
            Catalog.Items.Values,
            Catalog.Species.Values,
            [Catalog.Backgrounds["acolyte"] with { FeatId = "nope" }],
            [Catalog.Classes["fighter"] with { Equipment = [new EquipmentOption("A", [new ItemQuantity("laser-sword")], "1 gp")] }],
            Catalog.Feats.Values,
            Catalog.Languages.Values);

        var errors = ContentValidator.Validate(broken);

        Assert.Contains(errors, e => e.Contains("nope"));
        Assert.Contains(errors, e => e.Contains("laser-sword"));
    }
}
