using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monsters casting the spells of their stat blocks: area saves with damage or a condition, Magic Missile,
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
        // It opens with Phantasmal Killer (a limited spell that hinders), then throws its darts.
        Assert.Equal("phantasmal-killer", fight.BestMonsterSpell(hag, [fight.Player], fight.Player, 0)?.Spell.Spell);
        int before = fight.Player.HitPoints;
        fight.MonsterCastSpell(hag, SpellOf("night-hag", "magic-missile"), fight.Player);
        var log = Text(fight);
        // Six darts of 1d4 + 1 that hit automatically.
        Assert.Equal(6, log.Split("1d4+1[").Length - 1);
        Assert.InRange(before - fight.Player.HitPoints, Math.Min(before, 12), Math.Min(before, 30));
    }

    [Fact]
    public void TheBestiary_CastsSleepInvisibilitySpiritGuardiansBlessAndSanctuary()
    {
        Assert.Equal(1, SpellOf("dust-mephit", "sleep").PerDay);
        Assert.Equal((15, 1), (SpellOf("couatl", "sleep").Dc, SpellOf("couatl", "sleep").PerDay));
        foreach (var monster in new[] { "imp", "quasit", "sprite", "green-hag" })
            Assert.Null(SpellOf(monster, "invisibility").PerDay);
        Assert.Equal((3, 1), (SpellOf("priest", "spirit-guardians").Level, SpellOf("priest", "spirit-guardians").PerDay));
        foreach (var (monster, spell) in new[] { ("priest", "bless"), ("priest-acolyte", "bless"), ("priest-acolyte", "sanctuary"), ("couatl", "bless"), ("couatl", "sanctuary") })
        {
            Assert.True(SpellOf(monster, spell).BonusAction);
            Assert.Equal("divine-aid", SpellOf(monster, spell).Pool);
        }
    }

    /// <summary>Whether a monster already acted before the player character's first turn (the test then tries another seed).</summary>
    private static bool MonstersActed(Fight fight) =>
        fight.IsOver || fight.Round > 1 || fight.Current != fight.Player || fight.Enemies.Any(e => e.ActionUsed || e.BonusActionUsed) || fight.Party.Any(p => p.HitPoints < p.MaxHitPoints);

    [Fact]
    public void ADustMephitsSleep_PutsCharactersToSleep_UntilItsConcentrationEnds()
    {
        int slept = 0, ended = 0;
        for (ulong seed = 1; seed <= 60 && ended < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("dust-mephit", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: Companions());
            if (MonstersActed(fight))
                continue;
            var mephit = fight.Enemies[0];
            var chosen = fight.BestMonsterSpell(mephit, [.. fight.Party], fight.Player, 100);
            Assert.Equal("sleep", chosen?.Spell.Spell);
            fight.MonsterCastSpell(mephit, chosen!.Value.Spell, chosen.Value.Target);
            var state = fight.Save();
            var asleep = state.Combatants.Where(c => c.SleepStage > 0).ToList();
            if (asleep.Count == 0)
                continue;
            slept++;
            Assert.Equal("sleep", state.Combatants.Single(c => c.Id == mephit.Id).Concentration);
            Assert.All(asleep, c => Assert.Equal(mephit.Id, c.ConcentrationBy));
            Assert.All(fight.Party.Where(p => asleep.Any(a => a.Id == p.Id)), p => Assert.True(p.Conditions.Has(Condition.Incapacitated)));
            // The mephit at 1 Hit Point: once it is out of the fight, nobody sleeps any more, and no sheet keeps the spell's conditions.
            var weak = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.Id == mephit.Id ? c with { HitPoints = 1 } : c)] }, new SeededRandomSource(seed));
            CombatTactics.AutoResolve(weak);
            if (weak.Outcome != CombatOutcome.Victory)
                continue;
            ended++;
            Assert.DoesNotContain(weak.Save().Combatants, c => c.SleepStage > 0);
            Assert.All(weak.Party.Where(p => p.HitPoints > 0), p => Assert.False(weak.ResultingSheetOf(p).Conditions.Has(Condition.Unconscious), Text(weak)));
        }
        Assert.True(slept > 0 && ended > 0);
    }

    [Fact]
    public void ASleeper_IsShakenAwake_ByAMemberOfThePartyWithinReach()
    {
        int woken = 0;
        for (ulong seed = 1; seed <= 80 && woken < 2; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("dust-mephit", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: Companions());
            if (MonstersActed(fight))
                continue;
            var mephit = fight.Enemies[0];
            var chosen = fight.BestMonsterSpell(mephit, [.. fight.Party], fight.Player, 100);
            fight.MonsterCastSpell(mephit, chosen!.Value.Spell, chosen.Value.Target);
            if (fight.Player.Incapacitated || fight.Companions.FirstOrDefault(c => fight.Save().Combatants.Single(s => s.Id == c.Id).SleepStage > 0) is not { } sleeper)
                continue;
            woken++;
            Assert.Contains(sleeper, fight.Wakeable);
            Assert.True(FightCommands.Execute(fight, "réveiller " + sleeper.Name.French));
            Assert.False(sleeper.Incapacitated, Text(fight));
            Assert.Contains($"Thorin secoue {sleeper.Name.French} pour le tirer du sommeil magique (action).", Text(fight));
            Assert.True(fight.Player.ActionUsed);
            Assert.Empty(fight.Wakeable);
        }
        Assert.True(woken > 0);
    }

    [Fact]
    public void Sleep_CantPutAnElfToSleep()
    {
        int tried = 0;
        for (ulong seed = 1; seed <= 40 && tried < 3; seed++)
        {
            var fight = Fight.Start(Catalog, MagicTests.Elora(), [new EnemyGroup("couatl", 1, CombatRange.Near)], new SeededRandomSource(seed));
            if (MonstersActed(fight))
                continue;
            tried++;
            Assert.NotEqual("sleep", fight.BestMonsterSpell(fight.Enemies[0], [fight.Player], fight.Player, 100)?.Spell.Spell);
            fight.MonsterCastSpell(fight.Enemies[0], SpellOf("couatl", "sleep"), fight.Player);
            Assert.True(Text(fight).Contains("Elora ne peut pas être endormi par la magie."), Text(fight));
            Assert.False(fight.Player.Conditions.Has(Condition.Incapacitated));
        }
        Assert.True(tried > 0);
    }

    [Fact]
    public void AnImp_TurnsInvisibleOutOfReach_AndItsAttackRollEndsTheSpell()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("imp", 1, CombatRange.Far)], new SeededRandomSource(1));
        var imp = fight.Enemies[0];
        if (!MonstersActed(fight))
        {
            Assert.Equal("invisibility", fight.BestMonsterSpell(imp, [fight.Player], fight.Player, 0)?.Spell.Spell);
            Assert.Null(fight.BestMonsterSpell(imp, [fight.Player], fight.Player, 5));
        }
        int ended = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var played = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("imp", 1, CombatRange.Far)], new SeededRandomSource(seed));
            CombatTactics.AutoResolve(played);
            var log = Text(played);
            if (!log.Contains("Diablotin lance Invisibilité."))
                continue;
            Assert.Contains("Diablotin devient Invisible (Concentration)", log);
            if (log.Contains("Invisibilité de Diablotin prend fin (jet d’attaque)."))
                ended++;
        }
        Assert.True(ended > 0);
    }

    [Fact]
    public void APriestsSpiritGuardians_StrikeThoseInMelee_AndHalveTheirSpeed()
    {
        int cast = 0;
        for (ulong seed = 1; seed <= 40 && cast < 3; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("priest", 1, CombatRange.Melee)], new SeededRandomSource(seed), companions: Companions());
            if (MonstersActed(fight))
                continue;
            cast++;
            var priest = fight.Enemies[0];
            var chosen = fight.BestMonsterSpell(priest, [.. fight.Party], fight.Player, 15);
            Assert.Equal("spirit-guardians", chosen?.Spell.Spell);
            int speed = fight.Speed(fight.Player);
            fight.MonsterCastSpell(priest, chosen!.Value.Spell, priest);
            var log = Text(fight);
            Assert.Contains("Prêtre lance Esprits gardiens.", log);
            Assert.Equal(fight.Party.Count(), log.Split("(Esprits gardiens)").Length - 1);
            Assert.All(fight.Party, p => Assert.True(fight.InMonsterSpiritGuardians(p)));
            Assert.Equal(speed / 2, fight.Speed(fight.Player));
            Assert.Equal("spirit-guardians", fight.Save().Combatants.Single(c => c.Id == priest.Id).Concentration);
        }
        Assert.True(cast > 0);
    }

    [Fact]
    public void AnAcolyte_BlessesItsAllies_BeforeAttacking()
    {
        int blessed = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("priest-acolyte", 1, CombatRange.Near), new EnemyGroup("bandit", 2, CombatRange.Melee)], new SeededRandomSource(seed));
            CombatTactics.AutoResolve(fight);
            var log = Text(fight);
            if (!log.Contains("Acolyte lance Bénédiction (action Bonus)."))
                continue;
            blessed++;
            Assert.Contains("+1d4 aux jets d’attaque et de sauvegarde (Concentration).", log);
            Assert.DoesNotContain("Acolyte lance Mot de guérison", log);
        }
        Assert.True(blessed > 0);
    }

    [Fact]
    public void ACouatlsSanctuary_MayStopTheAttack_AndEndsWhenItAttacks()
    {
        int stopped = 0, ended = 0;
        for (ulong seed = 1; seed <= 40 && (stopped == 0 || ended == 0); seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("couatl", 1, CombatRange.Melee)], new SeededRandomSource(seed));
            if (MonstersActed(fight))
                continue;
            var couatl = fight.Enemies[0];
            fight.MonsterCastSpell(couatl, SpellOf("couatl", "sanctuary"), couatl);
            var state = fight.Save();
            Assert.Equal(15, state.Combatants.Single(c => c.Id == couatl.Id).SanctuaryDc);
            // Thorin attacks: a failed Wisdom save (DC 15) loses the attack.
            var tried = Fight.Restore(Catalog, state, new SeededRandomSource(seed));
            tried.Attack(tried.AttacksOf(tried.Player)[0].Id, tried.Enemies[0].Id);
            if (Text(tried).Contains("l’attaque ou le sort est perdu"))
                stopped++;
            // When the couatl attacks, its Sanctuary ends.
            CombatTactics.AutoResolve(tried);
            if (Text(tried).Contains("Sanctuaire de Couatl prend fin"))
                ended++;
        }
        Assert.True(stopped > 0 && ended > 0);
    }

    /// <summary>A fight against a priest and a bandit, with the bandit's saved state changed by <paramref name="bandit"/>.</summary>
    private static Fight PriestAndBandit(CharacterSheet hero, Func<CombatantState, CombatantState> bandit, ulong seed = 1, CombatRange priestAt = CombatRange.Melee)
    {
        var fight = Fight.Start(Catalog, hero, [new EnemyGroup("priest", 1, priestAt), new EnemyGroup("bandit", 1, CombatRange.Melee)], new SeededRandomSource(seed));
        var state = fight.Save();
        return Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.MonsterId == "bandit" ? bandit(c) : c)] }, new SeededRandomSource(seed));
    }

    [Fact]
    public void APriest_EndsAnAllysParalysis_WithLesserRestoration()
    {
        var fight = PriestAndBandit(FightTests.Thorin(), c => c with { Conditions = [Condition.Paralyzed] });
        var priest = fight.Enemies.Single(e => e.Monster!.Id == "priest");
        var bandit = fight.Enemies.Single(e => e.Monster!.Id == "bandit");
        CombatTactics.PlayMonsterTurn(fight, priest);
        Assert.False(bandit.Conditions.Has(Condition.Paralyzed), Text(fight));
        Assert.Contains("Prêtre lance Restauration partielle sur Bandit (action Bonus).", Text(fight));
    }

    [Fact]
    public void APriest_DispelsTheConcentrationSpellHoldingAnAlly()
    {
        var mira = SpellActionTests.Mira() with { ActiveSpells = ["bless"] };
        // The priest far away: its Spirit Guardians reach nobody.
        var fight = PriestAndBandit(mira, c => c with { ConcentrationBy = "pc" }, priestAt: CombatRange.Far);
        Assert.Equal(fight.Player, fight.Current);
        fight.EndTurn();
        Assert.True(Text(fight).Contains("Prêtre lance Dissipation de la magie sur Bandit (action Bonus)."), Text(fight));
        Assert.DoesNotContain("bless", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void DispelMagic_EndsTheBlessOnAMonster()
    {
        var cleric = Builds.AtLevel(Pregenerated.OfClass("cleric")!, 5, Catalog);
        var prepared = cleric.Choices["class.cleric.prepared5"];
        cleric = cleric with { Choices = new Dictionary<string, IReadOnlyList<string>>(cleric.Choices) { ["class.cleric.prepared5"] = prepared.Contains("dispel-magic") ? prepared : [.. prepared.Skip(1), "dispel-magic"] } };
        var fight = PriestAndBandit(cleric, c => c with { BlessedBy = "x" }, seed: 3);
        while (fight.Current != fight.Player)
            CombatTactics.PlayMonsterTurn(fight, fight.Current);
        var bandit = fight.Enemies.Single(e => e.Monster!.Id == "bandit");
        FightCommands.Execute(fight, $"sort dissipation de la magie {fight.Enemies.ToList().IndexOf(bandit) + 1}");
        Assert.Contains("Bénédiction prend fin sur Bandit.", Text(fight));
    }

    // ───────────── Spells of levels 6 to 9, rays, lingering areas, Misty Step ─────────────

    [Fact]
    public void TheBestiary_CastsItsHighLevelSpells()
    {
        Assert.Equal(7, SpellOf("efreeti", "wall-of-fire").Level);
        Assert.Equal(["dispel-magic", "harm", "insect-plague"], Catalog.Monsters["mummy-lord"].Spells.Select(s => s.Spell));
        Assert.Equal(1, SpellOf("glabrezu", "power-word-stun").PerDay);
        Assert.Equal(6, SpellOf("ancient-red-dragon", "fireball").Level);
        Assert.All(new[] { "mage", "archmage", "cloud-giant" }, m => Assert.True(SpellOf(m, "misty-step").BonusAction));
        // What the monster path plays, the content validator accepts; a monster lays no Grease, nor Misty Steps with its action.
        Assert.True(Fight.MonsterCastable(Catalog.Spells["harm"], bonusAction: false));
        Assert.True(Fight.MonsterCastable(Catalog.Spells["scorching-ray"], bonusAction: false));
        Assert.False(Fight.MonsterCastable(Catalog.Spells["grease"], bonusAction: false));
        Assert.False(Fight.MonsterCastable(Catalog.Spells["misty-step"], bonusAction: false));
        Assert.False(Fight.MonsterCastable(Catalog.Spells["heal"], bonusAction: false));
    }

    [Fact]
    public void AMonstersScorchingRay_ThrowsOneAttackPerRay()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mage", 1, CombatRange.Near)], new SeededRandomSource(1));
        // Level 3: one ray more than the three of level 2.
        fight.MonsterCastSpell(fight.Enemies[0], new MonsterSpellDefinition("scorching-ray", 3, 14, 6) { Ability = Rpg.Systems.Srd521.Abilities.Ability.Intelligence }, fight.Player);
        var rays = fight.Log.Count(e => e.Text.French.Contains("Rayon ardent") && !e.Text.French.Contains(" lance "));
        Assert.True(rays >= 4 || fight.Player.IsDown, Text(fight));
    }

    [Fact]
    public void AMonstersGuidingBolt_GivesAdvantageToTheNextAttack()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mage", 1, CombatRange.Near)], new SeededRandomSource(3));
        // With the mage's Spellcasting (Intelligence, +6 to hit): a seed where the bolt hits.
        fight.MonsterCastSpell(fight.Enemies[0], new MonsterSpellDefinition("guiding-bolt", 1, 14, 6) { Ability = Rpg.Systems.Srd521.Abilities.Ability.Intelligence }, fight.Player);
        Assert.True(fight.Player.IsDown || Text(fight).Contains("la prochaine attaque contre Thorin a l’Avantage"), Text(fight));
    }

    [Fact]
    public void AnEfreetisWallOfFire_StaysAtItsDistance_AndBurnsTheCharacterEndingItsTurnThere()
    {
        var hero = Builds.AtLevel(Pregenerated.OfClass("fighter")!, 15, Catalog);
        var fight = Fight.Start(Catalog, hero, [new EnemyGroup("efreeti", 1, CombatRange.Near)], new SeededRandomSource(4));
        while (fight.Current != fight.Player)
            CombatTactics.PlayMonsterTurn(fight, fight.Current);
        var efreeti = fight.Enemies[0];
        fight.MonsterCastSpell(efreeti, SpellOf("efreeti", "wall-of-fire"), fight.Player);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal((efreeti.Id, CombatRange.Near, "8d8"), (area.CasterId, area.Band, area.Damage));
        Assert.Equal(area, Assert.Single(Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(4)).LingeringAreas));
        int saves = fight.Log.Count(e => e.Text.French.StartsWith("  Mur de feu : "));
        fight.EndTurn();
        Assert.Equal(saves + 1, fight.Log.Count(e => e.Text.French.StartsWith("  Mur de feu : ")));
    }

    [Fact]
    public void AMummyLordsHarm_LowersTheHitPointMaximumOfACharacter_UntilALongRest()
    {
        bool reduced = false;
        for (ulong seed = 1; seed <= 20 && !reduced; seed++)
        {
            var hero = Builds.AtLevel(Pregenerated.OfClass("wizard")!, 15, Catalog);
            var fight = Fight.Start(Catalog, hero, [new EnemyGroup("mummy-lord", 1, CombatRange.Near)], new SeededRandomSource(seed));
            int maximum = fight.Player.MaxHitPoints;
            fight.MonsterCastSpell(fight.Enemies[0], SpellOf("mummy-lord", "harm"), fight.Player);
            if (fight.Player.MaxHitPoints == maximum)
                continue;
            reduced = true;
            Assert.Contains("Contamination", Text(fight));
            Assert.Equal(maximum - fight.Player.MaxHitPoints, fight.ResultingSheet.HitPointMaximumReduction);
        }
        Assert.True(reduced);
    }

    [Fact]
    public void AGlabrezusPowerWordStun_StunsACharacterWith150HitPointsOrFewer()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("glabrezu", 1, CombatRange.Near)], new SeededRandomSource(1));
        var glabrezu = fight.Enemies[0];
        Assert.Equal((SpellOf("glabrezu", "power-word-stun"), fight.Player),
            fight.BestMonsterSpell(glabrezu, [fight.Player], fight.Player, planScore: 100));
        fight.MonsterCastSpell(glabrezu, SpellOf("glabrezu", "power-word-stun"), fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Stunned), Text(fight));
    }

    [Fact]
    public void ABloodiedMage_MistySteps_OutOfMelee()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mage", 1, CombatRange.Melee)], new SeededRandomSource(1));
        var state = fight.Save();
        fight = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.MonsterId == "mage" ? c with { HitPoints = 10 } : c)] }, new SeededRandomSource(1));
        var mage = fight.Enemies[0];
        Assert.True(fight.MonsterOpeningSpell(mage));
        Assert.Contains("Mage lance Foulée brumeuse (action Bonus).", Text(fight));
        Assert.Equal(30, fight.Distance(fight.Player, mage));
    }

    [Fact]
    public void AGlabrezu_DispelsTheSpellParalyzingAnAlly_WithItsAction()
    {
        var mira = SpellActionTests.Mira() with { ActiveSpells = ["bless"] };
        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("glabrezu", 1, CombatRange.Far), new EnemyGroup("bandit", 1, CombatRange.Melee)], new SeededRandomSource(1));
        var state = fight.Save();
        fight = Fight.Restore(Catalog, state with { Combatants = [.. state.Combatants.Select(c => c.MonsterId == "bandit" ? c with { Conditions = [Condition.Paralyzed], ConcentrationBy = "pc" } : c)] },
            new SeededRandomSource(1));
        var glabrezu = fight.Enemies.Single(e => e.Monster!.Id == "glabrezu");
        var bandit = fight.Enemies.Single(e => e.Monster!.Id == "bandit");
        Assert.Equal((SpellOf("glabrezu", "dispel-magic"), bandit), fight.BestMonsterSpell(glabrezu, [fight.Player], fight.Player, planScore: 100));
    }

    // ───────────── Protective Magic: Shield and Counterspell ─────────────

    /// <summary>A fight against a mage where the player character plays first.</summary>
    private static Fight AgainstAMage(CharacterSheet hero, ulong seed)
    {
        var fight = Fight.Start(Catalog, hero, [new EnemyGroup("mage", 1, CombatRange.Melee)], new SeededRandomSource(seed));
        while (fight.Current != fight.Player && !fight.IsOver)
            CombatTactics.PlayMonsterTurn(fight, fight.Current);
        return fight;
    }

    [Fact]
    public void AMagesShield_TurnsAHitIntoAMiss_ThreeTimesADay()
    {
        Assert.Equal((14, 3), Catalog.Monsters["mage"].Traits.OfType<ProtectiveMagicTrait>().Select(t => (t.Dc, t.PerDay!.Value)).Single());
        Assert.Null(Catalog.Monsters["lich"].Traits.OfType<ProtectiveMagicTrait>().Single().PerDay);
        bool shielded = false;
        for (ulong seed = 1; seed <= 40 && !shielded; seed++)
        {
            var fight = AgainstAMage(FightTests.Thorin(), seed);
            var mage = fight.Enemies[0];
            fight.Attack(fight.AttacksOf(fight.Player)[0].Id, mage.Id);
            if (!Text(fight).Contains("lance Bouclier (Magie protectrice (3/jour), Réaction)"))
                continue;
            shielded = true;
            Assert.Contains("→ raté", Text(fight));
            Assert.Equal(1, fight.Save().Combatants.Single(c => c.Id == mage.Id).SpellsCast["trait:protective-magic"]);
        }
        Assert.True(shielded);
    }

    [Fact]
    public void AMagesCounterspell_DissipatesASpell_WithoutSpendingItsSlot()
    {
        bool countered = false, resisted = false;
        for (ulong seed = 1; seed <= 40 && !(countered && resisted); seed++)
        {
            var fight = AgainstAMage(FightSpellTests.MiraLevel3(), seed);
            if (fight.IsOver || fight.Player.IsDown)
                continue;
            var mage = fight.Enemies[0];
            fight.CastSpell("guiding-bolt", mage.Id, 2);
            var log = Text(fight);
            Assert.Contains("Mage lance Contresort contre Rayon traçant de Mira", log);
            bool spent = fight.ResultingSheet.ExpendedUses.ContainsKey(CharacterStats.SpellSlotId(2));
            if (log.Contains("Rayon traçant se dissipe sans effet"))
            {
                countered = true;
                Assert.False(spent, log);
                Assert.DoesNotContain("Mira lance Rayon traçant", log);
            }
            else
            {
                resisted = true;
                Assert.True(spent, log);
            }
        }
        Assert.True(countered && resisted);
    }
}
