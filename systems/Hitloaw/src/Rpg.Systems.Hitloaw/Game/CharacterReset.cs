using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Replay = Rpg.Game.Rules.CreationReplay<Rpg.Game.Rules.GmAction>;

namespace Rpg.Systems.Hitloaw.Game;

public sealed partial class HitloawCharacter
{
    /// <summary>Character Reset, which a hero from our world may do whenever they like outside a fight.</summary>
    public ICharacterChoices? PendingChoices => Sheet.Isekai && !IsDead && (Group is null || Group.Hero == this) ? new ResetChoices(this) : null;

    /// <summary>
    /// The points spread by the player, without the GM: the questions build the <c>character_reset</c> action the GM would
    /// emit, checked and applied by the same code.
    /// </summary>
    private sealed class ResetChoices(HitloawCharacter hero) : ICharacterChoices
    {
        private const string Keep = "keep";
        private static readonly string[] Shapes = ["dagger", "short-sword", "long-sword", "two-handed-sword", "axe", "hammer", "spear", "bow", "staff"];
        private static readonly LocalizedText Name = new("Réinitialisation du personnage", "Character Reset");

        private CharacterSheet Sheet => hero.Sheet;

        public bool Optional => true;

        public LocalizedText Title => LocalizedText.Create(l => Name[l] + (Isekai.Points(Sheet) - Isekai.Spent(Sheet.Bonus)) switch
        {
            > 1 and var free => l.Pick($" : {free} points libres", $": {free} free points"),
            1 => l.Pick(" : 1 point libre", ": 1 free point"),
            _ => "",
        });

        public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) => Replay.Next(answers, Build, _ => null);

        public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
        {
            var action = Replay.Complete(answers, Build, new("La réinitialisation n'est pas terminée.", "The reset is not finished."));
            return hero.Validate(action) is { } refused ? throw new LocalizedException(refused) : ((GmActionApplied)hero.Apply(action)).Note;
        }

        private static GmAction Reset(IReadOnlyDictionary<string, int> options, string? shape = null, string? job = null, IEnumerable<string>? extras = null) =>
            GmAction.Create(HitloawGameRules.CharacterReset, new
            {
                options = string.Join(", ", options.Select(o => $"{o.Key} {o.Value}")), shape = shape ?? "", job = job ?? "", extra_jobs = string.Join(", ", extras ?? []),
            });

        private GmAction Build(Replay replay)
        {
            int budget = Isekai.Points(Sheet) - Isekai.ResetCost;
            var asked = Isekai.Options.Select(o => (Option: o, Costs: Enumerable.Range(0, o.Maximum + 1).Select(o.CostOf).TakeWhile(c => c <= budget).ToList())).ToList();
            Dictionary<string, int> Chosen(IReadOnlyList<string> numbers) => asked.Zip(numbers, (a, n) => (a.Option.Id, Level: int.Parse(n))).Where(o => o.Level > 0).ToDictionary(o => o.Id, o => o.Level);
            // The other jobs held now, as far as the options still allow them.
            IEnumerable<string> Extras(IReadOnlyDictionary<string, int> options) => Sheet.ExtraJobs.Take(options.GetValueOrDefault(Isekai.AdditionalJobs));

            var options = Chosen(replay.Answer(new(new("Points bonus", "Bonus points"), new("Répartissez les points bonus", "Spread the bonus points"), CreationInputKind.Numbers)
                {
                    Options = [.. asked.Select(a => HitloawGlossary.InReset(a.Option) is var (family, help) ? new CreationOption(a.Option.Id, a.Option.Name) { Costs = a.Costs, Group = family, Tooltip = help } : null!)],
                    Maximum = asked.Max(a => a.Costs.Count - 1),
                    Budget = budget,
                    Suggested = [.. asked.Select(a => $"{Math.Min(Sheet.Bonus.GetValueOrDefault(a.Option.Id), a.Costs.Count - 1)}")],
                    Help = new("Une minute de concentration, hors combat, aussi souvent que vous voulez. Ni les PV ni les PM ne reviennent. La réinitialisation elle-même prend 1 point, déjà retiré.",
                        "A minute of concentration, outside a fight, as often as you like. No HP or MP come back. The reset itself takes 1 point, already taken off."),
                }, numbers => Chosen(numbers) is var chosen ? hero.Validate(Reset(chosen, extras: Extras(chosen))) : null));

            string? shape = null;
            if (options.GetValueOrDefault(Isekai.EquipmentOption(Slots.Weapon)) is > 0 and var tier)
            {
                bool same = tier == Sheet.Bonus.GetValueOrDefault(Isekai.EquipmentOption(Slots.Weapon));
                var held = same ? Sheet.BonusItems.Select(Catalog.Instance.Item).FirstOrDefault(i => i.BodySlot == Slots.Weapon) : null;
                // Lent, the weapon keeps its points and its shape.
                if (held is null || hero.Holds(held.Id))
                    shape = replay.Answer(new(new("Équipement bonus", "Bonus equipment"), new("Quelle arme apparaît ?", "Which weapon appears?"), CreationInputKind.Choice)
                    {
                        Options =
                        [
                            .. held is null ? Array.Empty<CreationOption>() : [new CreationOption(Keep, LocalizedText.Create(l => l.Pick("Garder : ", "Keep: ") + held.Name[l]))],
                            .. Shapes.Select(s => (Shape: s, Item: Isekai.EquipmentItem(Slots.Weapon, tier, s))).Where(s => s.Item is not null).Select(s => new CreationOption(s.Shape, s.Item!.Name)),
                        ],
                        Default = held is null ? null : Keep,
                    })[0];
                if (shape == Keep)
                    shape = null;
            }

            // An Outlaw stays one until a pardon.
            var seen = Sheet.Outlaw || !options.ContainsKey(Isekai.JobSetting) ? [] : Catalog.Instance.Jobs.Where(j => j.Id != "outlaw" && Sheet.HasUnlocked(j)).ToList();
            if (seen.Count < 2)
                return Reset(options, shape, extras: Extras(options));

            CreationOption Offer(JobDefinition job) => new(job.Id, job.Name, Sheet.Jobs.TryGetValue(job.Id, out var held) ? new($"niveau {held.Level}", $"level {held.Level}") : new("niveau 1, jamais prise", "level 1, never taken"));
            int more = options.GetValueOrDefault(Isekai.AdditionalJobs);
            var job = replay.Answer(new(new("Classe", "Job"), new("Quelle classe ?", "Which job?"), CreationInputKind.Choice)
                {
                    Options = [.. seen.Select(Offer)],
                    Default = Sheet.ActiveJob,
                    Help = more == 0 ? null : new("La première classe, celle que montre la carte d'âme.", "The first job, the one the Soul Card shows."),
                }, answer => more > 0 ? null : hero.Validate(Reset(options, shape, answer[0])))[0];
            if (more == 0)
                return Reset(options, shape, job);

            var others = seen.Where(j => j.Id != job).ToList();
            int count = Math.Min(more, others.Count);
            LocalizedText? error = null;
            var extras = replay.Ask(new(new("Classe", "Job"), new("Quelles autres classes actives ?", "Which other active jobs?"), CreationInputKind.MultiChoice)
                {
                    Options = [.. others.Select(Offer)],
                    Count = count,
                    Suggested = [.. Sheet.ExtraJobs.Append(Sheet.ActiveJob).Concat(others.Select(j => j.Id)).Where(id => others.Any(j => j.Id == id)).Distinct().Take(count)],
                }, answer => (error = answer.Distinct().Count() != count || answer.Count != count || answer.Any(a => others.All(j => j.Id != a))
                    ? new($"Choisissez {count} classe(s) de la liste.", $"Choose {count} job(s) of the list.") : hero.Validate(Reset(options, shape, job, answer))) is null ? answer : null, detail: () => error);
            return Reset(options, shape, job, extras);
        }
    }
}
