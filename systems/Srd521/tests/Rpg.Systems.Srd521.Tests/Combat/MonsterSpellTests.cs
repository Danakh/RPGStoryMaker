using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monsters casting the spells of their stat blocks (milestone 4): area saves with damage or a condition, Magic Missile,
/// healing and Spiritual Weapon as a Bonus Action, a monster's Concentration; and the French texts of traits the PDF
/// extraction had paired with the wrong English trait.
/// </summary>
public class MonsterSpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static IReadOnlyList<FightCompanion> Companions() =>
        [new("mira", SpellActionTests.Mira(), CompanionTactics.Parse("fighter")), new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))];

    private static MonsterSpellDefinition SpellOf(string monster, string spell) => Catalog.Monsters[monster].Spells.Single(s => s.Spell == spell);

    [Fact]
    public void TheBestiary_CastsTheseSpells()
    {
        var m = Catalog.Monsters;
        Assert.Equal(["entangle", "thunderwave", "moonbeam"], m["druid"].Spells.Select(s => s.Spell));
        var aid = SpellOf("priest", "healing-word");
        Assert.True(aid.BonusAction);
        Assert.Equal(("divine-aid", 3), (aid.Pool, aid.PerDay));
        var blessing = SpellOf("unicorn", "cure-wounds");
        Assert.True(blessing.OthersOnly && blessing.BonusAction);
        Assert.Equal(Rpg.Systems.Srd521.Abilities.Ability.Charisma, blessing.Ability);
        Assert.True(SpellOf("cultist-fanatic", "spiritual-weapon").BonusAction);
        Assert.Equal(4, SpellOf("night-hag", "magic-missile").Level);
        Assert.Equal(1, SpellOf("incubus", "hypnotic-pattern").PerDay);
    }

    [Fact]
    public void TraitTexts_PairTheFrenchAndEnglishOfTheSameTrait()
    {
        string Fr(string monster, string english) => Catalog.Monsters[monster].Traits.Single(t => t.Name.English == english).Name.French;
        Assert.Equal("Forme floue", Fr("steam-mephit", "Blurred Form"));
        Assert.Equal("Invisibilité", Fr("imp", "Invisibility"));
        Assert.Equal("Changement d’aspect", Fr("quasit", "Shape-Shift"));
        Assert.Equal("Perception du for intérieur", Fr("sprite", "Heart Sight"));
        Assert.Equal("Tactique de meute", Fr("lion", "Pack Tactics"));
        Assert.Equal("Résistance à la magie", Fr("dryad", "Magic Resistance"));
        Assert.Equal("Laideur effroyable", Fr("sea-hag", "Vile Appearance"));
        Assert.Equal("Absorption de la foudre", Fr("flesh-golem", "Lightning Absorption"));
        Assert.Equal("Pattes d’araignée", Fr("vampire-spawn", "Spider Climb"));
        Assert.Equal("Résistance légendaire (3/jour)", Fr("unicorn", "Legendary Resistance (3/Day)"));
        Assert.Equal("Pavois chatoyant", Fr("unicorn", "Shimmering Shield"));
        Assert.Equal("Sommeil (1/jour)", Fr("dust-mephit", "Sleep (1/Day)"));
        Assert.Equal("Souffle aveuglant", Catalog.Monsters["dust-mephit"].SaveAttacks.Single().Name.French);
        Assert.Equal("Coup de défense", Catalog.Monsters["wereboar"].Attacks.Single(a => a.Id == "gore").Name.French);
        Assert.DoesNotContain("Pirates", Catalog.Monsters["phase-spider"].Traits.Single(t => t.Name.English == "Ethereal Jaunt").Description.English);
        Assert.DoesNotContain("Actions Légendaires", Catalog.Monsters["unicorn"].Traits.Single(t => t.Name.English.StartsWith("Unicorn")).Description.French);
    }

    [Fact]
    public void ADruidsThunderwave_StrikesEveryoneInMelee_HalfOnASuccess()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("druid", 1, CombatRange.Melee)], new SeededRandomSource(3), companions: Companions());
        var druid = fight.Enemies[0];
        fight.MonsterCastSpell(druid, SpellOf("druid", "thunderwave"), fight.Player);
        var log = Text(fight);
        Assert.Contains("Druide lance Vague tonnante sur Thorin.", log);
        Assert.Contains("Druide — Vague tonnante : Thorin, Mira, Pip.", log);
        Assert.All(fight.Party, p => Assert.True(p.HitPoints < p.MaxHitPoints, log));
        Assert.Equal(1, fight.Save().Combatants.Single(c => c.Id == druid.Id).SpellsCast["thunderwave"]);
    }

    [Fact]
    public void ADruidsEntangle_LastsWhileItConcentrates_AndEndsWithItsNextConcentrationSpell()
    {
        int entangled = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("druid", 1, CombatRange.Near)], new SeededRandomSource(seed), companions: Companions());
            var druid = fight.Enemies[0];
            fight.MonsterCastSpell(druid, SpellOf("druid", "entangle"), fight.Player);
            if (!fight.Party.Any(p => p.Conditions.Has(Condition.Restrained)))
                continue;
            entangled++;
            // Saved with the fight: the druid concentrates, the restrained characters are held by its spell.
            var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(seed));
            var state = restored.Save();
            Assert.Equal("entangle", state.Combatants.Single(c => c.Id == druid.Id).Concentration);
            Assert.Contains(state.Combatants, c => c.ConcentrationBy == druid.Id && c.SpellConditions.Contains(nameof(Condition.Restrained)));
            // A monster that keeps a Concentration spell doesn't cast another…
            Assert.NotEqual("moonbeam", restored.BestMonsterSpell(restored.Enemies[0], [.. restored.Party], restored.Player, 0)?.Spell.Spell);
            // …and casting one ends the first.
            restored.MonsterCastSpell(restored.Enemies[0], SpellOf("druid", "moonbeam"), restored.Player);
            Assert.Contains("Druide perd sa concentration (nouveau sort : Rayon de lune) : Enchevêtrement prend fin.", Text(restored));
            Assert.DoesNotContain(restored.Party, p => p.Conditions.Has(Condition.Restrained));
        }
        Assert.True(entangled > 0);
    }

    [Fact]
    public void AMonstersConcentration_EndsWhenItIsOutOfTheFight()
    {
        int ended = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("druid", 1, CombatRange.Near)], new SeededRandomSource(seed), companions: Companions());
            fight.MonsterCastSpell(fight.Enemies[0], SpellOf("druid", "entangle"), fight.Player);
            if (!fight.Party.Any(p => p.Conditions.Has(Condition.Restrained)))
                continue;
            // The druid at 1 Hit Point: the first hit puts it out of the fight, and its spell ends.
            var state = fight.Save();
            var weak = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.Id == fight.Enemies[0].Id ? c with { HitPoints = 1 } : c)] }, new SeededRandomSource(seed));
            CombatTactics.AutoResolve(weak);
            var log = Text(weak);
            if (weak.Outcome != CombatOutcome.Victory)
                continue;
            ended++;
            Assert.True(log.Contains("Druide perd sa concentration (hors de combat) : Enchevêtrement prend fin.") || log.Contains("n’a plus l’état Entravé"), log);
            Assert.DoesNotContain(weak.Party, p => p.Conditions.Has(Condition.Restrained));
        }
        Assert.True(ended > 0);
    }

    [Fact]
    public void APriest_HealsABloodiedAlly_WithDivineAid()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("priest", 1, CombatRange.Near), new EnemyGroup("bandit", 1, CombatRange.Melee)], new SeededRandomSource(5), companions: Companions());
        var state = fight.Save();
        var bandit = fight.Enemies.Single(e => e.Id.StartsWith("bandit"));
        var priestId = fight.Enemies.Single(e => e.Id.StartsWith("priest")).Id;
        // The bandit at 1 Hit Point (Bloodied), the priest's Bonus Action unused.
        var wounded = Fight.Restore(Catalog, state with
        {
            Combatants = [.. state.Combatants.Select(c => c.Id == bandit.Id ? c with { HitPoints = 1, Dead = false } : c.Id == priestId ? c with { BonusActionUsed = false } : c)],
        }, new SeededRandomSource(5));
        var priest = wounded.Enemies.Single(e => e.Id == priestId);
        CombatTactics.PlayMonsterTurn(wounded, priest);
        var log = Text(wounded);
        Assert.True(log.Contains("Prêtre lance Mot de guérison sur Bandit (action Bonus)."), log);
        Assert.True(wounded.Enemies.Single(e => e.Id.StartsWith("bandit")).HitPoints > 1, log);
        Assert.Equal(1, wounded.Save().Combatants.Single(c => c.Id == priest.Id).SpellsCast["pool:divine-aid"]);
    }

    [Fact]
    public void ACultistsSpiritualWeapon_StrikesAgainAsABonusActionOnLaterTurns()
    {
        int struck = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("cultist-fanatic", 1, CombatRange.Near)], new SeededRandomSource(seed), companions: Companions());
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            if (!log.Contains("Fanatique de secte lance Arme spirituelle sur"))
                continue;
            if (log.Contains("Fanatique de secte : Arme spirituelle attaque de nouveau (action Bonus)."))
                struck++;
        }
        Assert.True(struck > 0);
    }

    [Fact]
    public void ANightHag_ThrowsMagicMissile_AtTheLevel4Version()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("night-hag", 1, CombatRange.Far)], new SeededRandomSource(2));
        var hag = fight.Enemies[0];
        var chosen = fight.BestMonsterSpell(hag, [fight.Player], fight.Player, 0);
        Assert.Equal("magic-missile", chosen?.Spell.Spell);
        int before = fight.Player.HitPoints;
        fight.MonsterCastSpell(hag, chosen!.Value.Spell, fight.Player);
        var log = Text(fight);
        // Six darts of 1d4 + 1 that hit automatically.
        Assert.Equal(6, log.Split("1d4+1[").Length - 1);
        Assert.InRange(before - fight.Player.HitPoints, Math.Min(before, 12), Math.Min(before, 30));
    }
}
