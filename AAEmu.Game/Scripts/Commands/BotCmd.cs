using AAEmu.Game.Core.Managers;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Utils.Scripts;

namespace AAEmu.Game.Scripts.Commands;

public class BotCmd : ICommand
{
    public string[] CommandNames { get; set; } = ["bot", "bots"];

    public void OnLoad()
    {
        CommandManager.Instance.Register(CommandNames, this);
        BotManager.Instance.Initialize();
    }

    public string GetCommandLineHelp()
    {
        return "<add||populate||seed||remove||login||logout||here||follow||goto||stop||attack||grind||battle||list||info> [name] [ability]";
    }

    public string GetCommandHelpText()
    {
        return "Manages server-side player bots.\n" +
               "add <name> [ability] creates a bot that looks like you (or like your targeted player) and logs it in next to you.\n" +
               "populate <count> [ability||random] creates that many bots with made-up names around you and sets them hunting. remove <name||all> deletes bots for good.\n" +
               "seed <count> [race||all] [ability||random] creates bots of the playable races where new characters of each race start, each with its own face.\n" +
               "login <name||all> and logout <name||all> bring existing bots into or out of the world.\n" +
               "here <name> moves an online bot to you. list shows every bot, info shows how the bots are doing, info <topic> the counters of one part (info all for every part), info <name> everything about one bot.\n" +
               "follow <name||all> makes a bot walk after you, goto <name||all> makes it walk to where you stand now, stop <name||all> makes it stand still.\n" +
               "attack <name||all> makes a bot fight your target, grind <name||all> [on||off] makes it hunt hostile NPCs around it. stop ends both.\n" +
               "battle has a raid of bots from each side meet in the contested zone you are in.\n" +
               "Examples:\n" +
               CommandManager.CommandPrefix + CommandNames[0] + " add Tester Fight\n" +
               CommandManager.CommandPrefix + CommandNames[0] + " logout all";
    }

    public void Execute(Character character, string[] args, IMessageOutput messageOutput)
    {
        if (args.Length == 0)
        {
            CommandManager.SendDefaultHelpText(this, messageOutput);
            return;
        }

        var manager = BotManager.Instance;
        var action = args[0].ToLowerInvariant();
        var name = args.Length > 1 ? args[1] : null;

        if (action == "list")
        {
            List(manager, messageOutput);
            return;
        }

        if (action == "battle")
        {
            CommandManager.SendNormalText(this, messageOutput, BotOutings.CallBattle(character));
            return;
        }

        // Without a name: the counters of all bots
        if (action == "info" && (name == null || IsInfoTopic(name)))
        {
            Status(manager, messageOutput, name);
            return;
        }

        if (name == null)
        {
            CommandManager.SendDefaultHelpText(this, messageOutput);
            return;
        }

        switch (action)
        {
            case "add":
                Add(manager, character, name, args.Length > 2 ? args[2] : null, messageOutput);
                break;
            case "info":
                ForEachBot(manager, name, messageOutput, Info);
                break;
            case "login":
                ForEachBot(manager, name, messageOutput, bot =>
                    manager.Login(bot, out var error) ? $"{bot.Name} entered the world" : error);
                break;
            case "logout":
                ForEachBot(manager, name, messageOutput, bot =>
                    manager.Logout(bot, out var error) ? $"{bot.Name} left the world" : error);
                break;
            case "populate":
                Populate(manager, character, name, args.Length > 2 ? args[2] : null, messageOutput);
                break;
            case "seed":
                Seed(manager, name, args.Length > 2 ? args[2] : null, args.Length > 3 ? args[3] : null, messageOutput);
                break;
            case "remove":
                ForEachBot(manager, name, messageOutput, bot =>
                    manager.Remove(bot, out var error) ? $"{bot.Name} was deleted" : error);
                break;
            case "here":
                ForEachBot(manager, name, messageOutput, bot =>
                    manager.Summon(bot, character, out var error) ? $"{bot.Name} moved to you" : error);
                break;
            case "follow":
                ForEachBot(manager, name, messageOutput, bot =>
                {
                    if (!bot.IsOnline)
                        return $"{bot.Name} is not online";
                    bot.Mover.Follow(character);
                    return $"{bot.Name} is following you";
                });
                break;
            case "goto":
                {
                    var destination = character.Transform.World.Position;
                    ForEachBot(manager, name, messageOutput, bot =>
                    {
                        if (!bot.IsOnline)
                            return $"{bot.Name} is not online";
                        bot.Mover.Goto(destination);
                        return $"{bot.Name} is walking to x{destination.X:F0} y{destination.Y:F0}";
                    });
                    break;
                }
            case "stop":
                ForEachBot(manager, name, messageOutput, bot =>
                {
                    if (!bot.IsOnline)
                        return $"{bot.Name} is not online";
                    bot.Mover.Stop();
                    bot.Brain.StopCombat();
                    return $"{bot.Name} stopped";
                });
                break;
            case "attack":
                {
                    if (character.CurrentTarget is not Unit target)
                    {
                        CommandManager.SendErrorText(this, messageOutput, "Target what the bot should attack first");
                        break;
                    }

                    ForEachBot(manager, name, messageOutput, bot =>
                    {
                        if (!bot.IsOnline)
                            return $"{bot.Name} is not online";
                        return bot.Brain.Attack(target)
                            ? $"{bot.Name} is attacking your target"
                            : $"{bot.Name} cannot attack that";
                    });
                    break;
                }
            case "grind":
                {
                    var option = args.Length > 2 ? args[2].ToLowerInvariant() : null;
                    ForEachBot(manager, name, messageOutput, bot =>
                    {
                        if (!bot.IsOnline)
                            return $"{bot.Name} is not online";
                        bot.Brain.Grind = option switch
                        {
                            "on" => true,
                            "off" => false,
                            _ => !bot.Brain.Grind
                        };
                        return bot.Brain.Grind
                            ? $"{bot.Name} is hunting hostile NPCs around it"
                            : $"{bot.Name} stopped hunting";
                    });
                    break;
                }
            default:
                CommandManager.SendDefaultHelpText(this, messageOutput);
                break;
        }
    }

    private void Add(BotManager manager, Character character, string name, string abilityName, IMessageOutput messageOutput)
    {
        var ability = AbilityType.Fight;
        if (abilityName != null &&
            (!Enum.TryParse(abilityName, true, out ability) || ability is AbilityType.General or AbilityType.None))
        {
            CommandManager.SendErrorText(this, messageOutput,
                $"Unknown ability \"{abilityName}\". Use one of Fight, Illusion, Adamant, Will, Death, Wild, Magic, Vocation, Romance, Love");
            return;
        }

        // Looks are copied from a targeted player when there is one, otherwise from whoever ran the command
        var appearanceSource = character.CurrentTarget as Character ?? character;

        if (!manager.Create(name, appearanceSource, ability, out var bot, out var error))
        {
            CommandManager.SendErrorText(this, messageOutput, error);
            return;
        }

        BotManager.SaveNewBots();
        if (!manager.Login(bot, out error))
        {
            CommandManager.SendErrorText(this, messageOutput, $"Created {bot.Name}, but: {error}");
            return;
        }

        CommandManager.SendNormalText(this, messageOutput, $"Created |cFFFFFFFF{bot.Name}|r and logged it in");
    }

    private void Populate(BotManager manager, Character character, string countText, string abilityName, IMessageOutput messageOutput)
    {
        // The only ceiling is the configured bot limit. Logins are queued, so a large number does not arrive all at once.
        var maxBots = AAEmu.Game.Models.AppConfiguration.Instance.Bots.MaxBots;
        var room = maxBots - manager.GetBots().Count;
        if (!int.TryParse(countText, out var count) || count < 1)
        {
            CommandManager.SendErrorText(this, messageOutput, "Give a number of bots, 1 or more");
            return;
        }

        if (count > room)
        {
            CommandManager.SendErrorText(this, messageOutput,
                $"There is room for {Math.Max(room, 0)} more bots: {manager.GetBots().Count} exist and the server's Bots.MaxBots is {maxBots}");
            return;
        }

        AbilityType? ability = null;
        if (abilityName != null && !abilityName.Equals("random", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<AbilityType>(abilityName, true, out var parsed) || parsed is AbilityType.General or AbilityType.None)
            {
                CommandManager.SendErrorText(this, messageOutput, $"Unknown ability \"{abilityName}\"");
                return;
            }

            ability = parsed;
        }

        var appearanceSource = character.CurrentTarget as Character ?? character;
        var created = manager.Populate(count, appearanceSource, ability, true, out var error);
        BotManager.SaveNewBots();

        CommandManager.SendNormalText(this, messageOutput,
            $"Created {created.Count} of {count} bots. They log in a few per second and start hunting.");
        if (error != null)
            CommandManager.SendErrorText(this, messageOutput, error);
    }

    private void Seed(BotManager manager, string countText, string raceName, string abilityName, IMessageOutput messageOutput)
    {
        var maxBots = AAEmu.Game.Models.AppConfiguration.Instance.Bots.MaxBots;
        var room = maxBots - manager.GetBots().Count;
        if (!int.TryParse(countText, out var count) || count < 1)
        {
            CommandManager.SendErrorText(this, messageOutput, "Give a number of bots, 1 or more");
            return;
        }

        if (count > room)
        {
            CommandManager.SendErrorText(this, messageOutput,
                $"There is room for {Math.Max(room, 0)} more bots: {manager.GetBots().Count} exist and the server's Bots.MaxBots is {maxBots}");
            return;
        }

        Race? race = null;
        if (raceName != null && !raceName.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<Race>(raceName, true, out var parsedRace) || !BotLooks.PlayableRaces.Contains(parsedRace))
            {
                CommandManager.SendErrorText(this, messageOutput,
                    $"Unknown race \"{raceName}\", use all or one of: {string.Join(", ", BotLooks.PlayableRaces)}");
                return;
            }

            race = parsedRace;
        }

        AbilityType? ability = null;
        if (abilityName != null && !abilityName.Equals("random", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<AbilityType>(abilityName, true, out var parsed) || parsed is AbilityType.General or AbilityType.None)
            {
                CommandManager.SendErrorText(this, messageOutput, $"Unknown ability \"{abilityName}\"");
                return;
            }

            ability = parsed;
        }

        var created = manager.Seed(count, race, ability, out var error);
        BotManager.SaveNewBots();
        CommandManager.SendNormalText(this, messageOutput,
            $"Created {created.Count} of {count} bots at the starting places of {(race.HasValue ? race.Value.ToString() : string.Join(", ", BotLooks.PlayableRaces))}. " +
            "They log in a few per second and set out on their own.");
        if (error != null)
            CommandManager.SendErrorText(this, messageOutput, error);
    }

    private void List(BotManager manager, IMessageOutput messageOutput)
    {
        var bots = manager.GetBots();
        if (bots.Count == 0)
        {
            CommandManager.SendNormalText(this, messageOutput, "There are no bots yet");
            return;
        }

        CommandManager.SendNormalText(this, messageOutput,
            $"{bots.Count(b => b.IsOnline)} of {bots.Count} bots online, {manager.QueuedLogins} waiting to log in. " +
            $"The counters are in {CommandManager.CommandPrefix}{CommandNames[0]} info.");
        foreach (var bot in bots)
        {
            var botCharacter = bot.Character;
            var state = botCharacter != null
                ? $"online, level {botCharacter.Level}, zone {botCharacter.Transform.ZoneId}, {bot.Brain.Activity}"
                : "offline";
            messageOutput.SendMessage($"|cFFFFFFFF{bot.Name}|r: {state}");
        }
    }

    private const string TitleColor = "|cFFFFD200";
    private const string GoodColor = "|cFF7FFF7F";
    private const string BadColor = "|cFFFF6060";
    private const string DimColor = "|cFFA0A0A0";

    /// <summary>
    /// The topics of /bot info, each with the counters of one part of the bot code
    /// </summary>
    private static readonly (string Key, string Title, Func<string> Text)[] s_topics =
    [
        ("server", "Server", ServerDetails),
        ("routes", "Route searches", () => $"{BotPathfinder.Searches} searches, {BotPathfinder.Failures} without a route " +
            $"(no data {BotPathfinder.NoData}, none found {BotPathfinder.NoRoute}, detour {BotPathfinder.Detours}, led back {BotPathfinder.Backtracks}, error {BotPathfinder.Errors})"),
        ("travel", "Travel", () => $"{BotTraveller.Diagnostics}, stopped at the map edge {BotMover.EdgeStops}, put back on the map {BotMover.Rescues}, lost by the world {BotMover.Lost}, turned back and forth {BotMover.Dithers}, {BotStandstill.Diagnostics}, {BotStalemate.Diagnostics}"),
        ("rides", "Carriages and airships", () => BotPassenger.Diagnostics),
        ("quests", "Quests", () => $"{BotQuester.Accepted} taken, {BotQuester.Completed} completed, {BotQuester.Abandoned} given up, {BotQuestCatalog.SupportedQuests} known, {BotQuester.MovedOn} moves to a new area"),
        ("gathering", "Gathering", () => $"{BotGatherer.Gathered} nodes gathered ({BotGatherer.Diagnostics})"),
        ("gear", "Gear", () => $"{BotOutfitter.Equipped} items put on ({BotOutfitter.GearDiagnostics}), {BotOutfitter.Destroyed} stacks thrown out, {BotOutfitter.Sold} sold to merchants"),
        ("skills", "Skills", () => $"{(BotBrain.RotationRulesMatched < 0 ? "not checked yet" : BotBrain.RotationRulesMatched.ToString())} of {BotRotations.Rules.Count} skill rules matched, {BotBrain.Sprints} sprints ({BotBrain.SprintSkillInfo})"),
        ("fights", "Fights", () => BotCombatRules.Diagnostics),
        ("tactics", "Tactics", () => BotTactics.Diagnostics),
        ("roles", "Roles", () => BotBuilds.Diagnostics),
        ("deaths", "Deaths", () => BotDeaths.Diagnostics),
        ("flee", "Flee", () => BotFlee.Diagnostics),
        ("consumables", "Consumables", () => $"{BotConsumables.Diagnostics}. {BotProvisions.Diagnostics}"),
        ("mounts", "Mounts", () => BotRider.Diagnostics),
        ("pets", "Pets", () => BotPet.Diagnostics),
        ("gliders", "Gliders", () => BotGlider.Diagnostics),
        ("water", "Water", () => $"{BotMover.WaterDiagnostics}, {BotFisher.Diagnostics}. {BotAngler.Diagnostics}"),
        ("chat", "Chat", () => $"{BotChatter.Diagnostics}. Questions: {BotKnowledge.Diagnostics}"),
        ("parties", "Parties", () => BotParty.Diagnostics),
        ("orders", "Orders", () => BotOrders.Diagnostics),
        ("expeditions", "Expeditions", () => BotExpeditions.Diagnostics),
        ("auction", "Auction house", () => BotTrader.Diagnostics),
        ("errands", "Errands", () => BotErrands.Diagnostics),
        ("shops", "Honor and badge shops", () => BotPointShopper.Diagnostics),
        ("crafting", "Crafting", () => BotCrafter.Diagnostics),
        ("farming", "Farming", () => BotFarmer.Diagnostics),
        ("land", "Land", () => BotLand.Diagnostics),
        ("packs", "Pack runs", () => BotPackRunner.Diagnostics + ". " + BotPackMaker.Diagnostics + ". " + BotCart.Diagnostics),
        ("sea", "Voyages", () => BotSailor.Diagnostics),
        ("pvp", "PvP", () => BotPvp.Diagnostics),
        ("arena", "Arena", () => BotArena.Diagnostics),
        ("dungeons", "Dungeons", () => $"{BotDungeon.Diagnostics}. {BotOutings.Diagnostics}"),
        ("justice", "Justice", () => BotJustice.Diagnostics),
        ("warzones", "War zones", () => $"{BotWarZone.Diagnostics}. {BotOutings.Battles}"),
        ("character", "Character", () => $"{BotGrowth.Diagnostics}, {BotErrands.Songs} songs played, {BotChair.Sat} times on a chair"),
        ("savings", "Savings", () => BotSavings.Diagnostics),
        ("levels", "Levels", () => $"{BotLeveler.Diagnostics}. {BotPopulationRules.Diagnostics}"),
    ];

    /// <summary>
    /// Whether a word after /bot info names a topic and not a bot
    /// </summary>
    private static bool IsInfoTopic(string word)
    {
        return word.Equals("all", StringComparison.OrdinalIgnoreCase)
            || s_topics.Any(topic => topic.Key.Equals(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Cuts a line of counters into its parts and leaves out the ones that count nothing, so what is left can be read.
    /// What stands in brackets stays in one piece.
    /// </summary>
    internal static string WithoutZeros(string text)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '(')
                depth++;
            else if (c == ')')
                depth = Math.Max(0, depth - 1);

            var ends = depth == 0 && (c is ',' or ';' or '.') && (i + 1 == text.Length || text[i + 1] == ' ');
            if (!ends)
                continue;

            parts.Add(text[start..i].Trim());
            start = i + 1;
        }

        if (start < text.Length)
            parts.Add(text[start..].Trim());

        var kept = parts.Where(part => part.Length > 0 && !CountsNothing(part)).ToList();
        return kept.Count == 0 ? "nothing yet" : string.Join(", ", kept);
    }

    private static bool CountsNothing(string part)
    {
        var outside = part.IndexOf('(') is var bracket and >= 0 ? part[..bracket].Trim() : part;
        return outside.StartsWith("0 ", StringComparison.Ordinal) || outside.EndsWith(" 0", StringComparison.Ordinal) || outside == "0";
    }

    /// <summary>Average and longest time of the passes of a loop during the last minute</summary>
    private static string Passes(AAEmu.Game.Core.Managers.PassTimes times)
    {
        return $"{times.Mean:0.0} ms and {times.Worst:0} at worst";
    }

    /// <summary>
    /// What the loops of the server had to wait for
    /// </summary>
    private static string ServerDetails()
    {
        var npcTimes = AAEmu.Game.Core.Managers.AIManager.Times;
        var manager = BotManager.Instance;
        var seconds = Math.Max(1.0, (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds);
        return $"passes over their time in the last minute {npcTimes.Late} for NPCs and {manager.MoveTimes.Late} for bot movement and {manager.BrainTimes.Late} for bot decisions, "
            + $"slowest NPC {AAEmu.Game.Core.Managers.AIManager.Slowest}, "
            + $"bot decisions mostly {BotManager.BrainSteps.Busiest(5)}, "
            + $"routes ({AAEmu.Game.Models.Game.World.Navigation.NavMesh.Diagnostics}), {AAEmu.Game.Models.Game.World.WorldCell.Diagnostics}, "
            + $"{Monitor.LockContentionCount / seconds:0} waits for a lock per second, {ThreadPool.PendingWorkItemCount} jobs waiting for one of {ThreadPool.ThreadCount} threads, "
            + $"{GC.GetTotalAllocatedBytes() / 1048576.0 / seconds:0} MB of new objects per second";
    }

    private void Section(IMessageOutput messageOutput, string title, string text)
    {
        CommandManager.SendNormalText(this, messageOutput, $"{TitleColor}{title}|r  {WithoutZeros(text)}");
    }

    /// <summary>
    /// What all bots did since the server started, and what the bot loops cost.
    /// Without a topic the few numbers that say whether the bots are well, with one the counters of that part.
    /// </summary>
    private void Status(BotManager manager, IMessageOutput messageOutput, string topic = null)
    {
        if (topic != null)
        {
            foreach (var (key, title, text) in s_topics)
            {
                if (topic.Equals("all", StringComparison.OrdinalIgnoreCase) || topic.Equals(key, StringComparison.OrdinalIgnoreCase))
                    Section(messageOutput, title, text());
            }

            return;
        }

        var config = AAEmu.Game.Models.AppConfiguration.Instance.Bots;
        var bots = manager.GetBots();
        var movePercent = manager.MoveTickMs;
        var brainPercent = manager.BrainTickMs / 2.5;
        var load = Math.Max(movePercent, brainPercent);
        var loadColor = load < 60 ? GoodColor : BadColor;

        CommandManager.SendNormalText(this, messageOutput,
            $"{TitleColor}Bots|r  {bots.Count(b => b.IsOnline)} of {bots.Count} online (limit {config.OnlineTarget}, target {config.TargetPopulation}), " +
            $"{manager.QueuedLogins} waiting to log in, {manager.SeedBacklogCount} still to make, {manager.SessionsEnded} sessions ended");
        CommandManager.SendNormalText(this, messageOutput,
            $"{TitleColor}Load|r  {loadColor}{load:F0}%|r (movement {Passes(manager.MoveTimes)} of 100, decisions {Passes(manager.BrainTimes)} of 250), " +
            $"unwatched bots at {manager.ActivityPercent:F0}% pace" +
            (manager.StuckLoops == null ? "" : $"  {BadColor}STUCK: {manager.StuckLoops}|r"));
        var uptime = (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        var gcPercent = uptime > 0 ? GC.GetTotalPauseDuration().TotalMilliseconds * 100.0 / uptime : 0;
        var npcTimes = AAEmu.Game.Core.Managers.AIManager.Times;
        var npcColor = npcTimes.Mean < 80 && npcTimes.Late < 6 ? GoodColor : BadColor;
        CommandManager.SendNormalText(this, messageOutput,
            $"{TitleColor}Server|r  NPC pass {npcColor}{Passes(npcTimes)}|r of 100 over {AAEmu.Game.Core.Managers.AIManager.TickedCount} NPCs, {AAEmu.Game.Core.Managers.AIManager.AwakeCount} run and {AAEmu.Game.Core.Managers.AIManager.PutOffCount} put off " +
            $"({AAEmu.Game.Core.Managers.AIManager.Forgotten} gone ones dropped), memory {GC.GetTotalMemory(false) / 1048576} MB, " +
            $"paused for memory cleanup {gcPercent:F1}% of the time ({GC.CollectionCount(2)} full cleanups)");
        CommandManager.SendNormalText(this, messageOutput,
            $"{TitleColor}Quests|r  {BotQuester.Accepted} taken, {BotQuester.Completed} completed, {BotQuester.Abandoned} given up");
        Section(messageOutput, "Deaths", BotDeaths.Diagnostics);
        CommandManager.SendNormalText(this, messageOutput,
            $"{TitleColor}Moving|r  {BotPathfinder.Searches} route searches ({BotPathfinder.Failures} without a route), " +
            $"{BotMover.Dithers} bots turned back and forth, {BotMover.EdgeStops} stopped at the map edge, {BotMover.Rescues} put back on the map");
        CommandManager.SendNormalText(this, messageOutput,
            $"{DimColor}More with /bot info <topic> or /bot info all. Topics: {string.Join(", ", s_topics.Select(t => t.Key))}|r");
    }

    /// <summary>
    /// Everything about one bot on a few lines, for finding out why it does what it does
    /// </summary>
    private static string Info(Bot bot)
    {
        var botCharacter = bot.Character;
        if (botCharacter == null)
            return $"|cFFFFFFFF{bot.Name}|r: offline (character {bot.CharacterId}, account {bot.AccountId})";

        var position = botCharacter.Transform.World.Position;
        var target = bot.Brain.Target;
        var leader = bot.Social.Leader;
        var manaPercent = botCharacter.MaxMp > 0 ? botCharacter.Mp * 100L / botCharacter.MaxMp : 0;
        return $"|cFFFFFFFF{bot.Name}|r: level {botCharacter.Level} {botCharacter.Race} {botCharacter.Gender}, " +
               $"{botCharacter.Ability1}/{botCharacter.Ability2}/{botCharacter.Ability3}, health {botCharacter.Hpp}%, mana {manaPercent}%\n" +
               $"Zone {botCharacter.Transform.ZoneId} at {position.X:0}, {position.Y:0}, {position.Z:0}. Doing: {bot.Brain.Activity}. " +
               $"Acting on its own: {(bot.Brain.Grind ? "yes" : "no")}\n" +
               $"Target: {(target == null ? "none" : $"{target.Name} ({target.ObjId})")}. In a party with: {leader?.Name ?? "nobody"}. " +
               $"Walking: {bot.Mover.Mode}, {bot.Mover.RemainingDistance(botCharacter):0} m to go. " +
               $"Quest: {(bot.Brain.CurrentQuestId == 0 ? "none" : bot.Brain.CurrentQuestId.ToString())}, {bot.Brain.QuestsCompleted} handed in. " +
               $"Saves for: {bot.Brain.Savings.Describe(botCharacter)}. " +
               $"Types {BotChatLines.StyleOf(bot.Name).ToString().ToLowerInvariant()}";
    }

    /// <summary>
    /// Runs an action on one named bot, or on every bot when the name is "all", and reports each outcome
    /// </summary>
    private void ForEachBot(BotManager manager, string name, IMessageOutput messageOutput, Func<Bot, string> action)
    {
        List<Bot> bots;
        if (name.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            bots = manager.GetBots();
        }
        else
        {
            var bot = manager.GetBot(name);
            if (bot == null)
            {
                CommandManager.SendErrorText(this, messageOutput, $"There is no bot named \"{name}\"");
                return;
            }

            bots = [bot];
        }

        foreach (var bot in bots)
            CommandManager.SendNormalText(this, messageOutput, action(bot));
    }
}
