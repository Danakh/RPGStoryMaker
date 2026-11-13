using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Features;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Activated abilities outside fights (<see cref="ActivatedAbilities"/>: Lay On Hands, Second Wind, Preserve Life…): the GM's
/// use_ability action, the sheet's buttons ("ability &lt;id&gt;") and the context the abilities run in — the party's sheets, no
/// turn economy.
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>The registry's abilities this character has and may use outside fights.</summary>
    private IReadOnlyList<AbilityDefinition> FieldAbilities(CharacterStats stats) => [.. ActivatedAbilities.Of(stats, AbilityScope.Field)];

    private LocalizedText? ValidateUseAbility(GmAction action, out AbilityDefinition? ability, out AbilityUse use)
    {
        use = new AbilityUse();
        ability = ActivatedAbilities.Find(action.GetString("ability"));
        var stats = Stats();
        if (ability is null || !ability.Has(stats) || (ability.Scope & AbilityScope.Field) == 0)
        {
            var known = FieldAbilities(stats);
            return LocalizedText.Create(l => l.Pick(
                $"{Sheet.Name} n'a pas d'aptitude « {action.GetString("ability")} » utilisable hors combat. Aptitudes possibles : {(known.Count == 0 ? "aucune" : string.Join(", ", known.Select(a => a.Name[l])))}.",
                $"{Sheet.Name} has no ability \"{action.GetString("ability")}\" usable outside a fight. Possible abilities: {(known.Count == 0 ? "none" : string.Join(", ", known.Select(a => a.Name[l])))}."));
        }
        var target = action.GetText("target");
        // An ability with options (Wild Shape): the target names the option (the Beast).
        if (!IsSelf(target) && ability.ParseOption is { } parse && PartyMember(target) is null)
            use = use with { Option = parse(target!.Split(' ', StringSplitOptions.RemoveEmptyEntries)) };
        else if (!IsSelf(target))
        {
            var name = ability.Name;
            if (PartyMember(target) is not { } member)
                return LocalizedText.Create(l => l.Pick(
                    $"{name[l]} ne s'emploie que sur un membre du groupe : « {target} » n'en est pas un (pour un PNJ, raconte-le et utilise heal).",
                    $"{name[l]} is only used on a member of the party: \"{target}\" is not one (for an NPC, narrate it and use heal)."));
            use = use with { TargetId = member.Sheet.Id };
        }
        if (action.GetInt("amount") is > 0 and var amount && ability.TakesAmount)
            use = use with { Amount = amount };
        return ActivatedAbilities.CannotUse(ability, new FieldContext(this, NoDice.Instance), use);
    }

    private GmActionResult ApplyUseAbility(GmAction action)
    {
        ValidateUseAbility(action, out var ability, out var use);
        if (ability!.Rolls)
            return new GmRollRequired(LocalizedText.Create(l => ability.Name[l] + l.Pick(" : ", ": ") + ability.Summary[l]));
        return new GmActionApplied(RunAbility(ability, use, NoDice.Instance));
    }

    private GmRollResolution UseAbilityWithRoll(GmAction action, IRandomSource random)
    {
        ValidateUseAbility(action, out var ability, out var use);
        var detail = RunAbility(ability!, use, random);
        return new GmRollResolution(detail, detail, null);
    }

    private LocalizedText RunAbility(AbilityDefinition ability, AbilityUse use, IRandomSource random)
    {
        var context = new FieldContext(this, random);
        ActivatedAbilities.Use(ability, context, use);
        return Lines(context.Lines);
    }

    /// <summary>"ability &lt;id&gt; [amount] [ally]" from the sheet, outside fights.</summary>
    private (CharacterSheet Sheet, LocalizedText Note) AbilityFromSheet(string arguments, IRandomSource? random)
    {
        var words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var ability = ActivatedAbilities.Find(words.ElementAtOrDefault(0)) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Aptitude inconnue : « {arguments} ».", $"Unknown ability: \"{arguments}\".")));
        var use = new AbilityUse();
        foreach (var word in words.Skip(1))
        {
            if (int.TryParse(word, out int amount))
                use = use with { Amount = amount };
            else if (PartyMember(word) is { } member)
                use = use with { TargetId = member.Sheet.Id };
            else
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"« {word} » n'est pas un membre du groupe.", $"\"{word}\" is not a member of the party.")));
        }
        if (ability.Rolls && random is null)
            throw new InvalidOperationException("This ability needs dice.");
        var note = RunAbility(ability, use, random ?? NoDice.Instance);
        return (Sheet, note);
    }

    /// <summary>Buttons of a limited use on the sheet, outside fights: the abilities of the registry spending it, usable now.</summary>
    private IReadOnlyList<SheetCommand> AbilityCommands(CharacterStats stats, LimitedUse feature)
    {
        if (_fight is not null || Sheet.Dead)
            return [];
        var commands = new List<SheetCommand>();
        foreach (var ability in FieldAbilities(stats).Where(a => a.Feature?.Invoke(stats)?.Id == feature.Id))
        {
            var context = new FieldContext(this, NoDice.Instance);
            if (ActivatedAbilities.CannotUse(ability, context) is null)
                commands.Add(new SheetCommand(ability.Name, $"ability {ability.Id}", ability.Summary));
            if (!ability.TargetsAlly)
                continue;
            foreach (var ally in context.Party.Skip(1).Where(a => ActivatedAbilities.CannotUse(ability, context, new AbilityUse(a.Id)) is null))
                commands.Add(new SheetCommand(LocalizedText.Create(l => $"{ability.Name[l]} → {ally.Name[l]}"), $"ability {ability.Id} {ally.Name[Language.French].Split(' ')[0]}", ability.Summary));
        }
        return commands;
    }

    /// <summary>For the GM's sheet: "Aptitudes utilisables hors combat (use_ability) : Imposition des mains (…)."; null when none.</summary>
    private string? FieldAbilitiesLine(CharacterStats stats, Language l)
    {
        var abilities = FieldAbilities(stats);
        return abilities.Count == 0 ? null
            : l.Pick($"Aptitudes utilisables hors combat ({UseAbility}) : ", $"Abilities usable outside fights ({UseAbility}): ")
                + string.Join(l.Pick(" ; ", "; "), abilities.Select(a => $"{a.Name[l]} ({a.Summary[l]})")) + ".";
    }

    /// <summary>The registry's context outside fights: the party's sheets, nothing to pay.</summary>
    private sealed class FieldContext(Srd521PlayerCharacter actor, IRandomSource random) : IRulesContext
    {
        public List<LocalizedText> Lines { get; } = [];

        public bool InFight => false;

        public LocalizedText ActorName => LocalizedText.Invariant(actor.Sheet.Name);

        public CharacterStats Stats => actor.Stats();

        public CharacterSheet Sheet
        {
            get => actor.Sheet;
            set => actor.Sheet = value;
        }

        public IRandomSource Random => random;

        public IReadOnlyList<AbilityTarget> Party => [.. actor.PartyMembers.Select(Target)];

        private AbilityTarget Target(Srd521PlayerCharacter member) =>
            new(member.Sheet.Id, LocalizedText.Invariant(member.Sheet.Name), member.Sheet.CurrentHitPoints, member.Stats().MaxHitPoints, member == actor);

        public LocalizedText? CannotPay(AbilityCost cost) => actor.Sheet.Dead || actor.Sheet.CurrentHitPoints == 0
            ? LocalizedText.Create(l => l.Pick($"{actor.Sheet.Name} ne peut pas agir.", $"{actor.Sheet.Name} cannot act."))
            : null;

        public void Pay(AbilityCost cost)
        {
        }

        public (AbilityTarget Now, int Healed) Heal(AbilityTarget target, int amount)
        {
            var member = actor.PartyMembers.First(m => m.Sheet.Id == target.Id);
            int healed = member.ReceiveHealing(amount);
            return (Target(member), healed);
        }

        public void Say(LocalizedText text) => Lines.Add(text);

        public void GiveBardicDie(AbilityTarget target, string die)
        {
            var member = actor.PartyMembers.First(m => m.Sheet.Id == target.Id);
            member.Sheet = member.Sheet with { BardicDie = die };
        }

        public bool HasBardicDie(AbilityTarget target) => actor.PartyMembers.First(m => m.Sheet.Id == target.Id).Sheet.BardicDie is not null;

        public void After(AbilityDefinition ability)
        {
        }
    }
}
