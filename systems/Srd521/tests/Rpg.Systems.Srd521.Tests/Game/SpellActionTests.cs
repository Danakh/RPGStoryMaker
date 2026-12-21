using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The GM's cast_spell action: spells cast outside a fight.</summary>
public class SpellActionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Human Acolyte Cleric, WIS 17: Bless (Magic Initiate), Cure Wounds, Guiding Bolt, Healing Word, Shield of Faith; Guidance, Light…</summary>
    internal static CharacterSheet Mira()
    {
        var sheet = new CharacterSheet
        {
            Id = "mira",
            Name = "Mira",
            SpeciesId = "human",
            BackgroundId = "acolyte",
            ClassId = "cleric",
            Size = Size.Medium,
            BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 12, Constitution: 14, Intelligence: 8, Wisdom: 15, Charisma: 13),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Wisdom] = 2, [Ability.Charisma] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "elvish"],
                ["species.human.skillful"] = ["Perception"],
                ["species.human.versatile"] = ["skilled"],
                ["feat.skilled.skills"] = ["Athletics", "Stealth", "Arcana"],
                ["class.cleric.skills"] = ["History", "Persuasion"],
                ["class.cleric.divineOrder"] = ["protector"],
                ["feat.magicInitiateCleric.ability"] = ["Wisdom"],
                ["feat.magicInitiateCleric.cantrips"] = ["guidance", "spare-the-dying"],
                ["feat.magicInitiateCleric.spell"] = ["bless"],
                ["class.cleric.cantrips"] = ["sacred-flame", "light", "thaumaturgy"],
                ["class.cleric.prepared"] = ["cure-wounds", "guiding-bolt", "healing-word", "shield-of-faith"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A"), Catalog);
    }

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction Cast(string spell, string target = "soi-même", string mode = "normal") =>
        GmAction.Create(Srd521GameRules.CastSpell, new { spell, target, mode });

    [Fact]
    public void Healing_WithAHigherLevelSlot_AsTheGmMode()
    {
        var mira = Character(Combat.FightSpellTests.MiraLevel3() with { CurrentHitPoints = 2 });

        var required = Assert.IsType<GmRollRequired>(mira.Apply(Cast("Soins", mode: "niveau 2")));
        Assert.Equal("Sort : Soins (emplacement du niveau 2)", required.Description.French);
        var resolution = mira.Roll(Cast("Soins", mode: "niveau 2"), new ScriptedRandomSource([1, 1, 1, 1]));

        Assert.StartsWith("Soins (emplacement du niveau 2) : 4d8 [1, 1, 1, 1] +3 +4 Disciple de la Vie = 11", resolution.Detail.French);
        Assert.Equal(1, mira.Sheet.ExpendedUses[CharacterStats.SpellSlotId(2)]);
        Assert.Contains("sort mineur", Assert.IsType<GmActionRejected>(mira.Apply(Cast("Lumière", "mon bâton", "niveau 2"))).Reason.French);
        Assert.IsType<GmActionRejected>(Character(Mira()).Apply(Cast("Soins", mode: "niveau 2"))); // no level 2 slot at level 1
    }

    [Fact]
    public void ACantrip_IsCastForFree_AndItsDescriptionGoesToTheGm()
    {
        var mira = Character(Mira());

        var applied = Assert.IsType<GmActionApplied>(mira.Apply(Cast("Lumière", "mon bâton")));

        Assert.Equal("Sort lancé : Lumière (sort mineur) sur mon bâton. L’objet diffuse une Lumière vive sur 6 m et une Lumière faible sur 6 m de plus (1 heure).",
            applied.Note.French);
        Assert.Contains("lumière vive dans un rayon de 6 m", applied.GmReport!.French);
        // Its object is the character's: the light is kept on the sheet (it lights the darkness, see LightTests).
        Assert.Contains("light", mira.Sheet.ActiveSpells);
    }

    [Fact]
    public void Guidance_AddsOneD4ToTheNextCheckOnly()
    {
        var mira = Character(Mira());
        mira.Apply(Cast("Guidance"));
        Assert.Contains("guidance", mira.Sheet.ActiveSpells);

        var check = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Perception", dc = 15, mode = "normal", reason = "fouiller" });
        var first = mira.Roll(check, new ScriptedRandomSource([3, 10]));
        Assert.Contains("+3 Assistance", first.Detail.French);
        Assert.DoesNotContain("guidance", mira.Sheet.ActiveSpells);

        var second = mira.Roll(check, new ScriptedRandomSource([10]));
        Assert.DoesNotContain("Assistance", second.Detail.French);
    }

    [Fact]
    public void CureWounds_IsRolledAfterConfirmation_AndSpendsASlot()
    {
        var mira = Character(Mira() with { CurrentHitPoints = 2 });

        var required = Assert.IsType<GmRollRequired>(mira.Apply(Cast("Soins")));
        Assert.Equal("Sort : Soins (emplacement du niveau 1)", required.Description.French);
        Assert.Equal(2, mira.Sheet.CurrentHitPoints); // nothing spent before the roll

        var resolution = mira.Roll(Cast("Soins"), new ScriptedRandomSource([4, 5]));
        Assert.Equal("Soins (emplacement du niveau 1) : 2d8 [4, 5] +3 = 12 → +8 PV (10/10).", resolution.Detail.French);
        Assert.Equal(1, mira.Sheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
    }

    [Fact]
    public void Bless_UsesTheFreeCastFirst_ThenSlots_UntilNoneIsLeft()
    {
        var mira = Character(Mira());

        mira.Apply(Cast("Bénédiction"));
        Assert.Equal(1, mira.Sheet.ExpendedUses[CharacterStats.FreeCastIdOf("bless")]);
        mira.Apply(Cast("Bénédiction"));
        mira.Apply(Cast("Bouclier de la foi"));
        Assert.Equal(2, mira.Sheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
        // Concentration: Shield of Faith ended Bless.
        Assert.Equal(["shield-of-faith"], mira.Sheet.ActiveSpells);

        var error = mira.Validate(Cast("Bless"));
        Assert.Equal("Plus d’emplacement de sort du niveau 1 pour lancer Bénédiction (repos nécessaire).", error!.French);

        var rested = Rests.LongRest(CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!).Sheet;
        Assert.DoesNotContain(rested.ExpendedUses, u => u.Value > 0);
        Assert.Empty(rested.ActiveSpells);
    }

    [Fact]
    public void ShieldOfFaith_AndMageArmor_ChangeTheArmorClass()
    {
        var mira = Character(Mira());
        int before = CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!.ArmorClass.Total;
        mira.Apply(Cast("Shield of Faith"));
        Assert.Equal(before + 2, CharacterEvaluator.Evaluate(mira.Sheet, Catalog).Stats!.ArmorClass.Total);

        var elora = Character(MagicTests.Elora());
        var applied = Assert.IsType<GmActionApplied>(elora.Apply(Cast("Armure du mage")));
        Assert.EndsWith("CA 15.", applied.Note.French); // 13 + DEX +2
        var rested = Rests.ShortRest(CharacterEvaluator.Evaluate(elora.Sheet, Catalog).Stats!, new ScriptedRandomSource([]));
        Assert.Contains("mage-armor", rested.Sheet.ActiveSpells); // 8 hours
    }

    [Fact]
    public void ARitual_NeedsNoSlot_AndTheWizardCastsItFromTheSpellbook()
    {
        var elora = Character(MagicTests.Elora().WithExpendedUse(CharacterStats.SpellSlotId(1), 2));

        // Detect Magic is in the spellbook but not prepared: only as a ritual.
        Assert.Contains("ne connaît pas ou n’a pas préparé", elora.Validate(Cast("Détection de la magie"))!.French);
        var applied = Assert.IsType<GmActionApplied>(elora.Apply(Cast("Détection de la magie", mode: "rituel")));
        Assert.Contains("rituel, sans emplacement", applied.Note.French);
    }

    [Fact]
    public void OffensiveSpells_AndReactions_AreRefusedOutsideAFight()
    {
        var elora = Character(MagicTests.Elora());

        Assert.Contains("start_combat", elora.Validate(Cast("Trait de feu", "le garde"))!.French);
        Assert.Contains("start_combat", elora.Validate(Cast("Mains brûlantes", "les gobelins"))!.French);
        Assert.Contains("Réaction", elora.Validate(Cast("Bouclier"))!.French);
        Assert.Contains("Sorts disponibles", elora.Validate(Cast("Soins"))!.French);
    }

    [Fact]
    public void Sleep_OnACreature_IsResolvedWithItsSave()
    {
        var elora = Character(MagicTests.Elora());

        Assert.IsType<GmRollRequired>(elora.Apply(Cast("Sommeil", "le garde")));
        var resolution = elora.Roll(Cast("Sommeil", "le garde"), new ScriptedRandomSource([7]));

        Assert.True(resolution.Success); // the spell takes effect
        Assert.Contains("jet de sauvegarde de Sagesse du garde : [7] contre DD 13 → ÉCHEC", resolution.Detail.French);
    }

    [Fact]
    public void Goodberry_GivesTenBerries()
    {
        var sheet = Mira() with { SpeciesId = "human" };
        sheet = sheet
            .WithChoice("species.human.versatile", ["magic-initiate-druid"])
            .WithChoice("feat.magicInitiateDruid.ability", ["Wisdom"])
            .WithChoice("feat.magicInitiateDruid.cantrips", ["druidcraft", "shillelagh"])
            .WithChoice("feat.magicInitiateDruid.spell", ["goodberry"]);
        var character = Character(sheet);

        character.Apply(Cast("Baies nourricières"));

        Assert.Equal(10, character.Sheet.Inventory.Single(e => e.ItemId == "goodberry").Quantity);
        Assert.Null(character.Validate(GmAction.Create(Srd521GameRules.TakeItem, new { item = "Goodberry", quantity = 1 })));
    }

    // ───── MissedIntent: a spell announced in the player's input but forgotten by the GM ─────

    [Theory]
    [InlineData("Je lance Bénédiction et je descends dans la crypte.")]
    [InlineData("je jette un sort de benediction puis j'avance")]
    [InlineData("I cast Bless and walk down into the crypt.")]
    public void ASpellAnnouncedWithAMove_ButNotCast_IsReported(string input)
    {
        var mira = Character(Mira());

        var missed = mira.MissedIntent(input, [GmAction.Create("change_location", new { location = "Crypte", description = "" })], []);

        Assert.NotNull(missed);
        Assert.Contains("« Bénédiction »", missed.French);
        Assert.Contains("cast_spell", missed.French);
    }

    [Fact]
    public void SleepingTakenAsAShortRest_IsReported()
    {
        var mira = Character(Mira());
        const string input = "Je panse mes blessures et je dors sur place jusqu'au matin.";

        var missed = mira.MissedIntent(input, [GmAction.Create("rest", new { kind = "court" })], []);

        Assert.Contains("une nuit de sommeil est un repos long", missed!.French);
        Assert.Null(mira.MissedIntent(input, [GmAction.Create("rest", new { kind = "long" })], []));
        Assert.Null(mira.MissedIntent("Je panse mes blessures une heure.", [GmAction.Create("rest", new { kind = "court" })], []));
    }

    [Theory]
    [InlineData("Je récupère un peu d'énergie avant de repartir.")]
    [InlineData("Je me repose contre le mur de la crypte.")]
    [InlineData("Je prends un peu de repos.")]
    [InlineData("Je panse mes blessures.")]
    [InlineData("I take a short rest by the fire.")]
    public void ARestNarratedWithoutTheRestField_IsReported(string input)
    {
        var mira = Character(Mira() with { CurrentHitPoints = 1 });

        var missed = mira.MissedIntent(input, [], []);

        Assert.StartsWith("le joueur se repose : choisis la valeur de « rest »", missed?.French);
        Assert.Null(mira.MissedIntent(input, [GmAction.Create("rest", new { kind = "court" })], []));
        Assert.Null(mira.MissedIntent(input, [], ["me reposer une heure"]));
        // Nothing to recover: no remark.
        Assert.Null(Character(Mira()).MissedIntent(input, [], []));
    }

    [Theory]
    [InlineData("Je mange un repas et je vais me coucher. Le lendemain, je vais voir le marchand.")]
    [InlineData("I eat and go to bed.")]
    public void ANightNarratedWithoutTheRestField_IsReported_EvenInFullHealth(string input)
    {
        var mira = Character(Mira());

        Assert.NotNull(mira.MissedIntent(input, [], []));
        Assert.Null(mira.MissedIntent(input, [GmAction.Create("rest", new { kind = "long" })], []));
        Assert.Null(mira.MissedIntent("Je bois une chope avant d'aller dormir.", [], []));
    }

    [Theory]
    [InlineData("Je repose le calice sur l'autel pour rendre le repos aux morts.")]
    [InlineData("Je lance Sommeil sur les gobelins.")]
    [InlineData("Je récupère le calice.")]
    [InlineData("I take the rest of the gold.")]
    public void NoRestAnnounced_IsNotReported(string input)
    {
        Assert.Null(Character(Mira() with { CurrentHitPoints = 1 }).MissedIntent(input, [], []));
    }

    [Fact]
    public void AfterALostFight_TheGmCannotAwardTheFoesXp()
    {
        var mira = Character(Mira());
        var award = GmAction.Create(Srd521GameRules.AwardXp, new { amount = 25, reason = "rat évité" });

        mira.FightLost([25]);

        Assert.Contains("vient de perdre ce combat", mira.Validate(award)!.French);
        // Refused once: if the GM insists, the award is deliberate.
        Assert.Null(mira.Validate(award));
        mira.FightLost([25, 50]);
        Assert.NotNull(mira.Validate(GmAction.Create(Srd521GameRules.AwardXp, new { amount = 75, reason = "x" })));
        mira.FightLost([25]);
        Assert.Null(mira.Validate(GmAction.Create(Srd521GameRules.AwardXp, new { amount = 100, reason = "quête" })));
    }

    [Fact]
    public void Downtime_IsALongRest()
    {
        var mira = Character(Mira() with { CurrentHitPoints = 1 });

        var note = mira.Group.Downtime();

        Assert.NotNull(note);
        Assert.True(mira.Sheet.CurrentHitPoints > 1);
        Assert.Null(Character(Mira() with { Dead = true }).Group.Downtime());
    }

    [Fact]
    public void ASpellCastByTheAnswer_OrLeftForLater_OrAFight_IsNotReported()
    {
        var mira = Character(Mira());
        const string input = "Je lance Bénédiction et je descends dans la crypte.";

        Assert.Null(mira.MissedIntent(input, [Cast("Bénédiction")], []));
        Assert.Null(mira.MissedIntent(input, [Cast("Bless")], []));
        Assert.Null(mira.MissedIntent(input, [], ["lancer bénédiction"]));
        Assert.Null(mira.MissedIntent(input, [GmAction.Create(Srd521GameRules.StartCombat, new { monster = "Gobelin", count = 1, distance = "proche" })], []));
    }

    [Theory]
    // No casting word: the name is an ordinary word here.
    [InlineData("Je me dirige vers la lumière.")]
    // A spell the character does not know.
    [InlineData("Je lance Armure du mage.")]
    // Part of a name only.
    [InlineData("Je lance un mot à Bob.")]
    public void NoKnownSpellAnnounced_IsNotReported(string input)
    {
        Assert.Null(Character(Mira()).MissedIntent(input, [], []));
    }

    [Fact]
    public void AnItemNamedAfterASpell_IsNotACasting()
    {
        var mira = Character(Mira());
        // Mira knows Cure Wounds (« Soins »): the same input with the spell itself is reported.
        Assert.NotNull(mira.MissedIntent("Je lance Soins puis je jette l'eau bénite sur le zombi.", [], []));

        Assert.Null(mira.MissedIntent("Je bois ma potion de soins puis je jette l'eau bénite sur le zombi.", [], []));
        Assert.Null(mira.MissedIntent("Je lance une fiole de soins à Bran.", [], []));
    }
}
