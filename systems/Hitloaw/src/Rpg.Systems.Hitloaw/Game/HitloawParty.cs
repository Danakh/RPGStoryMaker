using System.Text.Json;
using Rpg.Core.Dice;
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
public sealed class HitloawParty : IPartyRules
{
    /// <summary>Pauses a day (RULES.md, 6.6).</summary>
    public const int PausesPerDay = 2;

    private readonly List<(PartyMember Member, HitloawCharacter Character)> _members;
    private long _day;

    public HitloawParty(Party party)
    {
        Party = party;
        _members = [.. party.Members.Select(m => (m, m.Character as HitloawCharacter ?? throw new ArgumentException($"{m.Name} is not a Hitloaw character.", nameof(party))))];
        foreach (var (_, character) in _members)
            character.Group = this;
    }

    public Party Party { get; }

    public HitloawCharacter Hero => _members[0].Character;

    /// <summary>The living members, the hero first.</summary>
    public IEnumerable<HitloawCharacter> Living => _members.Select(m => m.Character).Where(c => !c.Sheet.Dead);

    /// <summary>The day of the clock, for the pauses.</summary>
    public long Day => _day;

    public LocalizedText Perceive(Surroundings surroundings)
    {
        _day = (surroundings.Time ?? 0) / GameTime.MinutesPerDay;
        if (surroundings.Place is { } place && HitloawGameRules.Instance.IsLabyrinth(place))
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

    public bool CanPause => Hero.Sheet.PauseDay != _day || Hero.Sheet.Pauses < PausesPerDay;

    private bool Worn => Living.Any(c => c.Sheet.MissingHitPoints > 0 || c.Sheet.MissingMagicPoints > 0);

    /// <summary>The whole party rests.</summary>
    internal LocalizedText Rest(RestKind kind)
    {
        foreach (var member in Living)
        {
            var stats = member.Stats;
            int Back(int maximum, Stat stat) => kind switch
            {
                RestKind.Pause => maximum / 4 + stats[stat],
                RestKind.RoughNight => (maximum + 1) / 2,
                _ => maximum,
            };
            member.Sheet = member.Sheet with
            {
                MissingHitPoints = Math.Max(0, member.Sheet.MissingHitPoints - Back(stats.MaxHitPoints, Stat.Spi)),
                MissingMagicPoints = Math.Max(0, member.Sheet.MissingMagicPoints - Back(stats.MaxMagicPoints, Stat.Spi)),
            };
        }
        if (kind == RestKind.Pause)
            Hero.Sheet = Hero.Sheet with { PauseDay = _day, Pauses = Hero.Sheet.PauseDay == _day ? Hero.Sheet.Pauses + 1 : 1 };
        return LocalizedText.Create(l => string.Join(", ", Living.Select(c => $"{c.Name} {c.Stats.HitPoints}/{c.Stats.MaxHitPoints} {l.Pick("PV", "HP")} {c.Stats.MagicPoints}/{c.Stats.MaxMagicPoints} {l.Pick("PM", "MP")}")));
    }

    public LocalizedText? Downtime()
    {
        foreach (var member in Living)
            member.Sheet = member.Sheet with { Poison = 0, PoisonMinutes = 0 };
        return Worn ? Rest(RestKind.Night) : null;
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
            int before = member.Sheet.Level;
            member.Sheet = member.Sheet.Earn(share);
            int after = member.Sheet.Level;
            lines.Add(LocalizedText.Create(l => $"{member.Name} : +{share} XP" + (after > before ? l.Pick($", niveau {after} !", $", level {after}!") : ".")));
        }
        return LocalizedText.Create(l => string.Join(" ", lines.Select(x => x[l])));
    }

    // ───── For the GM and the player ─────

    public IReadOnlyList<LocalizedText> SuggestedInputs => Living.Any(c => c.Stats.HitPoints * 2 < c.Stats.MaxHitPoints) && CanPause
        ? [new("Je fais une pause d'une heure pour souffler et panser les blessures.", "I take a one-hour pause to catch my breath and tend the wounds.")] : [];

    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining)
    {
        if (!Worn || actions.Any(a => a.Type == HitloawGameRules.Rest) || remaining.Count > 0)
            return null;
        var key = TextKeys.Normalize(playerInput);
        bool night = Mentions(key, "je dors", "la nuit a l'auberge", "je passe la nuit", "nous passons la nuit", "je me couche", "i sleep", "spend the night", "go to bed");
        bool pause = Mentions(key, "une pause", "je me repose", "nous reposons", "panser", "a pause", "i rest", "we rest", "take a break", "tend the wounds");
        return night || (pause && CanPause)
            ? new("Le joueur se repose et ta réponse ne le fait pas : champ « rest » (pause d'une heure ou nuit).", "The player rests and your answer does not do it: \"rest\" field (one-hour pause or night).") : null;
        static bool Mentions(string text, params string[] phrases) => phrases.Any(p => text.Contains(TextKeys.Normalize(p), StringComparison.Ordinal));
    }

    public LocalizedText Describe() => _members.Count == 1 ? LocalizedText.Empty : LocalizedText.Create(l =>
        l.Pick("Compagnons (chacun a sa fiche, ses combats sont joués par le moteur) :", "Companions (each has a sheet, their fights are played by the engine):") + "\n"
        + string.Join("\n", _members.Skip(1).Where(m => !m.Character.Sheet.Dead).Select(m => "- " + m.Character.Describe()[l].ReplaceLineEndings(" ; "))));

    /// <summary>The hardest planned fight, by its XP against what one level 5 member can face.</summary>
    public Challenge? ChallengeOf(Adventure adventure)
    {
        // About one ordinary monster of level L − 3 per member is an even fight for a party equipped for it (docs/RULES.md, 11).
        double strength = Living.Sum(c => (double)Math.Max(10, 10 * (c.Sheet.Level + 1)));
        double hardest = adventure.Scenes.SelectMany(s => s.Encounters)
            .Select(e => e.Foes.Sum(f => (double)(Catalog.Instance.FindCreature(f.Creature)?.Experience ?? 0) * f.Count)).DefaultIfEmpty(0).Max();
        return (hardest / strength) switch
        {
            <= 0.6 => Challenge.Low,
            <= 1 => Challenge.Moderate,
            <= 1.5 => Challenge.High,
            _ => Challenge.Deadly,
        };
    }

    // ───── Fights ─────

    private IReadOnlyList<FightMember> FightMembers => [.. _members.Where(m => !m.Character.Sheet.Dead).Select(m => new FightMember(m.Member.Id, m.Character, m.Member.Tactics))];

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null)
    {
        var groups = actions.Select(HitloawGameRules.ParseFoes).ToList();
        var surprise = actions.Select(a => HitloawGameRules.ParseSurprise(a.GetText("surprise"))).FirstOrDefault(s => s is not null);
        var left = survivors?.Deserialize<List<Fighter>>(CharacterSheet.JsonOptions);
        return new HitloawEncounter(Fight.Start(FightMembers, groups, random, surprise, left));
    }

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        new HitloawEncounter(Fight.Resume(state.Deserialize<FightState>(CharacterSheet.JsonOptions) ?? throw new InvalidDataException("Empty fight."), FightMembers, random));
}
