using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Skills.Templates;
using AAEmu.Game.Models.Game.Team;
using AAEmu.Game.Models.Game.Units;
using Jitter2.LinearMath;
using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What bots do against one kind of NPC, for a boss whose skills need more than the general rules.
/// Listed under <c>BossRules</c> in the bot settings.
/// </summary>
public class BotBossRule
{
    /// <summary>Template id of the NPC</summary>
    public uint NpcId { get; set; }

    /// <summary>Skills of the NPC that everyone but the tank runs away from while they are cast</summary>
    public List<uint> RunFromSkillIds { get; set; } = [];

    /// <summary>Skills of the NPC that bots interrupt. When empty, every long cast is interrupted.</summary>
    public List<uint> InterruptSkillIds { get; set; } = [];

    /// <summary>How far from the NPC a bot runs, in meters. 0 uses the general distance.</summary>
    public float RunDistance { get; set; }
}

/// <summary>
/// The decisions of fight tactics and loot manners that need no game state, so they can be tested on their own
/// </summary>
public static class BotTacticsRules
{
    /// <summary>
    /// Whether a bot rolls for an item or passes. It rolls for gear that is better than what it wears,
    /// and for anything at all when no player wants it.
    /// </summary>
    public static bool ShouldRoll(bool isUpgrade, bool playerCompetes, bool greedAgainstPlayers)
    {
        return isUpgrade || !playerCompetes || greedAgainstPlayers;
    }

    /// <summary>With a master looter set, only the master opens corpses</summary>
    public static bool MayLoot(bool masterLoot, bool isMaster)
    {
        return !masterLoot || isMaster;
    }

    /// <summary>Whether an enemy's cast is worth an interrupt</summary>
    /// <param name="enabled">The setting</param>
    /// <param name="castMs">How long the cast takes, in milliseconds</param>
    /// <param name="minCastMs">Shorter casts are over before an interrupt lands</param>
    /// <param name="skillId">The skill being cast</param>
    /// <param name="listed">The skills a boss rule names, empty without a rule</param>
    public static bool ShouldInterrupt(bool enabled, int castMs, int minCastMs, uint skillId, IReadOnlyCollection<uint> listed)
    {
        if (!enabled)
            return false;
        return listed is { Count: > 0 } ? listed.Contains(skillId) : castMs >= minCastMs;
    }

    /// <summary>Whether a bot gets out of the way of an enemy's cast</summary>
    /// <param name="enabled">The setting</param>
    /// <param name="role">The bot's role, a tank holds its ground</param>
    /// <param name="aroundCaster">The skill hits what stands around the caster</param>
    /// <param name="castMs">How long the cast takes, in milliseconds</param>
    /// <param name="minCastMs">Shorter casts leave no time to move</param>
    /// <param name="skillId">The skill being cast</param>
    /// <param name="listed">The skills a boss rule names, empty without a rule</param>
    public static bool ShouldDodge(bool enabled, BotRole role, bool aroundCaster, int castMs, int minCastMs, uint skillId,
        IReadOnlyCollection<uint> listed)
    {
        if (!enabled || role == BotRole.Tank)
            return false;
        if (listed is { Count: > 0 })
            return listed.Contains(skillId);
        return aroundCaster && castMs >= minCastMs;
    }

    /// <summary>The place straight away from an enemy at the wanted distance from it</summary>
    public static JVector DodgePoint(JVector self, JVector enemy, float distance)
    {
        var x = self.X - enemy.X;
        var y = self.Y - enemy.Y;
        var length = MathF.Sqrt(x * x + y * y);
        if (length < 0.01f)
        {
            x = 1f;
            y = 0f;
            length = 1f;
        }

        return new JVector(enemy.X + x / length * distance, enemy.Y + y / length * distance, self.Z);
    }

    // Straight away first, then more and more to the side, in degrees
    private static readonly float[] s_turns = [0f, 30f, -30f, 60f, -60f, 90f, -90f];

    /// <summary>
    /// The place at the wanted distance from an enemy that does not lead to mobs which have not noticed the bot yet
    /// </summary>
    /// <returns>Null when there are mobs on all sides</returns>
    public static JVector? SafeDodgePoint(JVector self, JVector enemy, float distance, IReadOnlyList<JVector> dangers, float dangerRadius)
    {
        var straight = DodgePoint(self, enemy, distance);
        foreach (var turn in s_turns)
        {
            var (sin, cos) = MathF.SinCos(turn * MathF.PI / 180f);
            var x = straight.X - enemy.X;
            var y = straight.Y - enemy.Y;
            var point = new JVector(enemy.X + x * cos - y * sin, enemy.Y + x * sin + y * cos, self.Z);
            if (!BotBuildRules.LeadsToDanger(self, point, dangers, dangerRadius))
                return point;
        }

        return null;
    }
}

/// <summary>
/// Fight tactics and loot manners that read the game state
/// </summary>
public static class BotTactics
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Corpses this far away are looked at for open rolls, in meters</summary>
    private const float RollRadius = 80f;

    private static int s_interrupts;
    private static int s_dodges;
    private static int s_rolls;
    private static int s_passes;
    private static int s_groupCalls;
    private static int s_groupCallsJoined;

    /// <summary>For /bot info</summary>
    public static string Diagnostics =>
        $"{s_interrupts} casts interrupted, {s_dodges} casts dodged, loot rolls {s_rolls} rolled and {s_passes} passed, " +
        $"{s_groupCalls} calls for a group answered and {s_groupCallsJoined} joined";

    public static void CountInterrupt() => Interlocked.Increment(ref s_interrupts);
    public static void CountDodge() => Interlocked.Increment(ref s_dodges);
    public static void CountGroupCall() => Interlocked.Increment(ref s_groupCalls);
    public static void CountGroupCallJoined() => Interlocked.Increment(ref s_groupCallsJoined);

    /// <summary>The rule for an NPC, when the settings have one</summary>
    public static BotBossRule FindRule(Unit target)
    {
        if (target is not Npc npc || Config.BossRules is not { Count: > 0 } rules)
            return null;
        return rules.Find(rule => rule != null && rule.NpcId == npc.TemplateId);
    }

    /// <summary>The skill an enemy is casting right now, with how long the cast takes in milliseconds</summary>
    public static SkillTemplate EnemyCast(Unit target, out int castMs)
    {
        castMs = 0;
        var template = target?.SkillTask?.Skill?.Template;
        if (template == null)
            return null;

        castMs = Math.Max(template.CastingTime, template.ChannelingTime);
        return castMs > 0 ? template : null;
    }

    /// <summary>
    /// Answers every roll that waits for the bot on the corpses around it. Until everyone has answered nobody gets the item.
    /// </summary>
    public static void AnswerRolls(Bot bot, Character character)
    {
        try
        {
            foreach (var npc in WorldManager.GetAround<Npc>(character, RollRadius))
            {
                var container = npc?.LootingContainer;
                if (container == null || container.Items.Count == 0)
                    continue;

                foreach (var entry in container.Items.Values.ToArray())
                {
                    if (entry?.Item == null || !entry.PlayerRolls.TryGetValue(character, out var rolled) || rolled != 0)
                        continue;

                    var playerCompetes = entry.PlayerRolls.Keys.Any(other => other != null && !BotManager.IsBot(other));
                    var roll = BotTacticsRules.ShouldRoll(IsGearUpgrade(character, entry.Item), playerCompetes, Config.PartyRollGreed);

                    // What CSLootDicePacket does for a client, without the warning it logs on every use
                    container.DoPlayerRoll(character, entry.ItemIndex, roll);
                    Interlocked.Increment(ref roll ? ref s_rolls : ref s_passes);
                }
            }
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name}: could not answer a loot roll");
        }
    }

    /// <summary>True when the bot may open corpses under its party's loot rule</summary>
    public static bool MayLoot(Character character)
    {
        var rule = TeamManager.Instance.GetActiveTeamByUnit(character.Id)?.LootingRule;
        return rule == null || BotTacticsRules.MayLoot(rule.LootMethod == LootingRuleMethod.LootMaster, rule.LootMaster == character.Id);
    }

    /// <summary>
    /// True for armor that suits the bot or a weapon of the kind it holds that is better than the piece it has on
    /// </summary>
    public static bool IsGearUpgrade(Character character, Item item)
    {
        var template = item?.Template;
        if (template == null || template.LevelRequirement > character.Level)
            return false;

        if (template is ArmorTemplate armor && armor.WearableTemplate != null)
        {
            var slot = BotOutfitter.ArmorSlot(armor.WearableTemplate.SlotTypeId);
            if (slot == null)
                return false;

            return BotOutfitter.IsBetterArmor(character, armor, item.Grade, character.Inventory.Equipment.GetItemBySlot((int)slot.Value));
        }

        if (template is not WeaponTemplate { HoldableTemplate: not null } weapon)
            return false;

        var held = BotOutfitter.HeldLike(character, weapon, item.Grade, out _);
        return held != null && BotOutfitter.IsUpgrade(template.Level, item.Grade, held.Template.Level, held.Grade);
    }
}
