using System.Collections.Concurrent;
using System.Diagnostics;
using AAEmu.Commons.Network;
using AAEmu.Commons.Utils;
using AAEmu.Commons.Utils.DB;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Bots;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.StaticValues;
using Jitter2.LinearMath;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Owns the server-side player bots: creates them, logs them in and out, and keeps their connections alive.
/// A bot is a normal character on its own account whose connection has no socket.
/// </summary>
public class BotManager : Singleton<BotManager>
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>What a bot must never be seen without</summary>
    private static readonly EquipmentItemSlot[] s_requiredClothes =
        [EquipmentItemSlot.Chest, EquipmentItemSlot.Legs, EquipmentItemSlot.Feet];

    /// <summary>What dressed bots wear in those slots, per race and gender, to dress one that is not</summary>
    private static readonly ConcurrentDictionary<(Race, Gender), ConcurrentDictionary<EquipmentItemSlot, (uint TemplateId, byte Grade)>> s_spareClothes = new();

    /// <summary>How far around a race's starting point seeded bots are spread, in meters</summary>
    private const float SeedSpread = 8f;

    /// <summary>How far from the reference character a bot is placed, in meters</summary>
    private const float PlacementOffset = 1.5f;

    /// <summary>How often bots move. Clients send their own movement at about this rate.</summary>
    private const int MoveTickMilliseconds = 100;

    /// <summary>How often bots decide what to fight and which skill to use</summary>
    private const int BrainTickMilliseconds = 250;

    private readonly ConcurrentDictionary<string, Bot> _bots = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentQueue<(Bot Bot, bool Grind)> _loginQueue = new();
    private readonly object _opLock = new();
    private bool _initialized;
    private bool _rosterLoaded;
    private bool _autoLoginDone;
    private int _seedBacklog;
    private long _brainPass;
    private long _movePass;
    private DateTime _nextRotation;
    private DateTime _nextRefreshPass;
    // When each bot is next due for a refresh, and the bots that logged out for one and wait to come back
    private readonly ConcurrentDictionary<string, DateTime> _refreshAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (int Level, bool Grind, DateTime LoginAt)> _refreshPending = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _sessionEnds = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How many bots the server makes per second while it fills up to the target population</summary>
    private const int SeedBatch = 3;

    /// <summary>At most this many bots log out, and this many in, each time the sessions are looked at</summary>
    private const int MaxSessionChangesPerPass = 3;

    private static readonly TimeSpan s_rotationInterval = TimeSpan.FromSeconds(30);
    private DateTime _firstTick;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>
    /// Notes what one of the three bot loops is busy with, so a loop that never comes back can be named
    /// </summary>
    /// <param name="name">What to call the loop in the log</param>
    /// <param name="times">Where the time of each step is added up, when that is wanted</param>
    private sealed class LoopWatch(string name, StepTimes times = null)
    {
        private long _started;
        private volatile string _at;
        private volatile string _step;
        private DateTime _nextReport;
        private long _stepStarted;
        private double _slowestTime;

        public void Enter(string at)
        {
            _at = at;
            Interlocked.Exchange(ref _started, Stopwatch.GetTimestamp());
        }

        public void At(string at)
        {
            EndStep();
            _at = at;
            _step = null;
            _slowestTime = 0;
            SlowestStep = null;
        }

        public void Step(string step)
        {
            EndStep();
            _step = step;
        }

        /// <summary>The step that took the most time since the latest call of <see cref="At"/></summary>
        public string SlowestStep { get; private set; }

        /// <summary>Adds up the time of the step that ends now</summary>
        public void EndStep()
        {
            var now = Stopwatch.GetTimestamp();
            var step = _step;
            if (step != null)
            {
                var time = Stopwatch.GetElapsedTime(_stepStarted, now).TotalMilliseconds;
                times?.Add(step, time);
                if (time > _slowestTime)
                {
                    _slowestTime = time;
                    SlowestStep = step;
                }

                _step = null;
            }

            _stepStarted = now;
        }

        public void Leave()
        {
            EndStep();
            Interlocked.Exchange(ref _started, 0);
        }

        /// <summary>Null while the loop is idle or has been busy for less than the limit</summary>
        public string Stuck(TimeSpan limit)
        {
            var started = Interlocked.Read(ref _started);
            if (started == 0)
                return null;
            var busy = Stopwatch.GetElapsedTime(started);
            return busy < limit ? null : $"{name} busy for {busy.TotalSeconds:F0} s at: {_at}{(_step == null ? "" : $", step: {_step}")}";
        }

        public bool ShouldReport(DateTime now)
        {
            if (now < _nextReport)
                return false;
            _nextReport = now + TimeSpan.FromMinutes(1);
            return true;
        }
    }

    private static readonly TimeSpan s_mapWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_stuckAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_slowThink = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Notes which part of its decision a bot is at, for the log line about a slow or stuck decision loop
    /// </summary>
    public void BrainStep(string step) => _brainWatch.Step(step);
    private readonly LoopWatch _tickWatch = new("upkeep loop");
    private readonly LoopWatch _moveWatch = new("movement loop");
    private readonly LoopWatch _brainWatch = new("decision loop", BrainSteps);
    private Timer _watchdog;

    /// <summary>
    /// Which bot loops have not come back for several seconds and where they are, or null when all of them are running.
    /// The loop that moves the monsters is watched as well.
    /// </summary>
    public string StuckLoops
    {
        get
        {
            var stuck = new[] { _tickWatch, _moveWatch, _brainWatch }
                .Select(watch => watch.Stuck(s_stuckAfter))
                .Append(AIManager.Stuck(s_stuckAfter))
                .Where(text => text != null)
                .ToList();
            return stuck.Count == 0 ? null : string.Join("; ", stuck);
        }
    }

    private static readonly TimeSpan s_dumpAfter = TimeSpan.FromSeconds(30);
    private DateTime _nextStackDumpAt;
    private DateTime _nextMonsterReport;

    /// <summary>
    /// Saves what every thread of the server is doing to a file in the log folder, when dotnet-stack is installed
    /// </summary>
    /// <param name="reason">What the log says about it</param>
    private static void DumpStacks(string reason)
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "Logs", $"BotStacks-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            using var process = Process.Start(new ProcessStartInfo("dotnet-stack", $"report -p {Environment.ProcessId}")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (process == null)
                return;

            File.WriteAllText(file, process.StandardOutput.ReadToEnd());
            process.WaitForExit(60000);
            Logger.Error($"{reason}, the stacks of all threads were saved to {file}");
        }
        catch (Exception e)
        {
            Logger.Warn($"{reason}, but the stacks could not be saved. Is dotnet-stack installed? {e.Message}");
        }
    }

    /// <summary>
    /// Runs on a timer of its own, so it still reports when all three loops hang
    /// </summary>
    private void CheckLoops(object state)
    {
        try
        {
            var now = DateTime.UtcNow;
            foreach (var watch in new[] { _tickWatch, _moveWatch, _brainWatch })
            {
                var stuck = watch.Stuck(s_stuckAfter);
                if (stuck == null)
                    continue;

                if (watch.ShouldReport(now))
                    Logger.Error($"Bot {stuck}. Bots stand still until it returns. A stack dump of the server process shows why: dotnet-stack report -p {Environment.ProcessId}");

                if (watch.Stuck(s_dumpAfter) != null)
                    DumpStacksOnce(now);
            }

            if (AIManager.Stuck(s_stuckAfter) is { } monsters && now >= _nextMonsterReport)
            {
                _nextMonsterReport = now + TimeSpan.FromMinutes(1);
                Logger.Error($"The {monsters}. Monsters stand still until it returns.");
            }

            if (AIManager.Stuck(s_dumpAfter) != null)
                DumpStacksOnce(now);

            // The only way to see what the server is busy with is to look while it is
            if (now - ServerLoad.LatestBurst < s_burstAge)
                DumpStacksOnce(now, "The server keeps the processors busy");
        }
        catch (Exception e)
        {
            Logger.Error(e, "Bot loop check failed");
        }
    }

    private static readonly TimeSpan s_burstAge = TimeSpan.FromSeconds(8);

    private void DumpStacksOnce(DateTime now, string reason = "A loop hangs")
    {
        if (now < _nextStackDumpAt)
            return;

        _nextStackDumpAt = now + TimeSpan.FromMinutes(30);
        Task.Run(() => DumpStacks(reason));
    }

    public bool Enabled => Config.Enabled;

    /// <summary>
    /// Starts the keep-alive tick. Safe to call more than once.
    /// </summary>
    public void Initialize()
    {
        lock (_opLock)
        {
            if (_initialized)
                return;
            _initialized = true;
        }

        _watchdog = new Timer(CheckLoops, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5));
        TickManager.Instance.OnTick.Subscribe(Tick, TimeSpan.FromSeconds(1), true);
        TickManager.Instance.OnTick.Subscribe(MoveTick, TimeSpan.FromMilliseconds(MoveTickMilliseconds), true);
        TickManager.Instance.OnTick.Subscribe(BrainTick, TimeSpan.FromMilliseconds(BrainTickMilliseconds), true);
    }

    /// <summary>
    /// All known bots, online and offline
    /// </summary>
    public List<Bot> GetBots()
    {
        EnsureRosterLoaded();
        return [.. _bots.Values.OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public Bot GetBot(string name)
    {
        EnsureRosterLoaded();
        return _bots.GetValueOrDefault(name.NormalizeName());
    }

    /// <summary>
    /// True if the character belongs to a bot account
    /// </summary>
    public static bool IsBot(Character character) => character != null && IsBotAccount(character.AccountId);

    public static bool IsBotAccount(uint accountId) => accountId >= Config.AccountIdBase;

    /// <summary>
    /// Creates a new bot character on a new bot account. The bot stays offline until <see cref="Login"/>.
    /// </summary>
    /// <param name="name">Character name, must pass the normal name rules</param>
    /// <param name="appearanceSource">Character to copy race, gender, looks and position from</param>
    /// <param name="ability">Starting skill tree</param>
    /// <param name="bot">The new bot</param>
    /// <param name="error">What went wrong, when the result is false</param>
    public bool Create(string name, Character appearanceSource, AbilityType ability, out Bot bot, out string error)
    {
        return Create(name, appearanceSource, ability, PlacementOffset, 0f, out bot, out error);
    }

    /// <summary>
    /// Creates a new bot character on a new bot account, placed at an offset from the reference character
    /// </summary>
    /// <param name="name">Character name, must pass the normal name rules</param>
    /// <param name="appearanceSource">Character to copy race, gender, looks and position from</param>
    /// <param name="ability">Starting skill tree</param>
    /// <param name="offsetX">Where to stand relative to the reference character, in meters</param>
    /// <param name="offsetY">Where to stand relative to the reference character, in meters</param>
    /// <param name="bot">The new bot</param>
    /// <param name="error">What went wrong, when the result is false</param>
    public bool Create(string name, Character appearanceSource, AbilityType ability, float offsetX, float offsetY,
        out Bot bot, out string error)
    {
        bot = null;
        if (appearanceSource == null)
        {
            error = "A character to copy the appearance from is required";
            return false;
        }

        var position = appearanceSource.Transform.CloneAsSpawnPosition();
        position.X += offsetX;
        position.Y += offsetY;
        return Create(name, BotLooks.Of(appearanceSource), ability, position, out bot, out error);
    }

    /// <summary>
    /// Creates a new bot character on a new bot account
    /// </summary>
    /// <param name="name">Character name, must pass the normal name rules</param>
    /// <param name="look">Race, gender and face of the bot</param>
    /// <param name="ability">Starting skill tree</param>
    /// <param name="position">Where to stand, or null for the place new characters of that race start at</param>
    /// <param name="bot">The new bot</param>
    /// <param name="error">What went wrong, when the result is false</param>
    /// <param name="spreadLevel">Let the bot start above level 1, where characters of that level are, per the level settings</param>
    public bool Create(string name, BotLook look, AbilityType ability, WorldSpawnPosition position, out Bot bot, out string error, bool spreadLevel = false)
    {
        bot = null;
        if (!CheckEnabled(out error))
            return false;

        if (look == null)
        {
            error = "A look for the bot is required";
            return false;
        }

        EnsureRosterLoaded();
        name = name.NormalizeName();

        lock (_opLock)
        {
            if (_bots.Count >= Config.MaxBots)
            {
                error = $"Bot limit reached ({Config.MaxBots})";
                return false;
            }

            var nameCheck = NameManager.Instance.ValidateCharacterName(name);
            if (nameCheck != CharacterCreateError.Ok)
            {
                error = $"Name \"{name}\" is not usable ({nameCheck})";
                return false;
            }

            var accountId = GetNextAccountId();
            if (accountId >= int.MaxValue)
            {
                error = "No bot account ids left, lower Bots.AccountIdBase";
                return false;
            }

            try
            {
                // Creates the game account row. The very first account on a server gets elevated access, a bot never should.
                AccountManager.Instance.GetAccountDetails(accountId);
                ResetAccountAccessLevel(accountId);

                // Creation only needs a connection to report back to, it is never registered anywhere
                var connection = new GameConnection(new BotSession()) { AccountId = accountId };

                CharacterManager.Instance.Create(connection, name, look.Race, look.Gender, look.BodyItems,
                    look.ModelParams, ability, AbilityType.None, AbilityType.None, 1);

                var character = connection.Characters.Values.FirstOrDefault();
                if (character == null)
                {
                    error = "Character creation failed, see the server log";
                    return false;
                }

                // Character creation already put it where its race starts
                if (position != null)
                    character.Transform.ApplyWorldSpawnPosition(position);
                character.AccessLevel = 0;
                EnsureDressed(character);
                BotLeveler.Arm(character, Random.Shared);

                // A bot the server makes on its own may start further along than level 1, where characters of that level are
                if (spreadLevel && BotLeveler.Prepare(character, Random.Shared, out var levelPosition) && levelPosition != null)
                    character.Transform.ApplyWorldSpawnPosition(levelPosition);
                character.SaveDirectlyToDatabase();

                bot = new Bot(character.Name, character.Id, accountId) { Race = character.Race };
                _bots[bot.Name] = bot;
                Logger.Info($"Created bot {bot}");
                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Failed to create bot {name}");
                error = $"Failed to create bot: {e.Message}";
                return false;
            }
        }
    }

    /// <summary>
    /// Brings a bot into the world through the same packet handlers a client uses
    /// </summary>
    public bool Login(Bot bot, out string error)
    {
        if (!CheckEnabled(out error))
            return false;

        if (!WorldsReady())
        {
            error = "The server is still starting, try again in a moment";
            return false;
        }

        lock (_opLock)
        {
            if (bot.Connection != null)
            {
                error = $"{bot.Name} is already online";
                return false;
            }

            if (AccountManager.Instance.Contains(bot.AccountId))
            {
                error = $"Account {bot.AccountId} is already in use";
                return false;
            }

            try
            {
                var connection = bot.OpenConnection();
                for (var attempt = 0; attempt < 8 && GameConnectionTable.Instance.GetConnection(connection.Id) != null; attempt++)
                    connection = bot.OpenConnection();

                bot.Session.SkipEncoding = Config.SkipPacketEncoding;
                bot.Session.Closed += _ => OnSessionClosed(bot);
                GameConnectionTable.Instance.AddConnection(connection);
                AccountManager.Instance.Add(connection);
                connection.LoadAccount();

                if (!connection.Characters.ContainsKey(bot.CharacterId))
                {
                    error = $"Character {bot.CharacterId} no longer exists";
                    Disconnect(bot);
                    return false;
                }

                var selected =
                    bot.Send<CSSelectCharacterPacket>(s => s.Write(bot.CharacterId).Write(false).Write((byte)0))
                    && connection.ActiveChar != null;

                // Before it becomes visible, so nobody ever sees a bot without clothes
                if (selected)
                {
                    EnsureDressed(connection.ActiveChar);
                    var newTrees = BotBuilds.IsDue(connection.ActiveChar) && BotBuilds.Align(connection.ActiveChar, connection.ActiveChar.Level) > 0;
                    BotLeveler.ArmForRole(connection.ActiveChar, Random.Shared, newTrees);
                    BotLeveler.Arm(connection.ActiveChar, Random.Shared);
                    BotLeveler.Dress(connection.ActiveChar, Random.Shared);
                    BotGlider.GiveGlider(connection.ActiveChar);

                    // A bot that logged out to be refreshed comes back further along
                    if (_refreshPending.TryRemove(bot.Name, out var refresh)
                        && BotLeveler.Refresh(connection.ActiveChar, refresh.Level, Random.Shared, out var refreshPlace))
                    {
                        BotPopulationRules.CountRefreshed();
                        if (refreshPlace != null)
                            connection.ActiveChar.Transform.ApplyWorldSpawnPosition(refreshPlace);
                    }

                    // Loaded on this thread, the loop that moves all bots would have to wait for it otherwise
                    var place = connection.ActiveChar.Transform;
                    if (AppConfiguration.Instance.HeightMapsEnable && place.WorldId == WorldManager.DefaultWorldTemplateId)
                        WorldManager.Instance.MainWorld?.Template.GetHeight(place.World.Position.X, place.World.Position.Y);
                }

                var entered = selected
                    && bot.Send<CSSpawnCharacterPacket>(WriteVisualOptions)
                    && connection.State == GameState.World
                    && bot.Send<CSNotifyInGamePacket>()
                    && bot.Send<CSNotifyInGameCompletedPacket>();

                if (!entered)
                {
                    error = $"{bot.Name} could not enter the world, see the server log";
                    Disconnect(bot);
                    return false;
                }

                Logger.Info($"Bot {bot} entered the world");
                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Bot {bot} failed to log in");
                error = $"Login failed: {e.Message}";
                Disconnect(bot);
                return false;
            }
        }
    }

    /// <summary>
    /// Saves the bot and takes it out of the world. The character stays in the database.
    /// </summary>
    public bool Logout(Bot bot, out string error)
    {
        error = null;
        if (bot.Connection == null)
        {
            error = $"{bot.Name} is not online";
            return false;
        }

        Disconnect(bot);
        return true;
    }

    /// <summary>
    /// Moves an online bot next to another character in the same world instance
    /// </summary>
    public bool Summon(Bot bot, Character target, out string error)
    {
        error = null;
        var character = bot.Character;
        if (character == null)
        {
            error = $"{bot.Name} is not online";
            return false;
        }

        if (character.Transform.InstanceId != target.Transform.InstanceId)
        {
            error = $"{bot.Name} is in another world instance";
            return false;
        }

        var position = target.Transform.World.Position;
        var rotation = target.Transform.World.Rotation;

        if (!BotMover.InsideWorld(character, position.X, position.Y))
        {
            error = $"{target.Name} is outside the map";
            return false;
        }

        // No client is driving this character, so the server moves it and shows it again to everyone nearby
        LetGoOfEverything(bot, character);
        bot.Mover.ClearPath();
        character.Hide();
        character.SetPosition(position.X + PlacementOffset, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z);
        character.Show();
        return true;
    }

    /// <summary>
    /// Takes a bot off whatever it rides, sails or stands on before it is put somewhere else.
    /// A place in the world counts as an offset for whoever is still attached to something, a bot moved
    /// that way ended up kilometers from where it was sent.
    /// </summary>
    private static void LetGoOfEverything(Bot bot, Character character)
    {
        // A bot that is moved out of the saddle would leave its seat marked as taken
        if (character.IsRiding)
            bot.Brain.DismountLostMount(character);
        bot.Brain.Passenger.LetGo(character);
        bot.Brain.Sailor.LetGo(character);
        character.Transform.Parent = null;
        character.Transform.StickyParent = null;
    }

    /// <summary>
    /// Moves an online bot to a position in its current world instance, keeping the way it faces
    /// </summary>
    public bool Teleport(Bot bot, float x, float y, float z)
    {
        var character = bot.Character;
        if (character == null)
            return false;

        if (!BotMover.InsideWorld(character, x, y))
        {
            // A place outside the map has no ground and no zone, whatever data named it
            BotMover.CountEdgeStop();
            Logger.Warn($"Bot {bot.Name} was not moved to {x:0}, {y:0}, that place is outside the map");
            return false;
        }

        LetGoOfEverything(bot, character);

        // Mobs that still hunt the bot would follow it to the new place and never leave their fight
        foreach (var hunter in character.IsInAggroListOf.Values)
            (hunter as Unit)?.ClearAggroOfUnit(character);

        var rotation = character.Transform.World.Rotation;
        bot.Mover.ClearPath();
        if (AppConfiguration.Instance.HeightMapsEnable && character.ParentWorld?.Template.LoadAhead(new JVector(x, y, z), Bot.MapRange) == false)
            bot.MapDeadline = DateTime.UtcNow + s_mapWait;
        character.Hide();
        character.SetPosition(x, y, z, rotation.X, rotation.Y, rotation.Z);
        character.Show();
        return true;
    }

    /// <summary>
    /// Moves a bot to a random spot around a place, so that bots sent to one place do not stand inside each other
    /// </summary>
    public bool TeleportNear(Bot bot, float x, float y, float z, float radius)
    {
        var angle = Random.Shared.NextSingle() * MathF.Tau;
        var distance = MathF.Sqrt(Random.Shared.NextSingle()) * radius;
        return Teleport(bot, x + MathF.Cos(angle) * distance, y + MathF.Sin(angle) * distance, z);
    }

    private static bool CheckEnabled(out string error)
    {
        error = Config.Enabled ? null : "Bots are disabled (Bots.Enabled in the config)";
        return Config.Enabled;
    }

    private void Tick(TimeSpan delta)
    {
        if (!Config.Enabled)
            return;

        var now = DateTime.UtcNow;
        _tickWatch.Enter("keep-alive");
        try
        {
            KeepAlive(now);
            _tickWatch.At("looking for players near bots");
            UpdateNearPlayer();
            UpdateActivity();
            _tickWatch.At("login queue");
            ProcessLoginQueue();
            if (_autoLoginDone)
            {
                _tickWatch.At("making new bots");
                SeedBacklog();
                _tickWatch.At("session rotation");
                RotateSessions(now);
                _tickWatch.At("refreshing bots");
                RefreshBots(now);
                _tickWatch.At("expeditions");
                BotExpeditions.Upkeep(now);
                _tickWatch.At("groups");
                BotGroups.Upkeep(now);
                _tickWatch.At("arena queues");
                BotArenaQueue.Upkeep(now);
                _tickWatch.At("outings");
                BotOutings.Upkeep(now);
                BotDungeons.Upkeep(now);
                _tickWatch.At("world news");
                BotWorldNews.Upkeep(now);
            }
        }
        finally
        {
            _tickWatch.Leave();
        }

        if (_autoLoginDone || !WorldsReady())
            return;

        // The delay counts from the moment the worlds are complete, not from the first tick,
        // which fires while the server is still loading
        if (_firstTick == default)
            _firstTick = now;
        if (now - _firstTick < TimeSpan.FromSeconds(Config.AutoLoginDelaySeconds))
            return;

        _autoLoginDone = true;
        EnsureRosterLoaded();
        StartPopulation();
    }

    /// <summary>
    /// Whether a bot thinks on this decision pass. A watched bot always does, the others take turns so that each
    /// thinks once every <paramref name="divider"/> passes and the work is spread evenly.
    /// </summary>
    public static bool ThinksThisPass(bool nearPlayer, long pass, uint botId, int divider)
    {
        return nearPlayer || divider <= 1 || (pass + botId) % divider == 0;
    }

    /// <summary>
    /// How fast bots nobody is watching run, as a share of their normal pace: 100 is normal, lower when the bot
    /// loops are short of time
    /// </summary>
    public double ActivityPercent { get; private set; } = 100;

    /// <summary>
    /// The next activity figure: down quickly while the loops use more of their time than the high mark,
    /// back up slowly once they are under the low mark
    /// </summary>
    /// <param name="current">Activity now, in percent</param>
    /// <param name="load">Share of its time budget the busiest bot loop uses, 1 is all of it</param>
    /// <param name="high">Load above which bots are slowed, in percent</param>
    /// <param name="low">Load below which bots are sped up, in percent</param>
    /// <param name="min">Lowest activity allowed, in percent</param>
    public static double NextActivity(double current, double load, int high, int low, int min)
    {
        var floor = Math.Clamp(min, 1, 100);
        var next = current;
        if (load * 100 > high)
            next = current * 0.85;
        else if (load * 100 < low)
            next = current + 3;
        return Math.Clamp(next, floor, 100);
    }

    /// <summary>
    /// A figure such as a stride or divider stretched for the current activity: twice as long at half the activity
    /// </summary>
    public static int Stretch(int normal, double activityPercent, int max)
    {
        if (normal <= 1)
            return 1;
        var stretched = (int)Math.Round(normal * 100.0 / Math.Max(1.0, activityPercent));
        return Math.Clamp(stretched, normal, Math.Max(normal, max));
    }

    private void UpdateActivity()
    {
        if (!Config.LoadControl)
        {
            ActivityPercent = 100;
            return;
        }

        var load = Math.Max(MoveTickMs / MoveTickMilliseconds, BrainTickMs / BrainTickMilliseconds);
        ActivityPercent = NextActivity(ActivityPercent, load, Config.LoadHighPercent, Config.LoadLowPercent, Config.MinActivityPercent);
    }

    /// <summary>
    /// Notes for every bot whether a player is near it
    /// </summary>
    private void UpdateNearPlayer()
    {
        var range = Config.IdleDistance;
        var players = Config.IdleThinkDivider > 1
            ? WorldManager.Instance.GetAllCharacters().Where(player => !IsBot(player)).ToList()
            : null;

        // A bot in a player's party is watched from anywhere, its health bar is on that player's screen.
        // Bots that only have each other in their party are not.
        var inPlayerParty = new HashSet<uint>();
        foreach (var player in players?.Where(player => player.InParty) ?? [])
        {
            foreach (var member in TeamManager.Instance.GetActiveTeamByUnit(player.Id)?.Members ?? [])
            {
                if (member?.Character != null)
                    inPlayerParty.Add(member.Character.Id);
            }
        }

        foreach (var bot in _bots.Values)
        {
            var character = bot.Character;
            if (character == null)
                continue;

            if (players == null)
            {
                bot.NearPlayer = true;
                continue;
            }

            var near = false;
            var position = character.Transform.World.Position;
            foreach (var player in players)
            {
                if (player.Transform.InstanceId != character.Transform.InstanceId)
                    continue;

                var other = player.Transform.World.Position;
                var dx = other.X - position.X;
                var dy = other.Y - position.Y;
                if (dx * dx + dy * dy <= range * range)
                {
                    near = true;
                    break;
                }
            }

            bot.NearPlayer = near || inPlayerParty.Contains(character.Id);
        }
    }

    /// <summary>
    /// How many bots to bring online out of a roster: all of them without a limit, otherwise the limit
    /// </summary>
    public static int OnlineQuota(int rosterCount, int onlineTarget)
    {
        return onlineTarget > 0 ? Math.Min(rosterCount, onlineTarget) : rosterCount;
    }

    /// <summary>
    /// How long a bot stays online this time, in minutes: somewhere between the two limits, whichever way round they are given
    /// </summary>
    public static int SessionMinutes(int min, int max, Random random)
    {
        var low = Math.Max(1, Math.Min(min, max));
        var high = Math.Max(low, Math.Max(min, max));
        return random.Next(low, high + 1);
    }

    /// <summary>
    /// Once after a server start: logs the roster in, or part of it when only so many may be online,
    /// and notes how many bots are still to be made to reach the target population
    /// </summary>
    private void StartPopulation()
    {
        var roster = GetBots();
        var wanted = Math.Min(Config.TargetPopulation, Config.MaxBots);
        _seedBacklog = Math.Max(0, wanted - roster.Count);
        if (_seedBacklog > 0)
            Logger.Info($"Bot population: {roster.Count} bots exist, making {_seedBacklog} more to reach {wanted}");

        if (!Config.AutoLogin)
            return;

        var quota = OnlineQuota(roster.Count, Config.OnlineTarget);
        foreach (var bot in roster.OrderBy(_ => Random.Shared.Next()).Take(quota))
            QueueLogin(bot, Config.AutoGrind || Config.OnlineTarget > 0);
    }

    /// <summary>
    /// Makes a few of the bots that are still missing from the target population. A few per second, creating a
    /// character writes to the database.
    /// </summary>
    private void SeedBacklog()
    {
        if (_seedBacklog <= 0 || !_loginQueue.IsEmpty)
            return;

        var batch = Math.Min(_seedBacklog, SeedBatch);
        var created = Seed(batch, null, null, out var error, true);
        _seedBacklog -= batch;
        if (created.Count < batch)
        {
            Logger.Warn($"Bot population: stopped making bots, {error}");
            _seedBacklog = 0;
        }

        if (_seedBacklog <= 0)
            SaveNewBots();
    }

    /// <summary>
    /// Writes the faces and the gear of new bots to the database, once for all that were just made.
    /// A full save for every single one would hold up a server with many bots for minutes.
    /// </summary>
    public static void SaveNewBots()
    {
        if (!SaveManager.Instance.DoSave())
            Logger.Warn("The faces and the gear of the new bots were not saved yet, the next auto-save does it");
    }

    /// <summary>
    /// Keeps the number of bots online at the configured figure and lets them take turns: a bot whose session is
    /// over logs out when it is not busy with a player, and one that was offline takes its place.
    /// </summary>
    private void RotateSessions(DateTime now)
    {
        if (Config.OnlineTarget <= 0 || !Config.AutoLogin || now < _nextRotation)
            return;
        _nextRotation = now + s_rotationInterval;

        // Logins still under way would be counted as missing
        if (!_loginQueue.IsEmpty || _seedBacklog > 0)
            return;

        var online = new List<Bot>();
        var offline = new List<Bot>();
        foreach (var bot in _bots.Values)
        {
            if (bot.Connection != null)
            {
                online.Add(bot);
                _sessionEnds.TryAdd(bot.Name, now + TimeSpan.FromMinutes(SessionMinutes(Config.SessionMinutesMin, Config.SessionMinutesMax, Random.Shared)));
            }
            else
            {
                offline.Add(bot);
                _sessionEnds.TryRemove(bot.Name, out _);
            }
        }

        // Too many online, or sessions that are over while someone is waiting for a turn
        var excess = online.Count - Config.OnlineTarget;
        var leaving = 0;
        foreach (var bot in online.OrderBy(b => _sessionEnds.GetValueOrDefault(b.Name, now)))
        {
            if (leaving >= MaxSessionChangesPerPass)
                break;

            var sessionOver = _sessionEnds.GetValueOrDefault(bot.Name, DateTime.MaxValue) <= now;
            if (excess <= 0 && !(sessionOver && offline.Count > leaving))
                break;
            if (!CanEndSession(bot))
                continue;

            Logger.Info($"Bot {bot.Name} ends its session");
            Disconnect(bot);
            _sessionEnds.TryRemove(bot.Name, out _);
            SessionsEnded++;
            leaving++;
            excess--;
        }

        var missing = Config.OnlineTarget - (online.Count - leaving);
        foreach (var bot in offline.OrderBy(_ => Random.Shared.Next()).Take(Math.Min(missing, MaxSessionChangesPerPass)))
            QueueLogin(bot, true);
    }

    /// <summary>
    /// Now and then a bot logs out and comes back at a higher level with the gear and the place that go with it,
    /// so that the population does not stay what it was on the day it was made
    /// </summary>
    private void RefreshBots(DateTime now)
    {
        if (!Config.Refresh || now < _nextRefreshPass)
            return;
        _nextRefreshPass = now + s_rotationInterval;

        // Back in once the logout has been saved
        foreach (var (name, entry) in _refreshPending)
        {
            if (entry.LoginAt > now)
                continue;

            if (!_bots.TryGetValue(name, out var waiting))
            {
                _refreshPending.TryRemove(name, out _);
            }
            else if (waiting.Connection == null)
            {
                _refreshPending[name] = (entry.Level, entry.Grind, DateTime.MaxValue);
                QueueLogin(waiting, entry.Grind);
            }
        }

        var started = 0;
        foreach (var bot in _bots.Values)
        {
            if (bot.Connection == null)
                continue;

            var due = _refreshAt.GetOrAdd(bot.Name, _ => now + NextRefresh());
            if (due > now || started >= MaxSessionChangesPerPass || !CanEndSession(bot))
                continue;

            _refreshAt[bot.Name] = now + NextRefresh();
            var character = bot.Character;
            var level = BotLeveler.RollRefreshLevel(character, Random.Shared);
            if (!BotPopulationRules.RefreshChanges(character.Level, level, Config.RefreshGear))
            {
                BotPopulationRules.CountRefreshSkipped();
                continue;
            }

            Logger.Info($"Bot {bot.Name} logs out to be refreshed, level {character.Level} to {level}");
            var grind = bot.Brain.Grind;
            Disconnect(bot);
            _sessionEnds.TryRemove(bot.Name, out _);
            _refreshPending[bot.Name] = (level, grind, now + TimeSpan.FromSeconds(15));
            started++;
        }
    }

    private static TimeSpan NextRefresh()
    {
        return BotPopulationRules.RefreshDelay(Config.RefreshHoursMin, Config.RefreshHoursMax, Random.Shared.NextDouble());
    }

    /// <summary>
    /// A bot does not log out in the middle of a fight or a duel, or while it is in a player's party
    /// </summary>
    private static bool CanEndSession(Bot bot)
    {
        var character = bot.Character;
        if (character == null || bot.IsLeaving)
            return false;

        return bot.Social.Leader == null && bot.Brain.Target == null && !character.IsInBattle && !character.IsInDuel && !character.IsDead
               && bot.Arena.IsFree && !bot.Brain.Passenger.IsBusy && !bot.Brain.Outing.IsBusy;
    }

    /// <summary>Sessions that ended to make room for another bot since the server started, for the bot list</summary>
    public int SessionsEnded { get; private set; }

    /// <summary>Bots that are still to be made to reach the target population</summary>
    public int SeedBacklogCount => _seedBacklog;

    /// <summary>
    /// Asks for a bot to be logged in soon. Logins are spread out, a few per second,
    /// because each one loads a character from the database.
    /// </summary>
    /// <param name="bot">Bot to log in</param>
    /// <param name="grind">Start hunting as soon as it is in the world</param>
    public void QueueLogin(Bot bot, bool grind)
    {
        _loginQueue.Enqueue((bot, grind));
    }

    /// <summary>
    /// Number of bots waiting for their turn to log in
    /// </summary>
    public int QueuedLogins => _loginQueue.Count;

    private void ProcessLoginQueue()
    {
        if (!WorldsReady())
            return;

        for (var i = 0; i < Math.Max(1, Config.LoginsPerSecond) && _loginQueue.TryDequeue(out var entry); i++)
        {
            var (bot, grind) = entry;
            if (bot.Connection != null || !_bots.ContainsKey(bot.Name))
                continue;

            _tickWatch.At($"logging in {bot.Name}");
            if (!Login(bot, out var error))
            {
                Logger.Warn($"Queued login of bot {bot.Name} failed: {error}");
                continue;
            }

            if (grind)
                bot.Brain.Grind = true;
        }
    }

    /// <summary>
    /// Creates a number of bots with made-up names around a character and queues them for login
    /// </summary>
    /// <param name="count">How many to create</param>
    /// <param name="appearanceSource">Character whose race, gender and looks every new bot copies</param>
    /// <param name="ability">Starting skill tree, or null to pick one at random for each bot</param>
    /// <param name="grind">Start hunting after login</param>
    /// <param name="error">Why creation stopped early, when fewer bots than asked for were made</param>
    /// <returns>The bots that were created</returns>
    public List<Bot> Populate(int count, Character appearanceSource, AbilityType? ability, bool grind, out string error)
    {
        error = null;
        var created = new List<Bot>();
        var random = Random.Shared;

        // Rings around the reference character, wide enough that the bots do not stand inside each other
        var ringRadius = MathF.Max(3f, MathF.Sqrt(count) * 2f);

        for (var i = 0; i < count; i++)
        {
            string name = null;
            for (var attempt = 0; attempt < 50 && name == null; attempt++)
            {
                var candidate = BotNames.Generate(random);
                if (NameManager.Instance.ValidateCharacterName(candidate) == CharacterCreateError.Ok)
                    name = candidate;
            }

            if (name == null)
            {
                error = "Ran out of free names";
                break;
            }

            var angle = random.NextSingle() * MathF.Tau;
            var distance = 2f + random.NextSingle() * ringRadius;
            var botAbility = ability ?? BotBuildRules.PickMain(random.Next(100));

            // Same race as the reference character so the bots are on its side, but each with a face of its own
            var look = Config.VaryLooks ? BotLooks.Pick(appearanceSource.Race, null, random) : null;
            look ??= BotLooks.Of(appearanceSource);

            var position = appearanceSource.Transform.CloneAsSpawnPosition();
            position.X += MathF.Cos(angle) * distance;
            position.Y += MathF.Sin(angle) * distance;

            if (!Create(name, look, botAbility, position, out var bot, out error))
                break;

            created.Add(bot);
            QueueLogin(bot, grind);
        }

        return created;
    }

    /// <summary>
    /// Creates bots of the playable races where new characters of each race start, the way players arrive in the world.
    /// They log in through the queue and act on their own from there.
    /// </summary>
    /// <param name="count">How many bots to create</param>
    /// <param name="race">Race of the bots, or null to even out the playable races</param>
    /// <param name="ability">Starting skill tree, or null for a random combat tree per bot</param>
    /// <param name="error">Why it stopped early, when it did</param>
    /// <param name="keepOnlineTarget">Leave new bots offline once Bots.OnlineTarget is reached, they get their turn later</param>
    /// <returns>The bots that were created</returns>
    public List<Bot> Seed(int count, Race? race, AbilityType? ability, out string error, bool keepOnlineTarget = false)
    {
        error = null;
        var created = new List<Bot>();
        var random = Random.Shared;

        var races = race.HasValue ? [race.Value] : BotLooks.PlayableRaces.ToArray();
        if (races.Length == 0)
        {
            error = "The game data has no faces to give bots, use populate next to a player instead";
            return created;
        }

        EnsureRosterLoaded();
        var botRaces = BotPopulationRules.PickRaces(races, _bots.Values.Select(bot => bot.Race), count);

        for (var i = 0; i < count; i++)
        {
            var botRace = botRaces[i];
            var look = BotLooks.Pick(botRace, null, random);
            if (look == null)
            {
                error = $"The game data has no face for race {botRace}";
                break;
            }

            var name = FindFreeName(random);
            if (name == null)
            {
                error = "Ran out of free names";
                break;
            }

            WorldSpawnPosition position;
            try
            {
                var start = CharacterManager.Instance.GetTemplate(look.Race, look.Gender).SpawnPosition;
                position = start.Clone();
            }
            catch (KeyNotFoundException)
            {
                error = $"This server has no starting place for race {botRace}";
                break;
            }

            // Spread out around the starting point, new characters would otherwise all stand in one spot
            var angle = random.NextSingle() * MathF.Tau;
            var distance = 1f + random.NextSingle() * SeedSpread;
            position.X += MathF.Cos(angle) * distance;
            position.Y += MathF.Sin(angle) * distance;

            var botAbility = ability ?? BotBuildRules.PickMain(random.Next(100));
            _tickWatch.At($"creating {name}");
            if (!Create(name, look, botAbility, position, out var bot, out error, true))
                break;

            created.Add(bot);
            if (!keepOnlineTarget || HasRoomOnline())
                QueueLogin(bot, true);
        }

        return created;
    }

    /// <summary>
    /// Makes sure a bot wears a shirt, trousers and shoes. A missing piece is taken from what another bot of the same
    /// race and gender wears, and failing that from an NPC of that race.
    /// </summary>
    private static void EnsureDressed(Character character)
    {
        try
        {
            var equipment = character.Inventory?.Equipment;
            if (equipment == null)
                return;

            var key = (character.Race, character.Gender);
            var spare = s_spareClothes.GetOrAdd(key, _ => new ConcurrentDictionary<EquipmentItemSlot, (uint, byte)>());
            var missing = new List<EquipmentItemSlot>();
            foreach (var slot in s_requiredClothes)
            {
                var worn = equipment.GetItemBySlot((int)slot);
                if (worn == null)
                    missing.Add(slot);
                else
                    spare[slot] = (worn.TemplateId, worn.Grade);
            }

            if (missing.Count == 0)
                return;

            BotLooks.TryGetClothes(character.Race, character.Gender, out var shirt, out var pants, out var shoes);
            foreach (var slot in missing)
            {
                uint templateId;
                byte grade = 0;
                if (spare.TryGetValue(slot, out var known))
                {
                    (templateId, grade) = known;
                }
                else
                {
                    templateId = slot switch
                    {
                        EquipmentItemSlot.Chest => shirt,
                        EquipmentItemSlot.Legs => pants,
                        _ => shoes
                    };
                }

                var item = templateId != 0 ? ItemManager.Instance.Create(templateId, 1, grade) : null;
                if (item == null)
                {
                    Logger.Error($"Bot {character.Name} has nothing on its {slot} and no clothes were found for {character.Race} {character.Gender}");
                    continue;
                }

                item.SlotType = SlotType.Equipment;
                item.Slot = (int)slot;
                if (equipment.AddOrMoveExistingItem(ItemTaskType.Invalid, item, (int)slot))
                    Logger.Warn($"Bot {character.Name} had nothing on its {slot}, dressed it in item {templateId}");
                else
                    Logger.Error($"Bot {character.Name} has nothing on its {slot} and could not put on item {templateId}");
            }
        }
        catch (Exception e)
        {
            Logger.Error(e, $"Could not check the clothes of bot {character.Name}");
        }
    }

    /// <summary>
    /// Whether another bot may come online without going over Bots.OnlineTarget
    /// </summary>
    private bool HasRoomOnline()
    {
        return Config.OnlineTarget <= 0 || _bots.Values.Count(bot => bot.Connection != null) + _loginQueue.Count < Config.OnlineTarget;
    }

    private static string FindFreeName(Random random)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var candidate = BotNames.Generate(random);
            if (NameManager.Instance.ValidateCharacterName(candidate) == CharacterCreateError.Ok)
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Logs a bot out and deletes its character. The name is released when the server is set up to release names.
    /// </summary>
    public bool Remove(Bot bot, out string error)
    {
        error = null;
        if (bot.Connection != null)
            Disconnect(bot);

        lock (_opLock)
        {
            try
            {
                var deletedName = bot.Name;
                if (AppConfiguration.Instance.Account.DeleteReleaseName)
                {
                    // Same renaming the normal character deletion does, it frees the name for reuse
                    deletedName = "!" + bot.Name;
                    NameManager.Instance.RemoveCharacterId(bot.CharacterId);
                    NameManager.Instance.AddCharacter(bot.CharacterId, deletedName, bot.AccountId);
                }

                using var connection = MySQL.CreateConnection();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE characters SET deleted = 1, name = @name WHERE id = @id AND account_id = @account";
                command.Parameters.AddWithValue("@name", deletedName);
                command.Parameters.AddWithValue("@id", bot.CharacterId);
                command.Parameters.AddWithValue("@account", bot.AccountId);
                command.ExecuteNonQuery();

                _bots.TryRemove(bot.Name, out _);
                Logger.Info($"Removed bot {bot}");
                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Failed to remove bot {bot}");
                error = $"Failed to remove {bot.Name}: {e.Message}";
                return false;
            }
        }
    }

    /// <summary>
    /// True once the main world exists and every world has all of its managers.
    /// A world is listed before its managers are created, and logging in during that gap fails.
    /// </summary>
    private static bool WorldsReady()
    {
        // GetWorld would log a fatal error on every call while the main world is missing
        var hasMainWorld = false;
        foreach (var world in WorldManager.Instance.GetWorlds())
        {
            // TransferManager is the last one WorldManager creates
            if (world.SlaveManager == null || world.MateManager == null || world.TransferManager == null)
                return false;
            hasMainWorld |= world.Id == WorldManager.DefaultInstanceId;
        }

        return hasMainWorld;
    }

    private void MoveTick(TimeSpan delta)
    {
        if (!Config.Enabled)
            return;

        var started = Stopwatch.GetTimestamp();
        var seconds = (float)delta.TotalSeconds;
        var pass = _movePass++;
        var stride = Stretch(Config.IdleMoveStride, ActivityPercent, Config.IdleMoveStrideMax);
        _moveWatch.Enter("start");
        foreach (var bot in _bots.Values)
        {
            if (!bot.IsOnline || bot.IsLeaving || bot.IsWaitingForMap(DateTime.UtcNow))
                continue;

            // A bot nobody can see takes one long step now and then: the same distance for a fraction of the work
            var coarse = stride > 1 && !bot.NearPlayer;
            if (coarse)
            {
                bot.MoveDebt += seconds;
                if ((pass + bot.CharacterId) % stride != 0)
                    continue;
            }

            var step = coarse ? bot.MoveDebt : seconds;
            bot.MoveDebt = 0f;

            try
            {
                _moveWatch.At(bot.Name);
                bot.Mover.Update(step, coarse);
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Bot {bot.Name} failed to move, stopping it");
                bot.Mover.Reset();
            }
        }

        _moveWatch.Leave();
        MoveTimes.AddSince(started);
        MoveTickMs = Smooth(MoveTickMs, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>How long the latest movement passes took. One is due every 100 milliseconds.</summary>
    public PassTimes MoveTimes { get; } = new(MoveTickMilliseconds);

    /// <summary>How long the latest decision passes took. One is due every 250 milliseconds.</summary>
    public PassTimes BrainTimes { get; } = new(BrainTickMilliseconds);

    /// <summary>Which parts of the decisions their time goes to</summary>
    public static StepTimes BrainSteps { get; } = new();

    /// <summary>
    /// Average time one movement pass over all bots takes, in milliseconds. It runs every 100 ms.
    /// </summary>
    public double MoveTickMs { get; private set; }

    /// <summary>
    /// Average time one decision pass over all bots takes, in milliseconds. It runs every 250 ms.
    /// </summary>
    public double BrainTickMs { get; private set; }

    /// <summary>
    /// Running average that follows changes within about twenty samples
    /// </summary>
    private static double Smooth(double average, double sample) => average <= 0 ? sample : average * 0.95 + sample * 0.05;

    private void BrainTick(TimeSpan delta)
    {
        if (!Config.Enabled)
            return;

        var started = Stopwatch.GetTimestamp();
        var pass = _brainPass++;
        var divider = Config.IdleThinkDivider;
        var slowDivider = Stretch(divider, ActivityPercent, Config.IdleThinkDividerMax);
        _brainWatch.Enter("start");
        try
        {
            foreach (var bot in _bots.Values)
            {
                if (!bot.IsOnline || bot.IsLeaving || bot.IsWaitingForMap(DateTime.UtcNow))
                    continue;
                // A bot in a fight keeps its normal pace however busy the server is, it would die otherwise
                if (!ThinksThisPass(bot.NearPlayer, pass, bot.CharacterId, bot.Brain.Target != null ? divider : slowDivider))
                    continue;

                var thinkStarted = Stopwatch.GetTimestamp();
                string activity = null;
                try
                {
                    activity = bot.Brain.Activity;
                    _brainWatch.At($"{bot.Name} ({activity})");
                    bot.Brain.Update();
                }
                catch (Exception e)
                {
                    Logger.Error(e, $"Bot {bot.Name} failed to think, stopping its fight");
                    bot.Brain.Reset();
                    bot.Mover.StopChase();
                }

                // One slow bot holds up all the others, so it is named with the step that took the time
                _brainWatch.EndStep();
                var thinkTime = Stopwatch.GetElapsedTime(thinkStarted);
                if (thinkTime >= s_slowThink)
                    Logger.Warn($"Bot {bot.Name} took {thinkTime.TotalSeconds:F1} s to think ({activity}), most of it for {_brainWatch.SlowestStep ?? "nothing in particular"}");
            }
        }
        finally
        {
            _brainWatch.Leave();
        }

        BrainTimes.AddSince(started);
        BrainTickMs = Smooth(BrainTickMs, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    /// <summary>
    /// The server drops connections that stop pinging and characters that stop sending packets.
    /// A bot does neither, so its timers are refreshed here.
    /// </summary>
    private void KeepAlive(DateTime now)
    {
        foreach (var bot in _bots.Values)
        {
            var connection = bot.Connection;
            if (connection == null || bot.IsLeaving)
                continue;

            connection.LastPing = now;
            var character = connection.ActiveChar;
            if (character != null)
            {
                character.LastPacketActivityTime = now;
            }
            else if (connection.State == GameState.World)
            {
                // The server removed the character on its own, tidy up what is left of the connection
                Logger.Warn($"Bot {bot.Name} lost its character, closing its connection");
                Disconnect(bot);
            }
        }
    }

    private void OnSessionClosed(Bot bot)
    {
        if (bot.IsLeaving || bot.Connection == null)
            return;

        // Not on the caller's thread: this can be the server's main tick thread, which must never wait for the
        // manager's lock while a bot is being created or logged in
        Logger.Info($"The server closed the connection of bot {bot.Name}");
        Task.Run(() => Disconnect(bot));
    }

    /// <summary>
    /// The bot version of a client leaving the world and then dropping its socket
    /// </summary>
    private void Disconnect(Bot bot)
    {
        lock (_opLock)
        {
            var connection = bot.Connection;
            if (connection == null || bot.IsLeaving)
                return;

            bot.IsLeaving = true;
            bot.Mover.Reset();
            bot.Brain.Reset();
            bot.Social.Reset();
            try
            {
                var character = connection.ActiveChar;
                if (character != null)
                {
                    EnterWorldManager.Instance.LeaveWorldTask(connection, LeaveWorldTargetType.QuitGame, character);
                    // Saved and removed from the world above. Cleared so OnDisconnect does not do both a second time.
                    connection.ActiveChar = null;
                    character.Connection = null;
                }

                connection.OnDisconnect();
                GameConnectionTable.Instance.RemoveConnection(connection.Id);
                Logger.Info($"Bot {bot} left the world");
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Bot {bot} failed to leave cleanly");
            }
            finally
            {
                bot.ClearConnection();
                bot.IsLeaving = false;
            }
        }
    }

    private static void WriteVisualOptions(PacketStream stream)
    {
        // See CharacterVisualOptions.Read: a flag byte, then one value per set bit
        stream.Write((byte)0x1F);
        stream.Write(new byte[6]); // stp
        stream.Write(true); // helmet
        stream.Write(true); // back_holdable
        stream.Write(true); // cosplay
        stream.Write(true); // cosplay_backpack
    }

    private void EnsureRosterLoaded()
    {
        if (_rosterLoaded)
            return;

        lock (_opLock)
        {
            if (_rosterLoaded)
                return;

            using var connection = MySQL.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, name, account_id, race FROM characters WHERE account_id >= @base AND deleted = 0";
            command.Parameters.AddWithValue("@base", Config.AccountIdBase);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var bot = new Bot(reader.GetString("name"), reader.GetUInt32("id"), reader.GetUInt32("account_id"))
                {
                    Race = (Race)reader.GetByte("race")
                };
                _bots[bot.Name] = bot;
            }

            _rosterLoaded = true;
            Logger.Info($"Loaded {_bots.Count} bots");
        }
    }

    /// <summary>
    /// One above the highest bot account id in use, counting deleted characters so their accounts are not reused
    /// </summary>
    private uint GetNextAccountId()
    {
        var highest = Config.AccountIdBase - 1;
        foreach (var bot in _bots.Values)
            highest = Math.Max(highest, bot.AccountId);

        using var connection = MySQL.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(account_id) FROM characters WHERE account_id >= @base";
        command.Parameters.AddWithValue("@base", Config.AccountIdBase);
        var result = command.ExecuteScalar();
        if (result != null && result != DBNull.Value)
            highest = Math.Max(highest, Convert.ToUInt32(result));

        return highest + 1;
    }

    private static void ResetAccountAccessLevel(uint accountId)
    {
        using var connection = MySQL.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE accounts SET access_level = 0 WHERE account_id = @id AND access_level <> 0";
        command.Parameters.AddWithValue("@id", accountId);
        command.ExecuteNonQuery();
    }
}
