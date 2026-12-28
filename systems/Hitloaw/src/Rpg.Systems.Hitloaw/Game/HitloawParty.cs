using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

public enum RestKind { Pause, Night, RoughNight }

/// <summary>The hero and their companions: party effects, rests, shared XP, time, fights.</summary>
public sealed partial class HitloawParty : IPartyRules
{
    /// <summary>Pauses a day (RULES.md, 6.6).</summary>
    public const int PausesPerDay = 2;

    private readonly List<(PartyMember Member, HitloawCharacter Character)> _members;
    private long _day;
    private bool _inLabyrinth;
    private string? _area;

    public HitloawParty(Party party)
    {
        Party = party;
        _members = [.. party.Members.Select(m => (m, m.Character as HitloawCharacter ?? throw new ArgumentException($"{m.Name} is not a Hitloaw character.", nameof(party))))];
        foreach (var (_, character) in _members)
            character.Group = this;
        // Part II is for the hero alone: the same character is someone like any other as a companion.
        if (Hero.Origin is { FromOurWorld: true })
            Hero.Sheet = Hero.Sheet with { Isekai = true };
    }

    public Party Party { get; }

    public HitloawCharacter Hero => _members[0].Character;

    /// <summary>The living members, the hero first.</summary>
    public IEnumerable<HitloawCharacter> Living => _members.Select(m => m.Character).Where(c => !c.Sheet.Dead);

    /// <summary>The day of the clock, for the pauses.</summary>
    public long Day => _day;

    /// <summary>Whose sheet holds the defeated after a fight against people: the hero, or the champion who fought a duel for them.</summary>
    private HitloawCharacter Keeper => Living.FirstOrDefault(m => m.Sheet.Fallen.Count > 0) ?? Hero;

    /// <summary>The living members and their names in the game.</summary>
    public IEnumerable<(string Name, HitloawCharacter Member)> Members => _members.Where(m => !m.Character.Sheet.Dead).Select(m => (m.Member.Name, m.Character));

    /// <summary>Minutes since midnight, for the Dragonkin's cold blood.</summary>
    public int MinuteOfDay { get; private set; } = (int)GameTime.StartMinutes;

    private GameDifficulty _difficulty;
    private bool _formation;

    public void Configure(GameOptions options)
    {
        _difficulty = options.Difficulty;
        _formation = options.FormationFights;
    }

    /// <summary>
    /// The group as the game's difficulty makes it, outside labyrinths only: inside, how many monsters depends on the floor alone.
    /// Never a named monster nor a boss. The limit of the floor comes after.
    /// </summary>
    private FoeGroup Adjusted(FoeGroup group) => group.Npc is not null || group.Foe.Boss || _inLabyrinth ? group
        : group with { Count = FoeGroups.Adjusted(group.Count, _difficulty) };

    public LocalizedText Perceive(Surroundings surroundings)
    {
        _day = (surroundings.Time ?? 0) / GameTime.MinutesPerDay;
        MinuteOfDay = (int)((surroundings.Time ?? GameTime.StartMinutes) % GameTime.MinutesPerDay);
        // An owner's tax counts from the day a bond was written.
        foreach (var member in Living.Where(m => m.Sheet.Owner is not null && m.Sheet.BondDay is null))
            member.Sheet = member.Sheet with { BondDay = _day };
        // Dragonkin count the days since their last shell-monster meat.
        foreach (var member in Living.Where(m => m.Sheet.Species == "dragonkin"))
        {
            long since = member.Sheet.ShellMealDay ?? _day;
            member.Sheet = member.Sheet with { ShellMealDay = since, Hungry = _day - since > Calendar.ShellMealEvery };
        }
        // Epicureans count the full days since their last pleasure.
        foreach (var member in Living.Where(m => m.Stats.Has("pent-up-strike")))
        {
            long since = member.Sheet.PleasureDay ?? _day;
            member.Sheet = member.Sheet with { PleasureDay = since, Abstinence = (int)Math.Clamp(_day - since, 0, CharacterSheet.MaximumAbstinence) };
        }
        _inLabyrinth = surroundings.Terrain == HitloawGameRules.LabyrinthTerrain;
        // The defeated are left where they lie.
        if (Keeper.Sheet.Fallen.Any(f => f.Place != surroundings.Place))
            Keeper.Sheet = Keeper.Sheet with { Fallen = [.. Keeper.Sheet.Fallen.Where(f => f.Place is null || f.Place == surroundings.Place).Select(f => f with { Place = surroundings.Place })] };
        _area = _inLabyrinth ? surroundings.Area ?? surroundings.Place : null;
        FollowHunger();
        if (_inLabyrinth)
            foreach (var member in Living)
                member.Sheet = member.Sheet.With(Deeds.Labyrinth);
        return LocalizedText.Empty;
    }

    public LocalizedText? SpareHero()
    {
        if (!Hero.Sheet.Dead)
            return null;
        Hero.Sheet = Hero.Sheet with { Dead = false, Poison = 0 };
        Hero.Sheet = Hero.Stats.WithHitPoints(1);
        return LocalizedText.Create(l => l.Pick($"{Hero.Name} aurait dû mourir, mais survit avec 1 PV.", $"{Hero.Name} should have died, but survives with 1 HP."));
    }

    // ───── Rest and time ─────

    /// <summary>One more pause for a party with an Epicurean (Vigor): it only does them good.</summary>
    public bool CanPause => PausesTaken < PausesPerDay || (PausesTaken == PausesPerDay && Living.Any(m => m.Stats.Has("vigor")));

    private int PausesTaken => Hero.Sheet.PauseDay == _day ? Hero.Sheet.Pauses : 0;

    private bool Worn => Living.Any(c => c.Sheet.MissingHitPoints > 0 || c.Sheet.MissingMagicPoints > 0);

    /// <summary>The whole party rests.</summary>
    internal LocalizedText Rest(RestKind kind)
    {
        // A pause may be taken beside a wounded person; they do not last a night untended.
        foreach (var member in Living)
            member.Sheet = member.Sheet with { Fallen = kind == RestKind.Pause ? [.. member.Sheet.Fallen.Where(f => f.Found)] : [] };
        foreach (var member in Living)
        {
            var stats = member.Stats;
            bool vigor = stats.Has("vigor");
            int Back(int maximum, Stat stat, int factor = 1) => kind switch
            {
                RestKind.Pause when PausesTaken >= PausesPerDay && !vigor => 0,
                RestKind.RoughNight when vigor => maximum,
                RestKind.Pause => (maximum / 4 + stats[stat]) * factor,
                RestKind.RoughNight => (maximum + 1) / 2,
                _ => maximum,
            };
            member.Sheet = member.Sheet with
            {
                MissingHitPoints = Math.Max(0, member.Sheet.MissingHitPoints - Back(stats.MaxHitPoints, Stat.Spi)),
                MissingMagicPoints = Math.Max(0, member.Sheet.MissingMagicPoints - Back(stats.MaxMagicPoints, Stat.Spi, Isekai.FlowFactor(member.Sheet))),
            };
        }
        if (kind == RestKind.Pause)
            Hero.Sheet = Hero.Sheet with { PauseDay = _day, Pauses = PausesTaken + 1 };
        // A night brings the dreams of the secret jobs unlocked since the last.
        var dreams = kind == RestKind.Pause ? [] : Living.Select(c => c.Dream()).ToList();
        return LocalizedText.Create(l => string.Join(", ", Living.Select(c => $"{c.Name} {c.Stats.HitPoints}/{c.Stats.MaxHitPoints} {l.Pick("PV", "HP")} {c.Stats.MagicPoints}/{c.Stats.MaxMagicPoints} {l.Pick("PM", "MP")}"))
            + string.Concat(dreams.Select(d => d[l])));
    }

    public LocalizedText? Downtime()
    {
        foreach (var member in Living)
            member.Sheet = member.Sheet with { Poison = 0, PoisonMinutes = 0 };
        if (Worn)
            return Rest(RestKind.Night);
        var dreams = Living.Select(c => c.Dream()).ToList();
        return dreams.Any(d => d != LocalizedText.Empty) ? LocalizedText.Create(l => string.Concat(dreams.Select(d => d[l])).Trim()) : null;
    }

    public LocalizedText Travel(Journey journey, IRandomSource random)
    {
        if (journey.Nights == 0 || !Worn)
            return LocalizedText.Empty;
        var rested = LocalizedText.Empty;
        for (int night = 0; night < journey.Nights; night++)
            rested = Rest(RestKind.RoughNight);
        return LocalizedText.Create(l => l.Pick("Nuits en chemin : ", "Nights on the way: ") + rested[l]);
    }

    /// <summary>
    /// Poison outside a fight: 2 HP per Rank each hour, then a Normal VIT check that ends it. The game's rule: it never takes the
    /// last HP outside a fight.
    /// </summary>
    public LocalizedText TimePasses(int minutes, bool uncertain = false, IRandomSource? random = null)
    {
        if (random is null)
            return LocalizedText.Empty;
        var lines = new List<LocalizedText>();
        foreach (var member in Living.Where(m => m.Sheet.Poison > 0))
        {
            int elapsed = member.Sheet.PoisonMinutes + minutes, lost = 0;
            while (elapsed >= 60 && member.Sheet.Poison > 0)
            {
                elapsed -= 60;
                lost += 2 * member.Sheet.Poison;
                if (CheckRoll.Roll(random, member.Stats[Stat.Vit]).Succeeds(13))
                    member.Sheet = member.Sheet with { Poison = 0 };
            }
            member.Sheet = member.Stats.WithHitPoints(Math.Max(1, member.Stats.HitPoints - lost)) with { PoisonMinutes = member.Sheet.Poison > 0 ? elapsed : 0 };
            if (lost > 0)
                lines.Add(LocalizedText.Create(l => l.Pick($"Le poison coûte {lost} PV à {member.Name}{(member.Sheet.Poison == 0 ? ", puis s'épuise" : "")}.", $"Poison costs {member.Name} {lost} HP{(member.Sheet.Poison == 0 ? ", then wears off" : "")}.")));
        }
        return lines.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l => string.Join("\n", lines.Select(x => x[l])));
    }

    // ───── Experience ─────

    /// <summary>XP of a task, for the party to share.</summary>
    internal LocalizedText Share(int experience)
    {
        var living = Living.ToList();
        int share = experience / living.Count;
        var lines = new List<LocalizedText>();
        foreach (var member in living)
        {
            int before = member.Sheet.Level, got = Isekai.Gain(member.Sheet, Hero.Sheet, share);
            member.Sheet = member.Sheet.Earn(got);
            int after = member.Sheet.Level;
            lines.Add(LocalizedText.Create(l => $"{member.Name} : +{got} {l.Pick("PX", "XP")}" + (after > before ? l.Pick($", niveau {after} !", $", level {after}!") : ".")));
        }
        return LocalizedText.Create(l => string.Join(" ", lines.Select(x => x[l])));
    }

    // ───── For the GM and the player ─────

    /// <summary>A hero from our world sees the jobs they unlock; a native is told nothing, but for the dreams of secret jobs.</summary>
    public LocalizedText TakeNews()
    {
        var hunger = HungerNews();
        var jobs = Hero.Sheet.JobsToAnnounce.ToList();
        if (jobs.Count == 0)
            return hunger;
        Hero.Sheet = Hero.Sheet with { Announced = [.. Hero.Sheet.Announced, .. jobs.Select(j => j.Id)] };
        return LocalizedText.Create(l => (jobs.Count == 1 ? l.Pick("Classe débloquée : ", "Job unlocked: ") : l.Pick("Classes débloquées : ", "Jobs unlocked: ")) + string.Join(", ", jobs.Select(j => j.Name[l])) + "." + (hunger == LocalizedText.Empty ? "" : " " + hunger[l]));
    }

    public IReadOnlyList<string> HeroStates => Hero.Sheet.Outlaw ? [HitloawGameRules.OutlawState] : [];

    /// <summary>What a Wealthy Merchant's Renown adds to the party's sales, in percent (RULES.md, 4.6).</summary>
    public const int RenownPercent = 20;

    public bool Renowned => Living.Any(m => m.Stats.Has("renown"));

    public int SellingBonusPercent => Renowned ? RenownPercent : 0;

    public IReadOnlyList<LocalizedText> SuggestedInputs => Living.Any(c => c.Stats.HitPoints * 2 < c.Stats.MaxHitPoints) && CanPause
        ? [new("Je fais une pause d'une heure pour souffler et panser les blessures.", "I take a one-hour pause to catch my breath and tend the wounds.")] : [];

    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, IReadOnlyList<GmIntent>? intents = null,
        IReadOnlyList<GmAction>? refused = null)
    {
        var missed = RestIntent.Missed(playerInput, intents, actions, remaining,
            isNight: a => HitloawGameRules.ParseRest(a.GetText("kind")) is { } kind ? kind != RestKind.Pause : null, recovers: Worn && CanPause);
        return missed switch
        {
            MissedRest.NightTakenAsBreak => LocalizedText.Create(l => l.Pick(
                $"le joueur dort : c'est une nuit (rest « {HitloawGameRules.RestName(RestKind.Night)[l]} » ou « {HitloawGameRules.RestName(RestKind.RoughNight)[l]} »), pas une pause. S'il ne fait qu'une pause, renvoie ta réponse telle quelle.",
                $"the player sleeps: it is a night (rest \"{HitloawGameRules.RestName(RestKind.Night)[l]}\" or \"{HitloawGameRules.RestName(RestKind.RoughNight)[l]}\"), not a pause. If they only take a pause, send your answer again unchanged.")),
            MissedRest.Forgotten => LocalizedText.Create(l =>
            {
                var kinds = string.Join(", ", Enum.GetValues<RestKind>().Select(k => l.Pick($"« {HitloawGameRules.RestName(k)[l]} »", $"\"{HitloawGameRules.RestName(k)[l]}\"")));
                return l.Pick(
                    $"le joueur se repose : choisis la valeur de « rest » qui correspond ({kinds}) pour que le moteur rende les PV et les PM et fasse passer le temps — ne le raconte pas sans elle. Si ce n'est qu'un court instant ou si un danger l'interrompt, renvoie ta réponse telle quelle.",
                    $"the player rests: pick the matching \"rest\" value ({kinds}) so that the engine gives back HP and MP and moves the clock — do not narrate it without it. If it is only a brief moment or a danger interrupts it, send your answer again unchanged.");
            }),
            _ => null,
        };
    }

    public LocalizedText Describe() => LocalizedText.Create(l => string.Join("\n", new[] { DescribeCompanions()[l], DescribeFollowers()[l], DescribeFloor()[l], DescribeLabyrinth()[l], DescribeFallen()[l], DescribeWounded()[l], DescribeTax()[l], DescribeDraws()[l] }.Where(t => t.Length > 0)));

    private LocalizedText DescribeDraws() => Hero.Sheet.Draws.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l => l.Pick(
        $"Duels finis en match nul : {string.Join(", ", Hero.Sheet.Draws)} (leur camp peut défier de nouveau, et il faut répondre).", $"Duels ended in a draw: {string.Join(", ", Hero.Sheet.Draws)} (their side may challenge again, and must be answered)."));

    /// <summary>The winter tax, when it is due or late.</summary>
    private LocalizedText DescribeTax() => Hero.TaxLate
        ? LocalizedText.Create(l => l.Pick($"Impôt impayé depuis la fin de l'hiver ({Terms.Money(Hero.TaxDue)[l]}) : le seigneur du lieu peut faire de {Hero.Name} un esclave, c'est la première cause d'esclavage (pay_tax s'il paie encore).", $"Tax unpaid since the end of winter ({Terms.Money(Hero.TaxDue)[l]}): the lord of the place may have {Hero.Name} bound as a slave, the first cause of slavery (pay_tax if they still pay)."))
        : Hero.TaxesOwed > 0 ? LocalizedText.Create(l => l.Pick($"C'est l'hiver : {Hero.Name} doit l'impôt au seigneur du lieu, {Terms.Money(Hero.TaxDue)[l]}, avant la fin de l'hiver (pay_tax).", $"It is winter: {Hero.Name} owes the tax to the lord of the place, {Terms.Money(Hero.TaxDue)[l]}, before the end of winter (pay_tax)."))
        : LocalizedText.Empty;

    private IReadOnlyList<FallenPerson> Defeated => [.. Keeper.Sheet.Fallen.Where(f => !f.Found)];

    private LocalizedText DescribeFallen() => Defeated.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l =>
        l.Pick("Vaincus à terre, à la merci du groupe (decide_fate selon le choix du joueur) : ", "Defeated and down, at the party's mercy (decide_fate as the player chooses): ") + string.Join(", ", Defeated.Select(f => f.Name[l]))
        + ". " + HitloawCharacter.LawOn(Defeated.All(f => f.Outlawed) ? FightCause.Outlaws : Defeated[0].Cause)[l]);

    private LocalizedText DescribeCompanions() => _members.Count == 1 ? LocalizedText.Empty : LocalizedText.Create(l =>
        l.Pick("Compagnons (chacun a sa fiche, ses combats sont joués par le moteur) :", "Companions (each has a sheet, their fights are played by the engine):") + "\n"
        + string.Join("\n", _members.Skip(1).Where(m => !m.Character.Sheet.Dead).Select(m => "- " + m.Character.Describe()[l].ReplaceLineEndings(" ; "))));

    private LocalizedText DescribeFollowers() => Party.Followers.Count == 0 ? LocalizedText.Empty : LocalizedText.Create(l =>
        l.Pick("Accompagnants (PNJ sans fiche ; ceux qui se battent sont joués par le moteur dans chaque combat) : ", "Going along (NPCs without a sheet; those who fight are played by the engine in every fight): ")
        + string.Join(", ", Party.Followers.Select(f => $"{f.Name} ({(f.Creature is { } id && Catalog.Instance.FindCreature(id) is PersonFoe person ? person.Name[l] : l.Pick("ne se bat pas", "does not fight"))})")) + ".");

    /// <summary>The NPCs going along who fight, as far as a party of six has room for them.</summary>
    private IReadOnlyList<FightAlly> FightAllies => [.. Party.Followers.Select(f => f.Creature is { } id && Catalog.Instance.FindCreature(id) is PersonFoe person ? new FightAlly(f.Name, person) : null)
        .OfType<FightAlly>().Take(Math.Max(0, MaximumInParty - FightMembers.Count - (Beast is null ? 0 : 1)))];

    /// <summary>The monster a Beast Tamer of the party bonded, when it fights at their side; null: none.</summary>
    private BondedBeast? Beast => Living.Select(m => m.Sheet.BeastBeside(m.Stats)).FirstOrDefault(b => b is not null);

    /// <summary>A party of RULES.md, 7: six people.</summary>
    private const int MaximumInParty = 6;

    /// <summary>The hardest planned fight, by its XP against what one level 5 member can face.</summary>
    public Challenge? ChallengeOf(Adventure adventure)
    {
        // About one ordinary monster of level L − 3 per member is an even fight for a party equipped for it (docs/RULES.md, 11).
        double strength = Living.Sum(c => Weight(c.Sheet.Level));
        // Those the adventure has go along fight at the party's side (FightAllies).
        strength += adventure.Scenes.SelectMany(s => s.Follows).Distinct().Select(adventure.FindNpc)
            .Select(n => n?.Creature is { } id ? Catalog.Instance.FindCreature(id) as PersonFoe : null).OfType<PersonFoe>()
            .Take(Math.Max(0, MaximumInParty - Living.Count())).Sum(p => Weight(p.Level));
        double hardest = adventure.Scenes.SelectMany(s => s.Encounters)
            .Select(e => e.Foes.Sum(f => Threat(Catalog.Instance.FindCreature(f.Creature)) * f.Count)).DefaultIfEmpty(0).Max();
        return (hardest / strength) switch
        {
            <= 0.6 => Challenge.Low,
            <= 1 => Challenge.Moderate,
            <= 1.5 => Challenge.High,
            _ => Challenge.Deadly,
        };

        static double Weight(int level) => Math.Max(10, 10 * (level + 1));
        // A boss gives ten times the XP of a monster of its floor, but is not ten times as hard to beat (measured by simulation).
        static double Threat(IFoe? foe) => (foe?.Strength ?? 0) / (foe switch { MonsterStats { Guardian: true } => 2.0, MonsterStats { Boss: true } => 3.0, _ => 1.0 });
    }

    // ───── Fights ─────

    private IReadOnlyList<FightMember> FightMembers => [.. _members.Where(m => !m.Character.Sheet.Dead).Select(m => new FightMember(m.Member.Id, m.Character, m.Member.Tactics))];

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null)
    {
        var groups = actions.Select(HitloawGameRules.ParseFoes).Select(Adjusted).ToList();
        var surprise = actions.Select(a => HitloawGameRules.ParseSurprise(a.GetText("surprise"))).FirstOrDefault(s => s is not null);
        var cause = actions.Select(a => HitloawGameRules.ParseCause(a.GetText("cause"))).FirstOrDefault(c => c is not null);
        foreach (var member in Living)
            member.Sheet = member.Sheet with { Fallen = [.. member.Sheet.Fallen.Where(f => f.Found)] };
        var left = survivors?.Deserialize<List<Fighter>>(CharacterSheet.JsonOptions);
        // A duel is one against one: the hero, or the champion sent in their place.
        var champion = actions.Select(a => a.GetText("champion")).FirstOrDefault(c => c is not null);
        var duelist = FightMembers.FirstOrDefault(m => champion is not null && TextKeys.Same(champion, m.Character.Name)) ?? FightMembers[0];
        return new HitloawEncounter(Fight.Start(cause == FightCause.Duel ? [duelist] : FightMembers, HitloawGameRules.WithinLimit(cause == FightCause.Duel ? [groups[0] with { Count = 1 }] : groups, left), random, surprise, left, _inLabyrinth, cause, _area, cause == FightCause.Duel ? null : FightAllies, _formation, cause == FightCause.Duel ? null : FightMembers.Count < MaximumInParty ? Beast : null, domain: InDomain, call: cause == FightCause.Duel ? null : OnCall));
    }

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        new HitloawEncounter(Fight.Resume(state.Deserialize<FightState>(CharacterSheet.JsonOptions) ?? throw new InvalidDataException("Empty fight."), FightMembers, random));
}
