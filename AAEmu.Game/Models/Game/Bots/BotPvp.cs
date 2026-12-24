using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World.Zones;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// What the conflict state of a zone means for a bot that wants to fight a player
/// </summary>
public enum BotPvpZone
{
    /// <summary>The zone has no conflict cycle, or it is closed: towns, starting areas, instances</summary>
    NoData,

    /// <summary>Tension, danger, dispute, unrest or crisis: kills are counted towards a conflict</summary>
    Building,

    /// <summary>The zone is in conflict</summary>
    Conflict,

    /// <summary>The zone is at war</summary>
    War,

    /// <summary>The zone is at peace</summary>
    Peace
}

/// <summary>
/// The server's settings for bots that start fights with players
/// </summary>
/// <param name="Enabled">Bots start fights with players at all</param>
/// <param name="AggressionPercent">How many of the bots do, in percent</param>
/// <param name="MaxLevelsAbove">Highest number of levels a victim may be above the bot</param>
/// <param name="MaxLevelsBelow">Highest number of levels a victim may be below the bot</param>
/// <param name="InTensionZones">Also while a zone is building up to a conflict</param>
/// <param name="BotsFightBots">Also against other bots</param>
/// <param name="HomeZones">Also against intruders in a zone of the bot's own side, whatever its conflict state</param>
public readonly record struct BotPvpRules(bool Enabled, int AggressionPercent, int MaxLevelsAbove, int MaxLevelsBelow,
    bool InTensionZones, bool BotsFightBots, bool HomeZones);

/// <summary>
/// Open-world fights between bots and players. A bot fights back when a player attacks it, and when the server
/// is set up for it some bots attack players of a hostile faction where the zone allows it.
/// Whether an attack is possible at all is always left to the server's own check, <see cref="BaseUnit.CanAttack"/>;
/// the rules here only make a bot more careful than that. Bots never switch on the attack on their own faction,
/// so they commit no crimes.
/// </summary>
public class BotPvp(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>How far around itself a bot looks for players that are attacking it, in meters</summary>
    public const float DefendRadius = 30f;

    /// <summary>What a bot says after it killed a player. Would be the chat event PvpKill.</summary>
    public static readonly IReadOnlyList<string> KillLines =
    [
        "gg", "gg {name}", "sit", "next", "thanks for the honor", "nothing personal", "wp", "o7", "that was closer than it looked",
        "should have stayed home", "and stay down", "{name} good fight"
    ];

    /// <summary>What a bot says after a player killed it. Would be the chat event PvpDeath.</summary>
    public static readonly IReadOnlyList<string> DeathLines =
    [
        "gg", "wp", "ok wp {name}", "i will be back", "lag", "really", "that hurt", "nice one", "i was afk", "rematch later {name}",
        "worth a try", "noted"
    ];

    /// <summary>What a bot says when a player jumps it. Would be the chat event PvpAttacked.</summary>
    public static readonly IReadOnlyList<string> AttackedLines =
    [
        "really?", "ok then", "hey", "{name} wrong move", "oh come on", "i was busy", "fine", "here we go", "{name} seriously"
    ];

    private static int s_scans;
    private static int s_attacks;
    private static int s_defended;
    private static int s_cannotDefend;
    private static int s_serverRefused;
    private static int s_ruleRefused;
    private static int s_kills;
    private static int s_deaths;
    private static int s_firstLogged;
    private static long s_lastErrorTicks;

    private static int s_assists;
    private uint _preyObjId;
    private uint _defendingObjId;
    private uint _assistObjId;
    private DateTime _nextAssistScan;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Fights between bots and players in numbers, for the bot list</summary>
    public static string Diagnostics =>
        $"{(Config.Pvp ? "on" : "off")}, {s_scans} searches, {s_attacks} fights started, {s_defended} fought back, " +
        $"{s_cannotDefend} could not fight back, {s_ruleRefused} players left alone, {s_serverRefused} refused by the server, " +
        $"{s_kills} kills, {s_deaths} deaths, {s_assists} times helped someone of its side";

    /// <summary>
    /// A number from 0 to 99 that says how keen a bot is on fighting players, lower is keener. Decided by its name,
    /// so the same bot is always the same kind of neighbor.
    /// </summary>
    public static int AggressionRoll(string botName)
    {
        // Not string.GetHashCode, that one changes with every server start. Other numbers than
        // BotChatLines.StyleOf, or all the killers would also type the same way.
        var hash = 23;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 37 + char.ToLowerInvariant(c));

        return (hash % 100 + 100) % 100;
    }

    /// <summary>
    /// Whether a bot is one of those that start fights with players
    /// </summary>
    public static bool IsAggressive(string botName, int aggressionPercent)
    {
        return AggressionRoll(botName) < aggressionPercent;
    }

    /// <summary>
    /// Turns a zone group's conflict state into what it means for a bot
    /// </summary>
    /// <param name="state">The conflict state, null for a zone group without a conflict cycle</param>
    /// <param name="closed">The conflict cycle of the zone group is switched off</param>
    public static BotPvpZone ZoneOf(ZoneConflictType? state, bool closed)
    {
        if (state == null || closed)
            return BotPvpZone.NoData;

        return state.Value switch
        {
            ZoneConflictType.Conflict => BotPvpZone.Conflict,
            ZoneConflictType.War => BotPvpZone.War,
            ZoneConflictType.Peace => BotPvpZone.Peace,
            _ => BotPvpZone.Building
        };
    }

    /// <summary>
    /// Whether the zone a player stands in protects that player, the same test the server makes before an attack:
    /// the zone belongs to the player's own side
    /// </summary>
    /// <param name="motherFaction">The player's mother faction, 0 for none</param>
    /// <param name="zoneFaction">The faction the zone belongs to</param>
    /// <param name="zoneMotherFaction">That faction's mother faction, 0 for none</param>
    public static bool IsProtectedByZone(uint motherFaction, uint zoneFaction, uint zoneMotherFaction)
    {
        return motherFaction != 0 && (motherFaction == zoneMotherFaction || motherFaction == zoneFaction);
    }

    /// <summary>
    /// Whether the state of a zone lets a bot start a fight there
    /// </summary>
    /// <param name="zone">Conflict state of the zone</param>
    /// <param name="chasesIntruders">The zone belongs to the bot's own side and bots chase intruders out of those</param>
    /// <param name="inTensionZones">Fights may also start while a zone builds up to a conflict</param>
    public static bool ZoneAllows(BotPvpZone zone, bool chasesIntruders, bool inTensionZones)
    {
        return zone switch
        {
            BotPvpZone.Peace => false,
            BotPvpZone.Conflict or BotPvpZone.War => true,
            BotPvpZone.Building => inTensionZones || chasesIntruders,
            _ => chasesIntruders
        };
    }

    /// <summary>
    /// Whether a bot starts a fight with a player on its own. Self-defence is not decided here, see <see cref="ShouldDefend"/>.
    /// </summary>
    /// <param name="rules">The server's settings</param>
    /// <param name="botName">The bot's name, which decides whether it is one of the aggressive ones</param>
    /// <param name="botLevel">The bot's level</param>
    /// <param name="targetLevel">The player's level</param>
    /// <param name="hostileFaction">The two factions are hostile to each other</param>
    /// <param name="zone">Conflict state of the zone the player stands in</param>
    /// <param name="targetProtectedByZone">The zone belongs to the player's own side, see <see cref="IsProtectedByZone"/></param>
    /// <param name="botInOwnZone">The zone belongs to the bot's own side</param>
    /// <param name="sameParty">Bot and player are in the same party or raid</param>
    /// <param name="targetIsBot">The player is a bot too</param>
    public static bool MayAttackPlayer(BotPvpRules rules, string botName, int botLevel, int targetLevel, bool hostileFaction,
        BotPvpZone zone, bool targetProtectedByZone, bool botInOwnZone, bool sameParty, bool targetIsBot)
    {
        if (!rules.Enabled || !hostileFaction || sameParty || targetProtectedByZone)
            return false;
        if (targetIsBot && !rules.BotsFightBots)
            return false;
        if (!IsAggressive(botName, rules.AggressionPercent))
            return false;
        if (!ZoneAllows(zone, botInOwnZone && rules.HomeZones, rules.InTensionZones))
            return false;

        var gap = targetLevel - botLevel;
        return gap <= rules.MaxLevelsAbove && -gap <= rules.MaxLevelsBelow;
    }

    /// <summary>
    /// Whether a bot fights back against a player. Being aggressive or not plays no part in it.
    /// </summary>
    /// <param name="defendEnabled">The server lets bots defend themselves against players</param>
    /// <param name="attackedByPlayer">The player hit the bot a moment ago</param>
    /// <param name="sameParty">Bot and player are in the same party or raid</param>
    /// <param name="inDuel">The bot is in a duel, which has its own rules</param>
    public static bool ShouldDefend(bool defendEnabled, bool attackedByPlayer, bool sameParty, bool inDuel)
    {
        return defendEnabled && attackedByPlayer && !sameParty && !inDuel;
    }

    /// <summary>
    /// Whether a bot comes to help against a player who is attacking someone of the bot's side
    /// </summary>
    /// <param name="enabled">The server lets bots help</param>
    /// <param name="attacksAlly">The player hit someone of the bot's side a moment ago</param>
    /// <param name="sameParty">Bot and attacker are in the same party or raid</param>
    /// <param name="levelsAbove">How many levels the attacker is above the bot</param>
    /// <param name="maxLevelsAbove">Highest number of levels for which the bot still helps</param>
    /// <param name="healthPercent">The bot's health</param>
    /// <param name="minHealthPercent">Lowest health with which the bot still helps</param>
    public static bool ShouldAssist(bool enabled, bool attacksAlly, bool sameParty, int levelsAbove, int maxLevelsAbove,
        int healthPercent, int minHealthPercent)
    {
        return enabled && attacksAlly && !sameParty && levelsAbove <= maxLevelsAbove && healthPercent >= minHealthPercent;
    }

    /// <summary>
    /// Which of several attackers everyone goes for, the weakest one. Every helper picks the same.
    /// </summary>
    /// <returns>Object id of the pick, 0 when there is nobody</returns>
    public static uint PickFocus(IEnumerable<(uint ObjId, int HealthPercent)> attackers)
    {
        uint best = 0;
        var bestHealth = int.MaxValue;
        foreach (var (objId, health) in attackers)
        {
            if (objId == 0)
                continue;
            if (health < bestHealth || (health == bestHealth && objId < best))
            {
                best = objId;
                bestHealth = health;
            }
        }

        return best;
    }

    /// <summary>
    /// True for a player the bot must never fight: someone in its own party or raid. A duel is the exception.
    /// </summary>
    public static bool IsProtected(Character character, Unit target)
    {
        return target is Character other && !character.IsInDuel && SameTeam(character, other);
    }

    /// <summary>How often the bot says something about a fight, in percent. In a battle everybody would talk at once.</summary>
    private int ChatPercent => bot.Brain.Outing.Side == null ? Config.PvpChatPercent : Config.PvpChatPercent / 8;

    /// <summary>
    /// Forgets who the bot was after, for when it dies or leaves the world
    /// </summary>
    public void Reset()
    {
        _preyObjId = 0;
        _defendingObjId = 0;
        _assistObjId = 0;
    }

    /// <summary>
    /// The hostile player who is attacking someone of the bot's side nearby and whom the helpers go for together
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="free">The bot is free to pick a fight of its own</param>
    /// <returns>Null when nobody near needs help</returns>
    public Character FindAllyAttacker(Character character, bool free)
    {
        try
        {
            if (!Config.PvpAssist || !free || character.IsInDuel)
                return null;

            // Looked for every two seconds, and the answer holds in between
            var now = DateTime.UtcNow;
            if (now < _nextAssistScan)
            {
                if (_assistObjId == 0)
                    return null;

                var known = WorldManager.Instance.GetCharacterByObjId(_assistObjId);
                return IsAlive(character, known) && character.CanAttack(known) ? known : null;
            }

            _nextAssistScan = now + TimeSpan.FromSeconds(2);
            _assistObjId = 0;

            var around = WorldManager.GetAround<Character>(character, Config.PvpAssistRadius).Where(player => IsAlive(character, player)).ToList();
            var allies = around.Where(player => character.GetRelationStateTo(player) == RelationState.Friendly).ToList();
            if (allies.Count == 0)
                return null;

            var attackers = new List<(uint ObjId, int HealthPercent)>();
            foreach (var enemy in around)
            {
                if (character.GetRelationStateTo(enemy) != RelationState.Hostile)
                    continue;
                if (BotManager.IsBot(enemy) && !Config.PvpBotsFightBots)
                    continue;

                var attacksAlly = allies.Any(ally => ally.IsActivelyHostile(enemy));
                if (!ShouldAssist(true, attacksAlly, SameTeam(character, enemy), enemy.Level - character.Level,
                        Config.PvpAssistMaxLevelsAbove, character.Hpp, Config.PvpMinHealthPercent))
                    continue;
                if (!character.CanAttack(enemy))
                {
                    Interlocked.Increment(ref s_serverRefused);
                    continue;
                }

                attackers.Add((enemy.ObjId, enemy.Hpp));
            }

            var focus = PickFocus(attackers);
            if (focus == 0)
                return null;

            _assistObjId = focus;
            Interlocked.Increment(ref s_assists);
            return around.First(player => player.ObjId == focus);
        }
        catch (Exception e)
        {
            LogError(e, "help");
            return null;
        }
    }

    /// <summary>
    /// The player that is attacking the bot and that it fights back against, the closest one
    /// </summary>
    /// <returns>Null when no player is attacking it, or the server does not let it fight back</returns>
    public Character FindAttacker(Character character)
    {
        try
        {
            // A hit puts the bot in battle, so one that is not has nobody to defend against
            if (!Config.PvpDefend || !character.IsInBattle || character.IsInDuel)
                return null;

            Character best = null;
            var bestDistance = float.MaxValue;
            var blocked = false;
            foreach (var player in WorldManager.GetAround<Character>(character, DefendRadius))
            {
                if (!IsAlive(character, player) || !character.IsActivelyHostile(player))
                    continue;
                if (!ShouldDefend(true, true, SameTeam(character, player), false))
                    continue;

                // In the attacker's own safe zone there is no hitting back, running is all that is left
                if (!character.CanAttack(player))
                {
                    blocked = true;
                    continue;
                }

                var distance = character.GetDistanceTo(player);
                if (distance >= bestDistance)
                    continue;

                best = player;
                bestDistance = distance;
            }

            if (best == null)
            {
                if (blocked)
                    Interlocked.Increment(ref s_cannotDefend);
                return null;
            }

            if (best.ObjId != _defendingObjId)
            {
                _defendingObjId = best.ObjId;
                Interlocked.Increment(ref s_defended);
                if (best.ObjId != _preyObjId)
                    Say(AttackedLines, best.Name, ChatPercent / 2);
            }

            return best;
        }
        catch (Exception e)
        {
            LogError(e, "defence");
            return null;
        }
    }

    /// <summary>
    /// The player an aggressive bot picks a fight with, the closest one the rules and the server allow
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="hunting">The bot is out hunting and free to start a fight: not resting, gathering or following orders</param>
    /// <returns>Null when there is nobody, which is the usual case</returns>
    public Character FindPrey(Character character, bool hunting)
    {
        try
        {
            if (!Config.Pvp || !hunting || character.IsInDuel)
                return null;
            if (!IsAggressive(bot.Name, Config.PvpAggressionPercent) || character.Hpp < Config.PvpMinHealthPercent)
                return null;

            Interlocked.Increment(ref s_scans);
            var rules = new BotPvpRules(true, Config.PvpAggressionPercent, Config.PvpMaxLevelsAbove, Config.PvpMaxLevelsBelow,
                Config.PvpInTensionZones, Config.PvpBotsFightBots, Config.PvpHomeZones);
            var radius = MathF.Min(Config.PvpRadius, Config.LeashDistance);

            Character best = null;
            var bestDistance = float.MaxValue;
            var bestZone = BotPvpZone.NoData;
            foreach (var player in WorldManager.GetAround<Character>(character, radius))
            {
                if (!IsAlive(character, player) || player.IsInDuel || !character.CanSeeTarget(player))
                    continue;

                var distance = character.GetDistanceTo(player);
                if (distance >= bestDistance)
                    continue;

                var hostile = character.GetRelationStateTo(player) == RelationState.Hostile;
                if (!hostile)
                    continue;

                ReadZone(character, player, out var zone, out var playerProtected, out var botInOwnZone);
                if (!MayAttackPlayer(rules, bot.Name, character.Level, player.Level, true, zone, playerProtected, botInOwnZone,
                        SameTeam(character, player), BotManager.IsBot(player)))
                {
                    Interlocked.Increment(ref s_ruleRefused);
                    continue;
                }

                if (!character.CanAttack(player))
                {
                    Interlocked.Increment(ref s_serverRefused);
                    continue;
                }

                best = player;
                bestDistance = distance;
                bestZone = zone;
            }

            if (best == null)
                return null;

            _preyObjId = best.ObjId;
            Interlocked.Increment(ref s_attacks);
            if (Interlocked.Exchange(ref s_firstLogged, 1) == 0)
            {
                Logger.Info($"Bot pvp: {bot.Name} (level {character.Level}) is the first bot to attack a player, {best.Name} " +
                            $"(level {best.Level}), zone key {best.Transform.ZoneId} is in state {bestZone}");
            }

            return best;
        }
        catch (Exception e)
        {
            LogError(e, "search");
            return null;
        }
    }

    /// <summary>
    /// Whether the bot stays on its target. Only a player the bot picked by itself is looked at again: the fight
    /// is off when they join the same party, when the zone goes to peace or when the setting is switched off.
    /// A player who hits back, a duel, an order and the party leader's target are left to the brain's own checks.
    /// </summary>
    public bool MayKeep(Character character, Unit target)
    {
        try
        {
            if (target is not Character player || character.IsInDuel)
                return true;
            if (SameTeam(character, player))
                return false;
            if (player.ObjId != _preyObjId || character.IsActivelyHostile(player))
                return true;
            if (!Config.Pvp)
                return false;

            ReadZone(character, player, out var zone, out var playerProtected, out var botInOwnZone);
            return !playerProtected && ZoneAllows(zone, botInOwnZone && Config.PvpHomeZones, Config.PvpInTensionZones);
        }
        catch (Exception e)
        {
            LogError(e, "target check");
            return true;
        }
    }

    /// <summary>
    /// Tells the helper that the bot's fight is over. A dead player was most likely the bot's kill.
    /// </summary>
    public void FightEnded(Character character, Unit target)
    {
        if (target is not Character player)
            return;

        if (player.IsDead)
        {
            Interlocked.Increment(ref s_kills);
            Say(KillLines, player.Name, ChatPercent);
        }

        Reset();
    }

    /// <summary>
    /// Tells the helper that the bot died. When a player had a hand in it the bot has something to say about that,
    /// which it gets to once it is back on its feet.
    /// </summary>
    public void Died(Character character)
    {
        try
        {
            Reset();
            foreach (var player in WorldManager.GetAround<Character>(character, DefendRadius))
            {
                if (player == null || player.ObjId == character.ObjId || !character.IsActivelyHostile(player))
                    continue;

                Interlocked.Increment(ref s_deaths);
                Say(DeathLines, player.Name, ChatPercent);
                return;
            }
        }
        catch (Exception e)
        {
            LogError(e, "death");
        }
    }

    /// <summary>
    /// Looks up what the zone the player stands in means for a fight between the two. The player's zone counts,
    /// the same one the server looks at.
    /// </summary>
    private static void ReadZone(Character character, Character player, out BotPvpZone zone, out bool playerProtected,
        out bool botInOwnZone)
    {
        var data = ZoneManager.Instance.GetZoneByKey(player.Transform.ZoneId);
        var conflict = data == null ? null : ZoneManager.Instance.GetZoneGroupById(data.GroupId)?.Conflict;
        zone = data == null || data.Closed ? BotPvpZone.NoData : ZoneOf(conflict?.CurrentZoneState, conflict?.Closed ?? false);

        // Same steps as BaseUnit.CanAttack takes to find the faction a zone belongs to
        var zoneFactionId = data?.FactionId ?? FactionsEnum.Neutral;
        if (zoneFactionId <= 0)
            zoneFactionId = FactionsEnum.Neutral;
        var zoneFaction = FactionManager.Instance.GetFaction(zoneFactionId) ?? FactionManager.Instance.GetFaction(FactionsEnum.Neutral);
        var zoneId = (uint)(zoneFaction?.Id ?? FactionsEnum.Neutral);
        var zoneMotherId = (uint)(zoneFaction?.MotherId ?? FactionsEnum.Invalid);

        playerProtected = IsProtectedByZone((uint)(player.Faction?.MotherId ?? FactionsEnum.Invalid), zoneId, zoneMotherId);
        botInOwnZone = IsProtectedByZone((uint)(character.Faction?.MotherId ?? FactionsEnum.Invalid), zoneId, zoneMotherId);
    }

    private static bool IsAlive(Character character, Character player)
    {
        return player != null && player.ObjId != 0 && player.ObjId != character.ObjId && !player.IsDead && player.Hp > 0
               && player.Transform.InstanceId == character.Transform.InstanceId;
    }

    private static bool SameTeam(Character character, Character other)
    {
        return TeamManager.Instance.AreTeamMembers(character.Id, other.Id);
    }

    /// <summary>
    /// Has the bot say one of a set of lines out loud a few seconds from now, when the roll says it bothers to
    /// </summary>
    private void Say(IReadOnlyList<string> lines, string otherName, int chancePercent)
    {
        if (!Config.Chatter || !Config.ChatEvents || Random.Shared.Next(100) >= chancePercent)
            return;

        var text = BotChatLines.Pick(lines, new Dictionary<string, string> { ["name"] = otherName }, Random.Shared);
        if (text != null)
            bot.Social.Chatter.Schedule(DateTime.UtcNow + TimeSpan.FromSeconds(1.5 + Random.Shared.NextDouble() * 2.5), ChatType.White, null, text);
    }

    private void LogError(Exception e, string what)
    {
        var now = DateTime.UtcNow.Ticks;
        var last = Interlocked.Read(ref s_lastErrorTicks);
        if (now - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref s_lastErrorTicks, now, last) != last)
            return;

        Logger.Error(e, $"Bot {bot.Name}: pvp {what} failed");
    }
}
