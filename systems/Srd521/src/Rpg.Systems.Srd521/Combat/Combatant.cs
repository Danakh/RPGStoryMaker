using Rpg.Localization;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

public enum CombatSide
{
    /// <summary>A character of the player's party, with a character sheet (the player character or a companion).</summary>
    Player,
    Enemy,
    /// <summary>
    /// A creature fighting on the party's side with a stat block and no sheet: an NPC following the hero (a follower), played
    /// by the tactics, never commanded; it may flee or die without the party losing.
    /// </summary>
    Ally,
}

/// <summary>
/// A participant of a <see cref="Fight"/>: a character of the player's party (the player character, or a companion
/// played by <see cref="CompanionTactics"/>), one monster, or an ally. Where it stands is known to the battlefield alone
/// (<see cref="Fight.Field"/>).
/// </summary>
public sealed partial class Combatant
{
    internal Combatant(string id, LocalizedText name, CombatSide side, MonsterDefinition? monster)
    {
        Id = id;
        Name = name;
        Side = side;
        Monster = monster;
    }

    /// <summary>"pc" for the player character, "companion-1"… for companions, "goblin-warrior-1"… for monsters.</summary>
    public string Id { get; }
    public LocalizedText Name { get; }
    public CombatSide Side { get; }
    public MonsterDefinition? Monster { get; }
    /// <summary>A character of the player's party (the player character or a companion), with a character sheet.</summary>
    public bool IsPlayer => Side == CombatSide.Player;
    /// <summary>The player character (not a companion).</summary>
    public bool IsHero => Id == Fight.HeroId;
    /// <summary>A companion of the player character, played by <see cref="CompanionTactics"/>.</summary>
    public bool IsCompanion => IsPlayer && !IsHero;
    /// <summary>On the party's side: a party character or an ally.</summary>
    public bool OnPartySide => Side != CombatSide.Enemy;
    /// <summary>An enemy of the party.</summary>
    public bool IsEnemy => Side == CombatSide.Enemy;
    /// <summary>A creature with a stat block fighting on the party's side (<see cref="CombatSide.Ally"/>).</summary>
    public bool IsAlly => Side == CombatSide.Ally;
    /// <summary>For an ally: id of the light source it holds lit (the follower's light), or null.</summary>
    public string? LightItemId { get; internal init; }
    /// <summary>For a creature summoned to the party's side: id of the combatant who summoned it; null otherwise.</summary>
    public string? SummonedBy { get; internal init; }
    /// <summary>What summoned it, the same for its replacement ("find-steed:thorin", <see cref="Rpg.Game.Rules.SummonedFollower.Key"/>); null otherwise.</summary>
    public string? SummonKey { get; internal set; }
    /// <summary>The Concentration spell that keeps a summoned creature here: it vanishes when the summoner's Concentration ends; null: until 0 HP.</summary>
    public string? SummonSpell { get; internal init; }
    /// <summary>The magic item that summoned it (<see cref="Definitions.SummonItemUse"/>): it leaves with the fight, never a follower; null otherwise.</summary>
    public string? SummonItem { get; internal init; }
    /// <summary>A summoned creature gone (its spell ended, replaced by a new one): out of the fight, not killed.</summary>
    public bool Vanished { get; internal set; }

    private Characters.CharacterSheet? ActorSheet;

    /// <summary>The character sheet of a party character, kept up to date during the fight (uses, spells, equipment).</summary>
    internal Characters.CharacterSheet Sheet
    {
        get => ActorSheet ?? throw new InvalidOperationException($"{Id} has no character sheet.");
        set => ActorSheet = value;
    }

    /// <summary>How a companion fights; null for the player character and monsters.</summary>
    public CompanionTactics? Tactics { get; internal init; }
    /// <summary>Name of the story's nonplayer character this enemy is (a foe of a written adventure); null for a plain monster.</summary>
    public string? Npc { get; internal init; }

    /// <summary>Name shown in fight views: a story NPC's name with its creature ("Grisk : Combattant gobelin"), else <see cref="Name"/>.</summary>
    public LocalizedText DisplayName => Npc is null || Monster is null
        ? Name
        : LocalizedText.Create(l => Name[l] + l.Pick(" : ", ": ") + Monster.Name[l]);

    public int Initiative { get; internal set; }
    public int InitiativeModifier { get; internal set; }
    public int HitPoints { get; internal set; }
    public int MaxHitPoints { get; internal set; }
    public int TemporaryHitPoints { get; internal set; }
    public int ArmorClass { get; internal set; }
    public ConditionState Conditions { get; internal set; } = ConditionState.None;

    /// <summary>For a party character in the saddle: id of the ally it rides (<see cref="Fight.Mount"/>); null on foot.</summary>
    public string? MountId { get; internal set; }
    /// <summary>For a rider: its controlled mount already took its action (Dash, Disengage, Dodge) this turn.</summary>
    public bool MountActionUsed { get; internal set; }

    /// <summary>
    /// Out of the fight: dead — or, for an enemy, alive but beaten (<see cref="KnockedOut"/>, <see cref="Surrendered"/>);
    /// <see cref="Killed"/> tells them apart.
    /// </summary>
    public bool Dead { get; internal set; }
    /// <summary>An enemy knocked out by a melee attack instead of killed (1 Hit Point, Unconscious): out of the fight, alive.</summary>
    public bool KnockedOut { get; internal set; }
    /// <summary>An enemy that gave up the fight after an Influence action (surrendered, or fled for a beast): out of the fight, alive.</summary>
    public bool Surrendered { get; internal set; }
    /// <summary>Dead for good (not knocked out nor surrendered).</summary>
    public bool Killed => Dead && !KnockedOut && !Surrendered && !Fled && !Vanished;
    /// <summary>An enemy whose morale broke and who got away (<see cref="Fight.MoraleDc"/>): out of the fight, alive.</summary>
    public bool Fled { get; internal set; }
    /// <summary>Its morale was tested in this fight (once).</summary>
    internal bool MoraleChecked { get; set; }
    /// <summary>Fleeing because its morale broke (not because of Fear or Turn Undead): it leaves the fight once far.</summary>
    internal bool Routed { get; set; }
    /// <summary>At 0 HP but no longer making death saving throws.</summary>
    public bool Stable { get; internal set; }
    public int DeathSaveSuccesses { get; internal set; }
    public int DeathSaveFailures { get; internal set; }

    public bool IsDown => Dead || HitPoints == 0;
    public bool Bloodied => !Dead && HitPoints <= MaxHitPoints / 2;

    /// <summary>No action, Bonus Action or Reaction (Incapacitated, or a condition that includes it).</summary>
    public bool Incapacitated => IsDown || Conditions.Active.Any(c => c is Condition.Incapacitated or Condition.Paralyzed
        or Condition.Petrified or Condition.Stunned or Condition.Unconscious);

    // State of the current turn.
    private bool _actionUsed, _bonusActionUsed, _reactionUsed;
    /// <summary>An action or a Bonus Action this turn, not both (Slowing Breath, which also leaves no Reaction; Devious Strikes' Daze).</summary>
    internal bool OneActionOnly => Slowed || Dazed;
    public bool ActionUsed { get => _actionUsed || (OneActionOnly && _bonusActionUsed); internal set => _actionUsed = value; }
    public bool BonusActionUsed { get => _bonusActionUsed || (OneActionOnly && _actionUsed); internal set => _bonusActionUsed = value; }
    public bool ReactionUsed { get => _reactionUsed || Slowed; internal set => _reactionUsed = value; }
    public int MovementLeft { get; internal set; }
    /// <summary>On a map: the player leaves its turns to its tactics (<see cref="Fight.Commanded"/>).</summary>
    public bool Delegated { get; internal set; }
    public bool Disengaged { get; internal set; }
    /// <summary>Dodge action: lasts until the start of the creature's next turn.</summary>
    public bool Dodging { get; internal set; }
    /// <summary>Attacks left in the current Attack action (Multiattack).</summary>
    public int AttacksLeft { get; internal set; }
    /// <summary>Ids of the attacks a monster made this turn with the Attack action (<see cref="Definitions.MultiattackTrait.Limits"/>).</summary>
    public IReadOnlyList<string> AttacksMade { get; internal set; } = [];
    internal int SneakAttackTurn { get; set; } = -1;
    internal int SavageAttackerTurn { get; set; } = -1;
    /// <summary>The turn Giant Ancestry's Fire's Burn, Frost's Chill or Hill's Tumble was last used (once per turn).</summary>
    internal int GiantBoonTurn { get; set; } = -1;
    internal int LifedrinkerTurn { get; set; } = -1;
    /// <summary>Steady Aim: Advantage on the next attack roll of this turn counter; -1 when not aiming.</summary>
    internal int SteadyAimTurn { get; set; } = -1;
    /// <summary>Boon of Combat Prowess, Peerless Aim: the turn counter it was last used, so it is not used again until the next turn; -1 when never used.</summary>
    internal int PeerlessAimTurn { get; set; } = -1;
    /// <summary>Boon of the Night Spirit, Merge with Shadows: Invisible until the start of the next turn (cleared in <c>Fight.BeginTurn</c>).</summary>
    internal bool NightSpiritHiding { get; set; }
    /// <summary>Arcane Apotheosis: the turn counter its one free Metamagic option (no Sorcery Points) was last used; -1 when never used.</summary>
    internal int ArcaneApotheosisTurn { get; set; } = -1;

    /// <summary>Cloak of Displacement: it took damage, so attacks no longer have Disadvantage until the start of its next turn.</summary>
    internal bool DisplacementSuppressed { get; set; }

    // Spells.
    /// <summary>Guiding Bolt: the next attack against this creature has Advantage until this turn counter.</summary>
    internal int GuidedUntilTurn { get; set; } = -1;
    /// <summary>Sleep: 1 = Incapacitated, saves again at the start of its turn; 2 = Unconscious until damaged or the spell ends.</summary>
    internal int SleepStage { get; set; }
    internal int SleepDc { get; set; }
    /// <summary>
    /// A sleep that damage ends (and a shake, unless the poison says otherwise): the poison's item id (Essence of Ether, Oil of
    /// Taggit, Spider's Sting: Unconscious "while Poisoned in this way"), or <see cref="Fight.SlumberId"/> for a monster's
    /// (Sleep Breath, Nightmare); null otherwise.
    /// </summary>
    internal string? PoisonSleep { get; set; }
    /// <summary>
    /// A condition ended by a save repeated at the end of each of its turns (Hold Person, Blindness/Deafness, a monster's
    /// action): the DC; 0 when none. <see cref="HoldCondition"/> / <see cref="HoldAbility"/>: null = Paralyzed / Wisdom (Hold Person, older saves).
    /// </summary>
    internal int HoldDc { get; set; }
    internal Condition? HoldCondition { get; set; }
    internal Abilities.Ability? HoldAbility { get; set; }
    /// <summary>The condition a failed repeated save turns <see cref="HoldCondition"/> into (Petrifying Gaze: Petrified), ending the repeats; null otherwise.</summary>
    internal Condition? HoldWorsens { get; set; }
    /// <summary>Conditions a monster inflicted that end by themselves at the start or end of a turn.</summary>
    internal IReadOnlyList<TimedCondition> TimedConditions { get; set; } = [];
    /// <summary>Conditions a monster inflicted on this party character that outlast the fight, poured on its sheet's clock at the end (<see cref="Fight.ResultingSheetOf"/>) if it still has them.</summary>
    internal IReadOnlyList<LastingCondition> LastingConditions { get; set; } = [];
    /// <summary>Monster effects this creature saved against and is immune to for 24 hours: "monster id:action id" ("aura" for an aura).</summary>
    internal IReadOnlyList<string> ImmuneTo { get; set; } = [];
    /// <summary>A monster with Regeneration took Acid or Fire damage: it doesn't regenerate on its next turn.</summary>
    internal bool RegenerationStopped { get; set; }
    /// <summary>Effects of monsters' actions that are not conditions (Slowing Breath, Weakening Breath).</summary>
    internal IReadOnlyList<Hindrance> Hindrances { get; set; } = [];
    /// <summary>Dust of Sneezing and Choking: choking while its condition lasts (1 Exhaustion level at the end of each of its turns).</summary>
    internal bool Choking { get; set; }
    /// <summary>Exhaustion levels gained from choking, all removed when it can breathe again.</summary>
    internal int ChokingExhaustion { get; set; }
    public bool Slowed => Has(Definitions.MonsterHindrance.Slowed);
    public bool Weakened => Has(Definitions.MonsterHindrance.Weakened);
    internal bool Has(Definitions.MonsterHindrance kind) => Hindrances.Any(h => h.Kind == kind);
    /// <summary>Rampage: it just damaged a creature that was already Bloodied, during its turn (not saved: the turn of a monster runs at once).</summary>
    internal bool RampageReady { get; set; }
    /// <summary>Size categories lost by splitting (Split).</summary>
    internal int Shrink { get; set; }
    /// <summary>The combatant it split from (Split) or was severed from (Loathsome Limbs): it is worth no XP of its own.</summary>
    internal string? SplitFrom { get; set; }
    /// <summary>A party character turned into this monster (a lycanthrope's curse at 0 Hit Points): out of the party, <see cref="Dead"/> too.</summary>
    public string? BecameMonster { get; internal set; }
    /// <summary>Loathsome Limbs: damage of the trait's type taken during the current turn (anyone's).</summary>
    internal int LimbDamage { get; set; }
    /// <summary>Shape-Shift: the id of the form a shape-shifter has taken; null = its true form.</summary>
    public string? Form { get; internal set; }
    /// <summary>The ghost's Possession: the body this monster is inside (it can't be targeted), or null.</summary>
    public string? Possessing { get; internal set; }
    /// <summary>The monster possessing this party character (Incapacitated, its body driven by the monster), or null.</summary>
    public string? PossessedBy { get; internal set; }
    /// <summary>Loathsome Limbs: limbs missing, each an Exhaustion level, until it regains Hit Points.</summary>
    internal int SeveredLimbs { get; set; }
    /// <summary>Turn Undead: turned (Frightened, Incapacitated, it flees) until the end of this round; 0 when not turned.</summary>
    internal int TurnedUntilRound { get; set; }
    /// <summary>The monster that charmed this party character with a spell or an action (read only while Charmed): it can't attack that monster.</summary>
    public string? CharmedBy { get; internal set; }
    /// <summary>Which damage ends the Charmed condition of <see cref="CharmedBy"/> (Charm Person: any from the charmer's side; a curse: none).</summary>
    internal CharmBreak CharmBreak { get; set; }
    /// <summary>The Charmed condition is a domination (Dominate Person): the character obeys its charmer and loses its turns.</summary>
    public bool Dominated { get; internal set; }
    /// <summary>Command ("Halt"): does nothing on its next turn.</summary>
    internal bool SkipTurn { get; set; }
    /// <summary>Conditions imposed by a Concentration spell (see <see cref="ConcentrationBy"/>), removed when it ends.</summary>
    internal IReadOnlyList<string> SpellConditions { get; set; } = [];

    /// <summary>A monster's spells cast with a daily limit (<see cref="MonsterSpellDefinition.PerDay"/>): spell id → casts.</summary>
    internal IReadOnlyDictionary<string, int> SpellsCast { get; set; } = new Dictionary<string, int>();
    /// <summary>
    /// A monster's Concentration spell (its id), whose conditions on party characters (<see cref="ConcentrationBy"/> = this
    /// monster) end with it; null when it concentrates on nothing.
    /// </summary>
    internal string? Concentration { get; set; }
    /// <summary>A monster blessed by another monster's Bless (that monster's id): +1d4 to its attack rolls and saving throws.</summary>
    internal string? BlessedBy { get; set; }
    /// <summary>A monster warded by a monster's Sanctuary: the spell save DC an attacker's Wisdom save must beat (0: none).</summary>
    internal int SanctuaryDc { get; set; }
    /// <summary>A creature without a sheet made Invisible by a party character's dust (Dust of Disappearance) until it attacks, deals damage or casts a spell.</summary>
    internal bool ItemInvisible { get; set; }
    /// <summary>A party character played pipes calling creatures this turn (Pipes of the Sewers): the swarms it sways stay friendly.</summary>
    internal bool PlayedPipes { get; set; }
    /// <summary>An enemy: the party characters that attacked or harmed it (rats are no longer Indifferent to the piper, <see cref="Fight.IndifferentTo"/>).</summary>
    internal IReadOnlyList<string> ThreatenedBy { get; set; } = [];
    /// <summary>Player character: Shield (+5 AC) until the start of its next turn.</summary>
    internal bool ShieldActive { get; set; }
    /// <summary>Player character: turn when a spell slot was expended (one per turn).</summary>
    internal int SlotSpentTurn { get; set; } = -1;
    internal int ResistanceTurn { get; set; } = -1;
    /// <summary>Spirit Guardians: turn counter of this creature's last save against it (once per turn).</summary>
    internal int GuardiansTurn { get; set; } = -1;
    /// <summary>Confusion: the save DC of a confused creature (0 when not), repeated at the end of its turns.</summary>
    internal int ConfusedDc { get; set; }

    /// <summary>Rounds a dead party character has been dead in this fight (Revivify works within 10: one minute).</summary>
    internal int DeadRounds { get; set; }
    /// <summary>Phantasmal Killer: the damage dealt again each time the repeated save of <see cref="HoldDc"/> fails, its type and its spell id.</summary>
    internal string? HoldDamage { get; set; }
    internal Definitions.DamageType? HoldDamageType { get; set; }
    internal string? HoldSpell { get; set; }
    /// <summary>Player character: Haste's additional action (one weapon attack, Dash or Disengage) used this turn.</summary>
    internal bool HasteActionUsed { get; set; }
    /// <summary>Player character: Haste ended, Incapacitated with a Speed of 0 during its next turn (true until then).</summary>
    internal bool Lethargic { get; set; }
    /// <summary>Player character: this turn is the one of Haste's lethargy.</summary>
    internal bool LethargyActive { get; set; }
    /// <summary>Player character: turn counter of a free move (Tactical Shift, Withdraw, Remarkable Athlete): the next retreat provokes no Opportunity Attack.</summary>
    internal int FreeRetreatTurn { get; set; } = -1;
    /// <summary>Player character: Cunning Strike effect ("trip", "withdraw"…) added to this turn's Sneak Attack.</summary>
    internal string? CunningStrike { get; set; }
    /// <summary>Player character: a second Cunning Strike effect (Improved Cunning Strike), added with the first.</summary>
    internal string? CunningStrike2 { get; set; }
    /// <summary>Player character: Rage is active.</summary>
    public bool Raging { get; internal set; }
    /// <summary>Player character: turn counter when the Rage was last entered or extended (it ends at the end of a turn without either).</summary>
    internal int RageKeptTurn { get; set; } = -1;
    /// <summary>Player character: Reckless Attack until the start of its next turn.</summary>
    public bool Reckless { get; internal set; }
    internal int FrenzyTurn { get; set; } = -1;
    /// <summary>Player character: Brutal Strike effect ("forceful", "hamstring"…) planned for the next Strength attack roll of this turn.</summary>
    internal string? BrutalStrike { get; set; }
    /// <summary>Player character: a second Brutal Strike effect (Improved Brutal Strike, greater, level 17), added with the first.</summary>
    internal string? BrutalStrike2 { get; set; }
    /// <summary>Turn counter when a Brutal Strike was last made (one per turn).</summary>
    internal int BrutalStrikeTurn { get; set; } = -1;
    /// <summary>Player character: Tactical Master's mastery ("push", "sap", "slow") for the next attack with a mastery weapon of this turn.</summary>
    internal string? TacticalMaster { get; set; }
    /// <summary>Player character (Monk): Quivering Palm's 4 Focus Points will be spent on the next Unarmed Strike hit.</summary>
    internal bool QuiveringPalmPending { get; set; }
    /// <summary>Player character (Monk): id of the creature under Quivering Palm's vibrations (only one at a time).</summary>
    internal string? QuiveringPalmTargetId { get; set; }
    /// <summary>Player character (Monk): Superior Defense is active (Resistance to all damage but Force) through this round (0 = inactive), ended early by Incapacitated.</summary>
    internal int MonkSuperiorDefenseUntilRound { get; set; }
    /// <summary>Id of the party character whose Hamstring Blow cuts this creature's Speed by 15 feet until the start of that character's next turn.</summary>
    internal string? HamstrungBy { get; set; }
    /// <summary>Player character: smite spell prepared for the next melee hit of this turn, and the spell slot level asked (null = lowest).</summary>
    internal string? PendingSmite { get; set; }
    internal int? PendingSmiteSlot { get; set; }
    /// <summary>Searing Smite: damage dice taken at the start of each of its turns (until a Constitution save), and the save DC.</summary>
    internal string? SearingDice { get; set; }
    internal int SearingDc { get; set; }
    /// <summary>Shining Smite: attack rolls against this creature have Advantage (while the spell lasts).</summary>
    internal bool Shining { get; set; }
    /// <summary>What the next hit of this turn spends of the magic weapon in hand, "item id:option" (a number of charges, a daily property: <see cref="Fight.ReadiedHits"/>).</summary>
    internal string? ReadiedHit { get; set; }
    /// <summary>Sword of Wounding: it can't regain Hit Points until a Constitution save against this DC, repeated at the end of its turns, succeeds (0 = not wounded).</summary>
    public int WoundDc { get; internal set; }
    /// <summary>Staff of Withering: Disadvantage on ability checks and saving throws using Strength or Constitution for the rest of the fight.</summary>
    public bool Withered { get; internal set; }
    /// <summary>Damage it takes at the end of its next turn (Acid Arrow, Vitriolic Sphere).</summary>
    internal IReadOnlyList<DelayedDamage> DelayedDamage { get; set; } = [];
    /// <summary>Burning (Alchemist's Fire): 1d4 Fire damage at the start of each of its turns until put out.</summary>
    public bool Burning { get; internal set; }
    /// <summary>Covered in oil until the end of this round (0 = not): the next Fire damage deals 5 Fire damage more.</summary>
    public int OiledUntilRound { get; internal set; }
    /// <summary>Marked by the player character's Hunter's Mark.</summary>
    public bool Marked { get; internal set; }
    /// <summary>Cursed by the player character's Hex.</summary>
    public bool Hexed { get; internal set; }
    /// <summary>Ensnaring Strike: damage dice taken at the start of each of its turns while Restrained.</summary>
    internal string? EnsnaredDice { get; set; }
    internal int ColossusTurn { get; set; } = -1;
    internal int HordeTurn { get; set; } = -1;
    /// <summary>Player character: Stunning Strike readied for the next Monk hit of this turn; turn it was used.</summary>
    internal bool StunPending { get; set; }
    internal int StunTurn { get; set; } = -1;
    /// <summary>Player character: Hurl Through Hell planned for the next hit of this turn; turn it was used (once per turn).</summary>
    internal bool PendingHurl { get; set; }
    internal int HurlTurn { get; set; } = -1;
    /// <summary>Id of the party character whose Stunning Strike stuns it, until the start of that character's next turn; null otherwise.</summary>
    internal string? StunnedBy { get; set; }
    /// <summary>
    /// Id of the party character whose Concentration spell imposed this creature's spell effects (conditions, marks, Hold
    /// Person, Faerie Fire…): they end with that spell. Null: the player character (older saves) or none. On a party
    /// character: the monster whose Concentration spell (<see cref="Concentration"/>) imposed its <see cref="SpellConditions"/>.
    /// </summary>
    internal string? ConcentrationBy { get; set; }
    /// <summary>Saved against Stunning Strike: the next attack roll against it has Advantage (until the player character's next turn).</summary>
    internal bool Staggered { get; set; }
    /// <summary>Player character: the Beast (monster id) of the Wild Shape form, or null.</summary>
    public string? WildShapeForm { get; internal set; }
    /// <summary>Player character: Innate Sorcery is active.</summary>
    public bool InnateSorcery { get; internal set; }
    /// <summary>Player character: Extended Spell on the Concentration spell (Advantage on the saves to keep it).</summary>
    internal bool ExtendedConcentration { get; set; }
    /// <summary>Frightened by the player character's Fear: flees on its turns.</summary>
    internal bool Fleeing { get; set; }
    /// <summary>Player character: Open Hand Technique effect of the Flurry of Blows being made.</summary>
    internal string? OpenHandEffect { get; set; }
    /// <summary>Player character: Sacred Weapon (Oath of Devotion) is active.</summary>
    public bool SacredWeapon { get; internal set; }
    /// <summary>Player character: Steady Aim was used this turn (Speed 0 until its end).</summary>
    internal bool SteadyAimSpeedZero { get; set; }
    /// <summary>Player character: Action Surge used this turn (its additional action cannot be a Magic action).</summary>
    internal bool SurgeUsed { get; set; }
    internal bool CleaveUsed { get; set; }
    internal bool NickUsed { get; set; }
    /// <summary>Player character: the turn's free object interaction is used (drawing or putting away a weapon).</summary>
    internal bool FreeInteractionUsed { get; set; }
    /// <summary>Player character: attacks of the Attack action made this turn whose weapon allowance is not used yet.</summary>
    internal int AttackManipulations { get; set; }
    internal bool LightExtraAttackUsed { get; set; }
    /// <summary>Light weapon used with the Attack action this turn (enables the Light property's extra attack).</summary>
    internal string? LightAttackItemId { get; set; }

    // Maneuvers (Unarmed Strike options, Help, Hide, Influence, Knocking Out).
    /// <summary>Id of the party character grappling this enemy (it has the Grappled condition), or null.</summary>
    public string? GrappledBy { get; internal set; }
    /// <summary>Escape DC of the grapple (8 + the grappler's Strength modifier + Proficiency Bonus).</summary>
    internal int GrappleDc { get; set; }
    /// <summary>Ability checks made to escape the grapple have Disadvantage (the mimic).</summary>
    internal bool GrappleEscapeDisadvantage { get; set; }
    /// <summary>Grappler's Punch and Grab: turn counter when it was last used (once per turn).</summary>
    internal int PunchAndGrabTurn { get; set; } = -1;
    /// <summary>Id of the party character whose Help action gives Advantage to the next attack of an ally against this enemy, or null.</summary>
    public string? HelpedBy { get; internal set; }
    /// <summary>A party character hidden by the Hide action: its Dexterity (Stealth) total, the DC to find it; 0 when not hidden.</summary>
    public int HideDc { get; internal set; }
    /// <summary>A party character knocking enemies out instead of killing them with its melee attacks.</summary>
    public bool NonLethal { get; internal set; }
    /// <summary>An enemy already urged to give up by an Influence action that failed (not again in this fight).</summary>
    internal bool InfluenceTried { get; set; }

    // Ready and Study actions.
    /// <summary>A party character holding a readied attack (Ready action) until the start of its next turn.</summary>
    public bool Readied { get; internal set; }
    /// <summary>The attack readied (null: the best one when the trigger occurs).</summary>
    internal string? ReadiedOption { get; set; }
    /// <summary>The enemy whose approach or attack triggers the readied attack (null: any enemy).</summary>
    internal string? ReadiedTarget { get; set; }
    /// <summary>A spell cast with the Ready action and held (Concentration) until released by the Reaction; null for an attack.</summary>
    internal string? ReadiedSpell { get; set; }
    /// <summary>How the held spell was paid (its spell slot level for a slot).</summary>
    internal Magic.CastCost ReadiedSpellCost { get; set; }
    internal int ReadiedSpellSlot { get; set; }

    /// <summary>Id of the monster that swallowed this party character (Blinded, Restrained, Total Cover outside), or null.</summary>
    public string? SwallowedBy { get; internal set; }
    /// <summary>Round when it was swallowed (the giant frog digests at the end of its next turn).</summary>
    internal int SwallowedRound { get; set; }
    /// <summary>A Transparent monster (the gelatinous cube) that has moved, acted or been struck: the party has seen it.</summary>
    public bool Noticed { get; internal set; }
    /// <summary>An enemy whose kind a party character already studied in this fight (Study action), successfully or not.</summary>
    internal bool Studied { get; set; }

    // Weapon mastery effects.
    internal string? VexTargetId { get; set; }
    internal int VexTurns { get; set; }
    internal string? SappedBy { get; set; }
    internal string? SlowedBy { get; set; }

    // Martial levels 11 to 15.
    /// <summary>Fighter Studied Attacks: id of the creature this missed attack gives Advantage against, until <see cref="StudiedTurns"/> run out.</summary>
    internal string? StudiedTargetId { get; set; }
    internal int StudiedTurns { get; set; }
    /// <summary>Id of the Barbarian whose Improved Brutal Strike's Staggering Blow bars this creature from Opportunity Attacks, until the start of that Barbarian's next turn.</summary>
    internal string? StaggeringBlowBy { get; set; }
    /// <summary>Staggering Blow: this creature's next saving throw has Disadvantage (one-shot).</summary>
    internal bool StaggeringBlowDisadvantage { get; set; }
    /// <summary>Id of the Barbarian whose Improved Brutal Strike's Sundering Blow gives +5 to the next attack roll made by another creature against this one (one-shot), until the start of that Barbarian's next turn.</summary>
    internal string? SunderingBlowBy { get; set; }
    /// <summary>Rogue Devious Strikes, Daze: on this creature's next turn (set at the end of the Rogue's), it can only move, act or take a Bonus Action, not several.</summary>
    internal bool DazedPending { get; set; }
    /// <summary>Daze is in effect during this creature's current turn.</summary>
    internal bool Dazed { get; set; }

    public override string ToString() => Id;
}
