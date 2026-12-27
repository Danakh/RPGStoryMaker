using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

public class CharacterTests
{
    /// <summary>Every figure of the sheet says how it is worked out, and the sum is right for every pregenerated character.</summary>
    [Fact]
    public void TheSheet_ExplainsItsFigures_AndTheSumsAreRight()
    {
        foreach (var sheet in Pregenerated.All)
        {
            var view = new HitloawCharacter(sheet).View();
            Assert.All(view.Gauges, g => Assert.NotNull(g.Hint));
            Assert.All(view.Stats.Concat(view.Sections[0].Entries), e => Assert.NotNull(e.Hint));
            var sums = view.Gauges.Take(2).Select(g => (Total: g.Maximum.ToString(), Hint: g.Hint!))
                .Concat(view.Stats.Where(s => s.Label[Language.English] is "Accuracy" or "Evasion").Concat(view.Sections[0].Entries).Select(e => (Total: e.Value[Language.English], Hint: e.Hint!)));
            foreach (var (total, hint) in sums)
            {
                string line = hint[Language.English].Split('\n')[^1];
                Assert.StartsWith($"{total} = ", line);
                int sum = line.Split(" = ")[1].Replace(" − ", " + -").Split(" + ")
                    .Sum(part => int.Parse(part.Split(' ')[0]));
                Assert.Equal(total, sum.ToString());
            }
        }
    }

    private static HitloawCharacter Character(string name) => new(Pregenerated.All.Single(c => c.Name == name));

    private static GmAction Action(string type, object parameters) => GmAction.Create(type, parameters);

    [Fact]
    public void Pregenerated_SpentTheirMoney_AndWearWhatTheyBought()
    {
        Assert.All(Pregenerated.All, sheet =>
        {
            Assert.True(sheet.Money >= 0, sheet.Name);
            Assert.NotEqual("club", sheet.Weapon?.Id);
            Assert.Equal(5, sheet.Level);
        });
    }

    [Fact]
    public void Creation_AsksEveryQuestion_ThenSavesANative()
    {
        var store = new CharacterStore(new MemoryDocumentStore());
        var answers = new List<IReadOnlyList<string>>();
        string[][] given = [["Élise"], ["native"], ["human"], ["0", "1", "1", "1", "0", "0"], ["villager"], ["farming"]];
        foreach (var answer in given)
        {
            Assert.NotNull(store.Creator.Next(answers).Question);
            answers.Add(answer);
        }
        var end = store.Creator.Next(answers);
        Assert.Null(end.Question);
        Assert.NotNull(end.Preview);

        var created = store.Creator.Create(answers);
        var sheet = store.Repository.Find("elise");
        Assert.Equal(created.Id, sheet.Id);
        // Every attribute starts at 3 (RULES.md, 3): +1 SPI for a Human, +1 per point.
        Assert.Equal(3, sheet.Attributes[Stat.Str]);
        Assert.Equal(4, sheet.Attributes[Stat.Spi]);
        Assert.Equal(4, sheet.Attributes[Stat.Vit]);
        Assert.Equal(3, sheet.Attributes[Stat.Int]);
        Assert.Equal(10 * Terms.CopperPerSilver, sheet.Money);
        Assert.NotEqual(store.Creator.Create(answers).Id, created.Id);
        var character = new HitloawCharacter(sheet);
        Assert.Contains("Origin: Native of this world; their parents' trade: Farming", character.Describe()[Language.English]);
        _ = new HitloawParty(new Party(character));
        Assert.False(character.Sheet.Isekai);
    }

    /// <summary>The character of these answers, asked question by question to the end.</summary>
    private static HitloawCharacter Created(params string[][] answers)
    {
        var store = new CharacterStore(new MemoryDocumentStore());
        for (int i = 0; i < answers.Length; i++)
            Assert.Equal((i, null), (store.Creator.Next(answers[..i]).AnswerIndex, store.Creator.Next(answers[..i]).Error));
        return (HitloawCharacter)store.Load(store.Creator.Create(answers).Id);
    }

    [Fact]
    public void Creation_ProposesTheTransported_First_AndWarnsOfTheSummoned()
    {
        var ways = new CharacterStore(new MemoryDocumentStore()).Creator.Next([["Ren"], ["isekai"]]).Question!;
        Assert.Equal("transported", ways.Default);
        Assert.Equal("transported", ways.Options[0].Id);
        Assert.Contains("dedicated campaign", ways.Options.Single(o => o.Id == "summoned").Description!.English);
    }

    [Theory]
    [InlineData("transported", "A clearing at dawn")]
    [InlineData("summoned", "A queen, against the dragon")]
    public void AHeroBroughtFromOurWorld_IsALevelOneHumanWithoutFamily(string way, string detail)
    {
        var hero = Created(["Ren"], ["isekai"], [way], [detail], ["1", "1", "1", "0", "0", "0"]);
        Assert.Equal(("human", "villager", 1, (string?)null), (hero.Sheet.Species, hero.Sheet.ActiveJob, hero.Sheet.Level, hero.Sheet.Trade));
        Assert.Equal(detail, hero.Origin?.Detail);
        var session = GameSession.Create("t", "T", HitloawGameRules.Instance, hero, Language.English, 1, "A town.");
        Assert.Contains($"\"{detail}\"", GmPrompts.System(session, HitloawGameRules.Instance, hero, []));
        _ = new HitloawParty(new Party(hero));
        Assert.True(hero.Sheet.Isekai);
    }

    [Fact]
    public void AReincarnatedHero_StartsLikeANative_WithBonusPoints()
    {
        var villager = Created(["Ren"], ["isekai"], ["reincarnated"], ["dwarf"], ["1", "1", "1", "0", "0", "0"], ["villager"], ["forge"]);
        Assert.Equal(("dwarf", "villager", 5, "forge"), (villager.Sheet.Species, villager.Sheet.ActiveJob, villager.Sheet.Level, villager.Sheet.Trade));
        Assert.Equal(3, villager.Stats.Aptitude("forge"));

        var explorer = Created(["Ren"], ["isekai"], ["reincarnated"], ["dwarf"], ["1", "1", "1", "0", "0", "0"], ["explorer"], ["forge"]);
        Assert.Equal(("explorer", 5), (explorer.Sheet.ActiveJob, explorer.Sheet.Level));
        _ = new HitloawParty(new Party(explorer));
        Assert.True(explorer.Sheet.Isekai);
        Assert.Equal(34, Isekai.Points(explorer.Sheet));
    }

    [Fact]
    public void Creation_RefusesPointsThatDoNotAddUp()
    {
        IReadOnlyList<IReadOnlyList<string>> answers = [["A"], ["native"], ["dwarf"], ["2", "2", "0", "0", "0", "0"]];
        var step = new CharacterStore(new MemoryDocumentStore()).Creator.Next(answers);
        Assert.Equal(3, step.AnswerIndex);
        Assert.NotNull(step.Error);
    }

    [Fact]
    public void ASheet_SurvivesItsSave()
    {
        var character = Character("Sive");
        character.Receive("Pierre du puits", 1);
        var loaded = (HitloawCharacter)HitloawGameRules.Instance.LoadCharacter(JsonSerializer.Deserialize<JsonElement>(character.Save().GetRawText()));
        Assert.Equal(character.Describe()[Language.French], loaded.Describe()[Language.French]);
        Assert.Contains("Pierre du puits", loaded.Describe()[Language.French]);
    }

    /// <summary>Every definition's enum values, in both languages, are accepted by the action that reads them.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public void EveryDeclaredValue_IsAccepted(Language language)
    {
        foreach (var definition in HitloawGameRules.Instance.Actions(language))
        {
            var enums = definition.Parameters.Where(p => p.Schema.ContainsKey("enum")).ToList();
            foreach (var parameter in enums)
                foreach (var value in parameter.Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()))
                {
                    var parameters = definition.Parameters.ToDictionary(p => p.Name, p => (object)(p == parameter ? value
                        : p.Schema["enum"] is { } values ? values[0]!.GetValue<string>() : p.Schema["type"]!.GetValue<string>() == "integer" ? 1 : p.Name == "damage" ? "1d6" : "x"));
                    if (definition.Type == HitloawGameRules.Hazard && parameter.Name != "damage")
                        parameters["damage"] = "1d6";
                    parameters.Remove("target");
                    // A champion and Trust need a companion: BondTests.
                    parameters.Remove("champion");
                    if (definition.Type == HitloawGameRules.ChangeTrust)
                        continue;
                    var character = Character("Maren");
                    character.Sheet = character.Sheet with { Money = 1_000_000, Deeds = [Deeds.GuardianAlone] };
                    foreach (var medicine in Catalog.Instance.Items.Where(i => i.Kind == ItemKind.Medicine))
                        character.Sheet = character.Sheet.Receive(medicine.Id, 1);
                    // A racial job's altar only receives its species, and remedies take an Herbalist and plants.
                    // A new job is refused until the player is warned (PlaytestTests).
                    if (definition.Type == HitloawGameRules.ChangeJob)
                        parameters["warned"] = Language.English == language ? "yes" : "oui";
                    if (definition.Type == HitloawGameRules.ChangeJob && Catalog.Instance.FindJob((string)parameters["job"])!.Unlock.Species is { } species)
                        character.Sheet = character.Sheet with { Species = species };
                    if (definition.Type == HitloawGameRules.MakeRemedy)
                        character.Sheet = character.Sheet.Receive(value, 1).ChangeJob(Catalog.Instance.Job("herbalist"));
                    // The workshop: a Blacksmith, materials, a card.
                    if (definition.Type is HitloawGameRules.ForgeItem or HitloawGameRules.FuseCard)
                    {
                        (parameters["card"], parameters["item"]) = ("card-horned-rabbit", definition.Type == HitloawGameRules.ForgeItem ? value : "copper-short-sword");
                        character.Sheet = character.Sheet with { ActiveJob = "blacksmith", Jobs = new Dictionary<string, JobLevel> { ["blacksmith"] = new(60) } };
                        foreach (var item in Catalog.Instance.Items.Where(i => i.Kind == ItemKind.Goods).Select(i => i.Id).Concat(["copper-short-sword", "card-horned-rabbit", "card-kobold-digger"]))
                            character.Receive(item, 40);
                    }
                    // The law: someone at the party's mercy, an Outlaw to pardon, a card to hand over.
                    if (definition.Type == HitloawGameRules.DecideFate)
                    {
                        parameters.Remove("person");
                        character.Sheet = character.Sheet with { Fallen = [new FallenPerson(new("x", "x"), "warrior-5", FightCause.War)] };
                    }
                    // Someone wounded, before a Priest who knows Group Heal; someone led out.
                    if (definition.Type is HitloawGameRules.TendWounded or HitloawGameRules.EndEscort)
                        character.Sheet = character.Sheet with { ActiveJob = "priest", Jobs = new Dictionary<string, JobLevel> { ["priest"] = new(20) }, Fallen = [new FallenPerson(new("x", "x"), "warrior-5", FightCause.Unlawful, Found: true)], Escorted = [new EscortedPerson(new("x", "x"), 1)] };
                    // The other standing than the one asked for; a monster ally beside a Beast Tamer.
                    if (definition.Type == HitloawGameRules.ChangeStanding)
                        character.Sheet = character.Sheet with { Resident = HitloawGameRules.ParseResident(value) == false };
                    if (definition.Type == HitloawGameRules.MonsterAlly)
                        character.Sheet = character.Sheet with { ActiveJob = "beast-tamer", Jobs = new Dictionary<string, JobLevel> { ["beast-tamer"] = new(20) }, Beast = new BondedBeast("cave-ram", 12, 20) };
                    // A labyrinth of their own, and charges for its heart.
                    if (definition.Type == HitloawGameRules.OwnLabyrinth)
                    {
                        character.Sheet = character.Sheet with { ActiveJob = "labyrinth-lord", Jobs = new Dictionary<string, JobLevel> { ["labyrinth-lord"] = new(20) }, Domain = new Domain("x", 5), ManaStone = 100 };
                        new HitloawParty(new Party(character)).Perceive(new Surroundings("x", LightLevel.Dim, Terrain: HitloawGameRules.LabyrinthTerrain));
                    }
                    // Hunting takes a labyrinth explored in full, far below the party.
                    if (definition.Type == HitloawGameRules.Hunt)
                    {
                        var prey = Catalog.Instance.FindMonster(value)!;
                        parameters["floor"] = prey.FirstFloor;
                        character.Sheet = character.Sheet with { Floors = [new FloorTrack("x", prey.FirstFloor, FloorTrack.Complete)], Jobs = new Dictionary<string, JobLevel> { ["villager"] = new(30) } };
                        new HitloawParty(new Party(character)).Perceive(new Surroundings("x", LightLevel.Dim, Terrain: HitloawGameRules.LabyrinthTerrain));
                    }
                    Assert.True(character.Validate(Action(definition.Type, parameters)) is not { } error, $"{definition.Type}.{parameter.Name} = {value}");
                }
        }
    }

    [Fact]
    public void Money_ComesInThreeCoins()
    {
        var character = Character("Maren");
        character.Sheet = character.Sheet with { Money = 0 };
        character.Apply(Action("give_money", new { amount = 2, currency = "silver" }));
        character.Apply(Action("give_money", new { amount = 1, currency = "or" }));
        Assert.Equal(10_200, character.Sheet.Money);
        Assert.IsType<GmActionRejected>(character.Apply(Action("take_money", new { amount = 2, currency = "gold" })));
    }

    [Fact]
    public void Rests_GiveBackAQuarter_Half_OrEverything_AndPausesAreCounted()
    {
        var hero = Character("Maren");
        var party = new HitloawParty(new Party(hero));
        void Hurt() => hero.Sheet = hero.Sheet with { MissingHitPoints = 30 };
        int max = hero.Stats.MaxHitPoints, spirit = hero.Stats[Stat.Spi];

        Hurt();
        hero.Apply(Action("rest", new { kind = "one-hour pause" }));
        Assert.Equal(30 - max / 4 - spirit, hero.Sheet.MissingHitPoints);
        hero.Apply(Action("rest", new { kind = "pause d'une heure" }));
        Hurt();
        Assert.IsType<GmActionRejected>(hero.Apply(Action("rest", new { kind = "one-hour pause" })));
        party.Perceive(new Surroundings(null, LightLevel.Bright, Time: GameTime.MinutesPerDay + 600));
        Assert.IsType<GmActionApplied>(hero.Apply(Action("rest", new { kind = "one-hour pause" })));
        Hurt();
        hero.Apply(Action("rest", new { kind = "rough night" }));
        Assert.Equal(Math.Max(0, 30 - (max + 1) / 2), hero.Sheet.MissingHitPoints);
        Hurt();
        hero.Apply(Action("rest", new { kind = "nuit à l'abri avec un repas" }));
        Assert.Equal(0, hero.Sheet.MissingHitPoints);
    }

    [Fact]
    public void Poison_HurtsByTheHour_NeverTakesTheLastHp_AndEnds()
    {
        var hero = Character("Maren");
        var party = new HitloawParty(new Party(hero));
        hero.Sheet = hero.Sheet with { Poison = 5, MissingHitPoints = 25 };
        for (int hour = 0; hour < 60 && hero.Sheet.Poison > 0; hour++)
            party.TimePasses(60, random: new SeededRandomSource((ulong)hour + 1));
        Assert.Equal(0, hero.Sheet.Poison);
        Assert.InRange(hero.Stats.HitPoints, 1, 9);
    }

    [Fact]
    public void AnAltar_TakesTheFee_AndStaysSilentForWhoIsNotReady()
    {
        var hero = Character("Dorrik");
        hero.Sheet = hero.Sheet with { Money = 100 * Terms.CopperPerSilver, Deeds = [] };
        var silent = Assert.IsType<GmActionApplied>(hero.Apply(Action("change_job", new { job = "Warrior", warned = "yes" })));
        Assert.Equal("villager", hero.Sheet.ActiveJob);
        Assert.Equal(50 * Terms.CopperPerSilver, hero.Sheet.Money);
        Assert.True(silent.NeedsFollowUp);

        // Whatever the condition is, the deeds and levels of a veteran meet it.
        hero.Sheet = hero.Sheet with { Deeds = [.. Deeds.All], Jobs = Catalog.Instance.Jobs.ToDictionary(j => j.Id, _ => new JobLevel(30)) };
        hero.Apply(Action("change_job", new { job = "Guerrier", warned = "yes" }));
        Assert.Equal("warrior", hero.Sheet.ActiveJob);
    }

    /// <summary>What unlocks a job is a secret of the world: neither the sheet nor the prompt tells it.</summary>
    [Fact]
    public void TheNoteOfADeed_SaysNothing()
    {
        var hero = Character("Maren");
        var deed = Deeds.ByGm[0].Name[Language.English];
        var applied = Assert.IsType<GmActionApplied>(hero.Apply(Action("record_deed", new { deed })));
        Assert.Equal("", applied.Note[Language.English]);
        Assert.Contains(Deeds.ByGm[0].Id, hero.Sheet.Deeds);
    }

    [Fact]
    public void AGroupCheck_IsRolledByEveryMember_AndNeedsHalfOfThem()
    {
        var hero = Character("Maren");
        var party = new Party(hero, [new PartyMember("c1", Character("Sive"))]);
        _ = new HitloawParty(party);
        var check = Action("request_check", new { attribute = "Agility", field = "none", difficulty = "Legendary", by = Party.GroupName(Language.English) });
        Assert.True(Party.ByGroup(check));
        Assert.IsType<GmRollRequired>(hero.Apply(check));
        // The hero fails, the double 10 of the companion makes half of the party.
        var roll = hero.Roll(check, new ScriptedRandomSource(1, 1, 10, 10));
        Assert.True(roll.Success);
        Assert.Contains("Sive", roll.Detail[Language.English]);
        Assert.False(hero.Roll(check, new ScriptedRandomSource(1, 2, 3, 4)).Success);
    }

    [Fact]
    public void Hazards_HurtAndPoison()
    {
        var hero = Character("Maren");
        var fall = Action("hazard", new { damage = "4d6", resist = "none", condition = "Empoisonné" });
        Assert.IsType<GmRollRequired>(hero.Apply(fall));
        hero.Roll(fall, new SeededRandomSource(1));
        Assert.True(hero.Sheet.MissingHitPoints >= 4);
        Assert.Equal(1, hero.Sheet.Poison);
    }

    [Theory]
    [InlineData("copper-short-sword", 250)]
    [InlineData("ordinary-clothes", 175)]
    [InlineData("cloak", 1000)]
    [InlineData("worn-clothes", 20)]
    public void Trade_BuysEquipmentAtHalfPrice_AndClothesAtAQuarter(string item, long paid) =>
        Assert.Equal(paid, Rpg.Game.Rules.Trade.SellingPrice(HitloawGameRules.Instance.Trade!.FindItem(item)!, 1, haggled: false));

    [Fact]
    public void Trade_KnowsItsItemsAndServices()
    {
        var trade = HitloawGameRules.Instance.Trade!;
        Assert.Equal("healing-pill", trade.FindItem("Pilule de soin")?.Id);
        Assert.Equal(260, trade.FindService("inn-night")?.Price);
        var hero = Character("Maren");
        hero.Apply(trade.MoneyAction(50, gain: true));
        Assert.Contains(Deeds.Sale, hero.Sheet.Deeds);
        Assert.IsType<GmActionApplied>(hero.Apply(trade.ServiceEffect(trade.FindService("inn-night")!, null).Action!));
    }
}
