using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Light in a fight (SRD "Vision and Light", "Unseen Attackers and Targets"). The place's light (<see cref="Light"/>) holds
/// everywhere, brightened around the character by their lights (<see cref="Vision.Lights"/>: a torch in hand or set down at
/// their feet, the Light cantrip), measured at each enemy's distance from them. A creature in Darkness
/// is unseen by those whose Darkvision does not reach it: attacks against a target the attacker can't see have Disadvantage,
/// attacks by an attacker the target can't see have Advantage. Setting a light source down costs nothing; taking one in hand
/// (from the pack or the ground) is a manipulation, like drawing a weapon.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The light where the fight happens, before the character's own lights.</summary>
    public LightLevel Light { get; private init; } = LightLevel.Bright;

    /// <summary>The fight takes place in sunlight (outdoors by day): monsters with Sunlight Sensitivity fare worse.</summary>
    public bool Sunlight { get; private init; }
    /// <summary>
    /// An underwater fight (SRD "Underwater Combat"): melee weapon attacks of a creature without a Swim Speed have Disadvantage
    /// unless Piercing, ranged weapon attacks miss beyond their normal range and have Disadvantage within it, everything has
    /// Resistance to Fire. The game's reading of movement: a creature swims at its Swim Speed, or half its Speed without one.
    /// </summary>
    public bool Underwater { get; private init; }

    /// <summary>
    /// The fight happens in a legendary monster's lair: more Legendary Action uses and Legendary Resistance uses a day
    /// (<see cref="Definitions.MonsterLegendaryActions.UsesInLair"/>, <see cref="Definitions.LegendaryResistanceTrait.PerDayInLair"/>),
    /// more XP on a victory (<see cref="ExperienceOf(Combatant, bool)"/>). The SRD 5.2.1 has no separate lair actions.
    /// </summary>
    public bool Lair { get; private init; }

    /// <summary>The party's lights now (held, set down here, Light cantrip): the party stands together.</summary>
    public IReadOnlyList<CarriedLight> Lights => [.. Party.SelectMany(p => Vision.Lights(p.Sheet, _catalog)), .. AllyLights];

    /// <summary>The lights the followers hold (a torch): allies while they stand, bystanders throughout.</summary>
    private IEnumerable<CarriedLight> AllyLights => Allies.Where(a => !a.Dead).Select(a => (Holder: a.Name[Language.French], a.LightItemId))
        .Concat(Bystanders.Select(b => (Holder: b.Name, b.LightItemId)))
        .Where(x => x.LightItemId is { } id && _catalog.Items.GetValueOrDefault(id) is GearDefinition { Light: not null })
        .Select(x => (Gear: (GearDefinition)_catalog.Items[x.LightItemId!], x.Holder))
        .Select(x => new CarriedLight(LocalizedText.Create(l => $"{x.Gear.Name[l]} ({x.Holder})"), x.Gear.Light!, false));

    /// <summary>The light where <paramref name="c"/> stands.</summary>
    public LightLevel LightAt(Combatant c) => Light == LightLevel.Bright ? LightLevel.Bright : Grid is not null ? LightOnMap(c) : Vision.LightAt(Light, Lights, FromLights(c));

    /// <summary>How far <paramref name="c"/> stands from the party's lights, which are with the player character: 0 for those of the party around them.</summary>
    private int FromLights(Combatant c) => c.OnPartySide && !Apart(c) ? 0 : Distance(Player, c);

    private readonly Dictionary<string, int> _darkvision = [];

    /// <summary>Darkvision range in feet: a party character's (the better of theirs and their Wild Shape beast's), a monster's.</summary>
    public int DarkvisionOf(Combatant c) => c.IsPlayer
        // The sheet's range is kept for the fight: sight is read for every attack, and evaluating a sheet is not cheap.
        ? Math.Max(_darkvision.TryGetValue(c.Id, out var range) ? range : _darkvision[c.Id] = StatsOf(c).Darkvision, WildShapeBeastOf(c)?.Darkvision ?? 0)
        : CreatureOf(c).Darkvision;

    /// <summary>
    /// Whether <paramref name="viewer"/> sees <paramref name="target"/> as far as light goes (conditions such as Blinded or
    /// Invisible are applied separately). Enemies see each other.
    /// </summary>
    /// <param name="feet">How far apart they are, when it is not where they are now (planning a move).</param>
    public bool CanSee(Combatant viewer, Combatant target, int? feet = null)
    {
        if (Grid is not null && !Grid.Sees(viewer, target))
            return false;
        if (viewer != target && viewer.OnPartySide != target.OnPartySide && Fogged(viewer, target))
            return viewer.IsPlayer && StatsOf(viewer).FeralSensesSource is not null && (feet ?? Distance(viewer, target)) <= 30;
        if (Light == LightLevel.Bright || viewer == target || viewer.OnPartySide == target.OnPartySide)
            return true;
        int distance = feet ?? Distance(viewer, target);
        // Feral Senses (Ranger level 18): Blindsight 30 feet, independent of light.
        if (viewer.IsPlayer && StatsOf(viewer).FeralSensesSource is not null && distance <= 30)
            return true;
        var light = target.OnPartySide || Grid is not null ? LightAt(target) : Vision.LightAt(Light, Lights, distance);
        return Vision.CanSee(light, DarkvisionOf(viewer), distance);
    }

    /// <summary>
    /// Whether <paramref name="viewer"/> sees <paramref name="target"/> despite the Invisible condition: See Invisibility or
    /// True Seeing on the viewer, Boon of Truesight (<c>boon-of-truesight</c>: the game's rule, its 60-foot range is not enforced,
    /// like the other light prerequisites this engine does not check), or the target in the Bright Light of a light revealing
    /// the invisible (Lantern of Revealing, lit and unhooded).
    /// </summary>
    public bool SeesInvisible(Combatant viewer, Combatant target) =>
        HasEffect(viewer, Magic.Spellcasting.SeeInvisibilityEffect) || HasEffect(viewer, "true-seeing")
        || (viewer.IsPlayer && StatsOf(viewer).Feats.Contains(BoonOfTruesight)) || Revealed(target)
        // Feral Senses (Ranger level 18): Blindsight 30 feet also perceives an Invisible creature within its range.
        || (viewer.IsPlayer && StatsOf(viewer).FeralSensesSource is not null && Distance(viewer, target) <= 30);

    /// <summary>Whether <paramref name="c"/> stands in the Bright Light of a light revealing Invisible creatures (the party's lights).</summary>
    public bool Revealed(Combatant c)
    {
        if (Grid is not null)
            return LightsByHolder().Any(x => x.Lights.Any(light => light.Light.RevealsInvisible && Distance(x.Holder, c) <= light.Light.Bright) && Grid.Sees(x.Holder, c));
        int feet = FromLights(c);
        return Lights.Any(x => x.Light.RevealsInvisible && feet <= x.Light.Bright);
    }

    /// <summary>Disadvantage against a target the attacker can't see, Advantage for an attacker the target can't see.</summary>
    private void AddLightModifiers(D20TestSetup setup, Combatant attacker, Combatant target, int feet)
    {
        if (Light == LightLevel.Bright)
            return;
        if (!CanSee(attacker, target, feet))
            setup.AddAdvantage(new("cible invisible dans les Ténèbres", "target unseen in Darkness"), RollMode.Disadvantage);
        if (!CanSee(target, attacker, feet) && !target.Incapacitated)
            setup.AddAdvantage(new("attaquant invisible dans les Ténèbres", "attacker unseen in Darkness"), RollMode.Advantage);
    }

    /// <summary>The fight's light, for the log and the status ("Ténèbres ; Torche : … ; dans le noir pour vous : Loup (loin).").</summary>
    public LocalizedText? LightingText => Light == LightLevel.Bright ? null : LocalizedText.Create(l =>
    {
        var parts = new List<string> { Vision.Name(Light)[l] };
        var lights = Lights;
        parts.AddRange(lights.Select(x => Vision.Describe(x)[l]));
        if (lights.Count == 0)
            parts.Add(l.Pick($"{Player.Name[l]} n’a aucune lumière", $"{Player.Name[l]} has no light"));
        int darkvision = DarkvisionOf(Player);
        if (darkvision > 0)
            parts.Add(l.Pick($"Vision dans le noir {RulesText.Distance(darkvision, l)}", $"Darkvision {RulesText.Distance(darkvision, l)}"));
        var unseen = Enemies.Where(e => !e.Dead && !CanSee(Player, e)).Select(e => e.DisplayName[l]).ToList();
        if (unseen.Count > 0)
            parts.Add(l.Pick("invisibles pour vous : ", "unseen by you: ") + string.Join(", ", unseen));
        var blind = Enemies.Where(e => !e.Dead && !CanSee(e, Player)).Select(e => e.DisplayName[l]).ToList();
        if (blind.Count > 0)
            parts.Add(l.Pick("ne vous voient pas : ", "can't see you: ") + string.Join(", ", blind));
        return l.Pick("Lumière : ", "Light: ") + string.Join(" ; ", parts) + ".";
    });

    /// <summary>Logs the fight's light at its start, when it is not bright.</summary>
    private void SayLighting()
    {
        // Rendered now: the log keeps how it was at the start.
        if (LightingText is { } text)
            Say(new LocalizedText(text[Language.French], text[Language.English]));
        var sensitive = Enemies.Concat(Allies).Where(c => c.Monster?.Traits.OfType<SunlightSensitivityTrait>().Any() == true).Select(c => c.Monster!.Name).DistinctBy(n => n.French).ToList();
        if (Underwater)
            Say(new LocalizedText("Combat sous l’eau : sans Vitesse de nage, Désavantage aux attaques d’arme au corps à corps qui n’infligent pas de dégâts perforants ; attaques d’arme à distance ratées au-delà de la portée normale, Désavantage en deçà ; Résistance aux dégâts de feu pour tous.",
                "Underwater fight: without a Swim Speed, Disadvantage on melee weapon attacks that don’t deal Piercing damage; ranged weapon attacks miss beyond normal range, Disadvantage within it; Resistance to Fire damage for everyone."));
        if (Lair)
            Say(new LocalizedText("Combat dans l’antre d’un monstre légendaire : utilisations d’action Légendaire et de Résistance légendaire accrues, PX de victoire accrus.",
                "Fight in a legendary monster's lair: more Legendary Action and Legendary Resistance uses, more victory XP."));
        if (Sunlight && sensitive.Count > 0)
            Say(LocalizedText.Create(l => l.Pick("Lumière du soleil : ", "Sunlight: ") + string.Join(", ", sensitive.Select(n => n[l]))
                + l.Pick(" subit le Désavantage aux tests de caractéristique et aux jets d’attaque (Sensibilité au soleil).",
                    " has Disadvantage on ability checks and attack rolls (Sunlight Sensitivity).")));
    }

    /// <summary>Light sources held by the character (once each).</summary>
    public IReadOnlyList<ItemDefinition> HeldLights => ActorSheet.Inventory.Where(e => e.Equipped)
        .Select(e => _catalog.Items.GetValueOrDefault(e.ItemId)).Where(Vision.IsLightSource).OfType<ItemDefinition>().Distinct().ToList();

    /// <summary>Light sources lying at the character's feet (once each).</summary>
    public IReadOnlyList<ItemDefinition> GroundLights => ActorSheet.Ground
        .Select(e => _catalog.Items.GetValueOrDefault(e.ItemId)).Where(Vision.IsLightSource).OfType<ItemDefinition>().Distinct().ToList();

    /// <summary>Light sources in the pack (once each).</summary>
    public IReadOnlyList<ItemDefinition> PackLights => Vision.UnlitLights(ActorSheet, _catalog);

    /// <summary>Whether the character can set down a light source now (their turn, not Incapacitated): it costs nothing.</summary>
    public bool CanDrop => PlayerCanHandle;

    /// <summary>Sets down a held light source (or other held gear) at the character's feet, lit: free.</summary>
    public void Drop(string item)
    {
        var c = EnsureHandling();
        var (sheet, note) = Equipment.Drop(ActorSheet, _catalog, item);
        ActorSheet = sheet;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} (gratuit) : {note[l]}", $"{c.Name[l]} (free): {note[l]}")));
    }

    /// <summary>Whether the character can lower or raise a lantern's hood now: their turn, the Bonus Action unused.</summary>
    public bool CanHood => PlayerCanHandle && !Actor.BonusActionUsed;

    /// <summary>Pact of the Blade (Bonus Action): bonds with a melee weapon, or conjures one into the hand.</summary>
    public void BondPactWeapon(string weapon)
    {
        var c = EnsureHandling();
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        var (sheet, note) = PactWeapon.Bond(Stats(), _catalog, weapon, inHand: true);
        ActorSheet = sheet;
        c.BonusActionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} (action Bonus) : {note[l]}", $"{c.Name[l]} (Bonus Action): {note[l]}")));
    }

    /// <summary>Lowers (or raises) the hood of a lit Hooded Lantern: a Bonus Action.</summary>
    public void Hood(string item)
    {
        var c = EnsureHandling();
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        var (sheet, note) = LightSources.Hood(ActorSheet, _catalog, item);
        ActorSheet = sheet;
        c.BonusActionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} (action Bonus) : {note[l]}", $"{c.Name[l]} (Bonus Action): {note[l]}")));
    }

    /// <summary>What <paramref name="evaluate"/> gives with the held light source <paramref name="itemId"/> set down (tactics).</summary>
    internal T IfDropped<T>(string itemId, Func<T> evaluate) => WithSheet(Equipment.Drop(ActorSheet, _catalog, itemId).Sheet, evaluate);

    /// <summary>Takes a light source lying at the character's feet into a free hand: a manipulation, else the Utilize action.</summary>
    public void PickUp(string item)
    {
        var c = EnsureHandling();
        var (sheet, note) = Equipment.PickUp(ActorSheet, _catalog, item, inHand: true, freeHandsOnly: true);
        var cost = SpendHandling(c);
        ActorSheet = sheet;
        Say(LocalizedText.Create(l => $"{c.Name[l]} ({cost[l]}) : {note[l]}"));
    }
}
