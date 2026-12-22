namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// How a bot uses a skill in a fight
/// </summary>
public enum BotSkillUse
{
    /// <summary>Cast on the enemy the bot is fighting</summary>
    Attack,

    /// <summary>Cast on the bot itself to hit what stands around it, only with the enemy in melee reach</summary>
    AttackNear,

    /// <summary>Cast on the bot itself whenever it is ready during a fight</summary>
    SelfBuff,

    /// <summary>Cast on the bot itself when its health is low</summary>
    SelfHeal,

    /// <summary>
    /// A skill that stays on until it is cast again, such as a song: switched on in a fight and off after it.
    /// Not written in the table, a buff the game data marks as a toggle becomes this by itself.
    /// </summary>
    Toggle,

    /// <summary>Cast by a tank to pull a mob off somebody else in its party</summary>
    Taunt,

    /// <summary>Cast on a dead party member once the fight is over</summary>
    Revive,

    /// <summary>Cast on the bot itself when it is rooted, stunned, asleep or silenced</summary>
    BreakFree,

    /// <summary>Never used: escapes, taunts, pulls of other players' mobs, anything that needs a place on the ground</summary>
    Avoid
}

/// <summary>
/// One line of a skill tree's rotation
/// </summary>
/// <param name="Name">English name of the skill, as the game shows it</param>
/// <param name="Use">How the bot uses it</param>
/// <param name="Priority">Lower is used first when several skills are ready</param>
/// <param name="RecastSeconds">For a self buff: shortest time before it is cast again. Buffs that last half an hour
/// have a cooldown of a few seconds, so the cooldown cannot be what decides.</param>
public readonly record struct BotSkillRule(string Name, BotSkillUse Use, int Priority = 50, int RecastSeconds = 25);

/// <summary>
/// Which skills a bot uses and in what order, per skill tree. The game data says what a skill costs and whom it can
/// target, but not what it is good for: that part is player knowledge and is written down here by hand,
/// checked on 2026-12-21 against the skill tree pages of wiki.aa-classic.com. That wiki describes a later game
/// version than 1.2, so it lists skills this server does not have and names a few differently; both names are kept.
/// Skills are named, not numbered, and matched against the server's own skill names when the server runs,
/// so a name that this game version does not have is simply never matched.
/// A learned skill that is not listed here is still used, after the listed ones, when it is a plain attack on one enemy.
/// </summary>
public static class BotRotations
{
    /// <summary>Priority of a plain attack skill that has no rule of its own</summary>
    public const int UnlistedPriority = 100;

    private static readonly BotSkillRule[] s_rules =
    [
        // Battlerage: close the gap, trip, then spend the trip
        new("Charge", BotSkillUse.Attack, 10),
        new("Tiger Strike", BotSkillUse.Attack, 15),
        new("Sunder Earth", BotSkillUse.AttackNear, 25),
        new("Precision Strike", BotSkillUse.Attack, 30),
        new("Whirlwind Slash", BotSkillUse.AttackNear, 40),
        new("Terrifying Roar", BotSkillUse.AttackNear, 45),
        new("Triple Slash", BotSkillUse.Attack, 60),
        new("Behind Enemy Lines", BotSkillUse.Attack, 12),
        // Frenzy stuns its user when it runs out
        new("Frenzy", BotSkillUse.Avoid),
        new("Battle Focus", BotSkillUse.SelfBuff),
        new("Lasso", BotSkillUse.Avoid),
        new("Bondbreaker", BotSkillUse.BreakFree),

        // Witchcraft: control first, damage is thin
                new("Focal Concussion", BotSkillUse.Attack, 22),
        new("Enervate", BotSkillUse.Attack, 30),
                new("Courageous Action", BotSkillUse.SelfBuff),
        // Earthen Grip breaks on the first hit, the two fears send a mob running into its neighbours
        new("Earthen Grip", BotSkillUse.Avoid),
        new("Banshee Wail", BotSkillUse.Avoid),
        new("Insidious Whisper", BotSkillUse.Avoid),
        new("Bubble Trap", BotSkillUse.Avoid),
        new("Lassitude", BotSkillUse.Avoid),
        new("Purge", BotSkillUse.Avoid),
        new("Play Dead", BotSkillUse.Avoid),
        new("Dahuta's Breath", BotSkillUse.Avoid),
        new("Fiend's Knell", BotSkillUse.Avoid),

        // Defense
        new("Bull Rush", BotSkillUse.Attack, 12),
        new("Shield Slam", BotSkillUse.Attack, 20),
        new("Ollo's Hammer", BotSkillUse.Attack, 30),
        new("Boastful Roar", BotSkillUse.Attack, 40),
        new("Refreshment", BotSkillUse.SelfBuff, RecastSeconds: 1500),
        new("Toughen", BotSkillUse.SelfBuff),
        new("Redoubt", BotSkillUse.SelfBuff),
        new("Revitalizing Cheer", BotSkillUse.SelfHeal),
        new("Mocking Howl", BotSkillUse.Taunt),
        new("Imprison", BotSkillUse.Avoid),
        new("Invincibility", BotSkillUse.Avoid),
        new("Fortress", BotSkillUse.Avoid),

        // Auramancy: mostly protection
        new("Vicious Implosion", BotSkillUse.AttackNear, 35),
        new("Thwart", BotSkillUse.SelfBuff),
        new("Conversion Shield", BotSkillUse.SelfBuff),
        new("Health Lift", BotSkillUse.SelfBuff, RecastSeconds: 1500),
        new("Protective Wings", BotSkillUse.Avoid),
        new("Spell Shield", BotSkillUse.Avoid),
        new("Leech", BotSkillUse.Avoid),
        new("Mirror Warp", BotSkillUse.Avoid),
        new("Teleportation", BotSkillUse.Avoid),
        new("Comet's Boon", BotSkillUse.Avoid),
        new("Meditate", BotSkillUse.Avoid),
        new("Shrug It Off", BotSkillUse.BreakFree),
        new("Liberation", BotSkillUse.BreakFree),

        // Occultism
        new("Stillness", BotSkillUse.AttackNear, 20),
        new("Crippling Mire", BotSkillUse.Attack, 25),
        new("Hell Spear", BotSkillUse.AttackNear, 28),
                new("Mana Force", BotSkillUse.AttackNear, 40),
        new("Summon Crows", BotSkillUse.AttackNear, 38),
        new("Absorb Lifeforce", BotSkillUse.Attack, 45),
        new("Mana Stars", BotSkillUse.Attack, 60),
        new("Urgency", BotSkillUse.SelfBuff),
        new("Retribution", BotSkillUse.SelfBuff),
        new("Telekinesis", BotSkillUse.Avoid),
        new("Summon Wraith", BotSkillUse.Avoid),
        new("Death's Vengeance", BotSkillUse.Avoid),

        // Archery: slow the target, then the hard shots, the plain shot last
        new("Snare", BotSkillUse.AttackNear, 20),
        new("Snipe", BotSkillUse.Attack, 22),
        new("Concussive Arrow", BotSkillUse.Attack, 25),
        new("Boneyard", BotSkillUse.Attack, 28),
        new("Charged Bolt", BotSkillUse.Attack, 30),
        new("Piercing Shot", BotSkillUse.Attack, 35),
        new("Endless Arrows", BotSkillUse.Attack, 60),
        new("Double Recurve", BotSkillUse.SelfBuff),
        new("Deadeye", BotSkillUse.SelfBuff),
        new("Intensity", BotSkillUse.SelfBuff),
                new("Float", BotSkillUse.Avoid),
        new("Missile Rain", BotSkillUse.Avoid),

        // Sorcery: freeze, burst, then the filler bolt
        new("Freezing Arrow", BotSkillUse.Attack, 20),
        new("God's Whip", BotSkillUse.Attack, 25),
        new("Arc Lightning", BotSkillUse.Attack, 30),
        new("Chain Lightning", BotSkillUse.Attack, 35),
        new("Freezing Earth", BotSkillUse.AttackNear, 40),
        new("Flamebolt", BotSkillUse.Attack, 60),
        new("Insulating Lens", BotSkillUse.SelfBuff),
        new("Searing Rain", BotSkillUse.Avoid),
        new("Frigid Tracks", BotSkillUse.Avoid),
        new("Magic Circle", BotSkillUse.Avoid),
        new("Flame Barrier", BotSkillUse.Avoid),
        new("Meteor Strike", BotSkillUse.Avoid),

        // Shadowplay: get behind, stun, bleed
        new("Shadow Step", BotSkillUse.Attack, 10),
        new("Stalker's Mark", BotSkillUse.Attack, 15),
        new("Overwhelm", BotSkillUse.Attack, 20),
        new("Shadowsmite", BotSkillUse.Attack, 22),
        new("Pin Down", BotSkillUse.Attack, 25),
        new("Wallop", BotSkillUse.Attack, 30),
        new("Toxic Shot", BotSkillUse.Attack, 35),
        new("Throw Dagger", BotSkillUse.Attack, 40),
        new("Rapid Strike", BotSkillUse.Attack, 60),
        new("Freerunner", BotSkillUse.SelfBuff),
        new("Drop Back", BotSkillUse.Avoid),
        new("Stealth", BotSkillUse.Avoid),

        // Songcraft
        new("Startling Strain", BotSkillUse.Attack, 25),
        new("Critical Discord", BotSkillUse.Attack, 30),
        new("Dissonant Waves", BotSkillUse.AttackNear, 40),
        new("Dissonance", BotSkillUse.Attack, 40),
        new("Hummingbird Ditty", BotSkillUse.SelfBuff, RecastSeconds: 1500),
        new("Bulwark Ballad", BotSkillUse.SelfBuff),
        new("Bloody Chantey", BotSkillUse.SelfBuff),
        new("Quickstep", BotSkillUse.SelfBuff),
        new("Healing Hymn", BotSkillUse.SelfHeal),
        new("Rhythmic Renewal", BotSkillUse.SelfHeal),
        new("Ode to Recovery", BotSkillUse.SelfHeal),
        new("Alarm Call", BotSkillUse.Avoid),
        new("Grief's Cadence", BotSkillUse.Avoid),

        // Vitalism: the bot heals itself, its two attacks fill the gaps
        new("Antithesis", BotSkillUse.SelfHeal, 10),
        new("Mend", BotSkillUse.SelfHeal, 20),
        new("Fervent Healing", BotSkillUse.SelfHeal, 25),
        new("Resurgence", BotSkillUse.SelfHeal, 30),
        new("Renewal", BotSkillUse.SelfBuff, RecastSeconds: 120),
        new("Holy Bolt", BotSkillUse.Attack, 30),
        new("Skewer", BotSkillUse.Attack, 35),
        new("Aranzeb's Boon", BotSkillUse.SelfBuff, RecastSeconds: 1500),
        // On an enemy Mirror Light only slows, it does no damage
        new("Mirror Light", BotSkillUse.Avoid),
        new("Revive", BotSkillUse.Revive),
        new("Infuse", BotSkillUse.Avoid)
    ];

    // Skills that stun, trip or silence, used on an enemy that is casting
    private static readonly HashSet<string> s_interrupts = new(
        new[] { "Focal Concussion", "Bull Rush", "Shield Slam", "Stillness", "Overwhelm" }.Select(Normalize));

    /// <summary>True for a skill that stops what its target is casting</summary>
    public static bool IsInterrupt(string skillName)
    {
        return !string.IsNullOrWhiteSpace(skillName) && s_interrupts.Contains(Normalize(skillName));
    }

    private static readonly Dictionary<string, BotSkillRule> s_byName =
        s_rules.ToDictionary(rule => Normalize(rule.Name), rule => rule);

    /// <summary>Every rule, for reporting which of them the server's data matched</summary>
    public static IReadOnlyList<BotSkillRule> Rules => s_rules;

    /// <summary>
    /// The rule for a skill
    /// </summary>
    /// <param name="skillName">Name of the skill as the game data has it, in English</param>
    /// <param name="rule">The rule, when there is one</param>
    /// <returns>False for skills the table does not list</returns>
    public static bool TryFind(string skillName, out BotSkillRule rule)
    {
        rule = default;
        return !string.IsNullOrWhiteSpace(skillName) && s_byName.TryGetValue(Normalize(skillName), out rule);
    }

    /// <summary>
    /// True when a self heal is worth casting
    /// </summary>
    /// <summary>
    /// How a listed skill is really used, given what the game data says about it. A toggle is kept on and not recast,
    /// whatever kind of buff the table calls it. Attacks that toggle are left out, the bot cannot aim something it holds.
    /// </summary>
    public static BotSkillUse EffectiveUse(BotSkillUse listed, bool isToggle)
    {
        if (!isToggle || listed == BotSkillUse.Avoid)
            return listed;

        return listed is BotSkillUse.SelfBuff or BotSkillUse.SelfHeal or BotSkillUse.Toggle ? BotSkillUse.Toggle : BotSkillUse.Avoid;
    }

    /// <summary>
    /// Whether a toggle should be on: in a fight with mana to spare. Off again once mana runs low or the fight is over.
    /// </summary>
    public static bool WantsToggleOn(bool fighting, int manaPercent, bool isOn, int startManaPercent, int stopManaPercent)
    {
        if (!fighting)
            return false;

        return isOn ? manaPercent >= stopManaPercent : manaPercent >= startManaPercent;
    }

    public static bool NeedsHeal(int healthPercent, int healBelowPercent)
    {
        return healthPercent < healBelowPercent;
    }

    /// <summary>
    /// Skill names differ in case, spacing and the kind of apostrophe between sources
    /// </summary>
    private static string Normalize(string name)
    {
        // Some skills carry a tag in front of the name, such as "[Perform]" on songs
        var tagEnd = name.StartsWith('[') ? name.IndexOf(']') : -1;
        if (tagEnd >= 0)
            name = name[(tagEnd + 1)..];

        var buffer = new char[name.Length];
        var length = 0;
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c))
                buffer[length++] = char.ToLowerInvariant(c);
        }

        return new string(buffer, 0, length);
    }
}
