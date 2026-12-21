using System.Collections.Concurrent;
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
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.StaticValues;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Owns the server-side player bots: creates them, logs them in and out, and keeps their connections alive.
/// A bot is a normal character on its own account whose connection has no socket.
/// </summary>
public class BotManager : Singleton<BotManager>
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>First equipment slot of the body part items (face, hair, ...), there are <see cref="BodyItemCount"/> of them</summary>
    private const int FirstBodyItemSlot = 19;
    private const int BodyItemCount = 7;

    /// <summary>How far from the reference character a bot is placed, in meters</summary>
    private const float PlacementOffset = 1.5f;

    /// <summary>How often bots move. Clients send their own movement at about this rate.</summary>
    private const int MoveTickMilliseconds = 100;

    /// <summary>How often bots decide what to fight and which skill to use</summary>
    private const int BrainTickMilliseconds = 250;

    private readonly ConcurrentDictionary<string, Bot> _bots = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _opLock = new();
    private bool _initialized;
    private bool _rosterLoaded;
    private bool _autoLoginDone;
    private DateTime _firstTick;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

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
        bot = null;
        if (!CheckEnabled(out error))
            return false;

        if (appearanceSource == null)
        {
            error = "A character to copy the appearance from is required";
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

                var bodyItems = new uint[BodyItemCount];
                for (var i = 0; i < BodyItemCount; i++)
                    bodyItems[i] = appearanceSource.Inventory.Equipment.GetItemBySlot(FirstBodyItemSlot + i)?.TemplateId ?? 0;

                CharacterManager.Instance.Create(connection, name, appearanceSource.Race, appearanceSource.Gender, bodyItems,
                    CloneModelParams(appearanceSource.ModelParams), ability, AbilityType.None, AbilityType.None, 1);

                var character = connection.Characters.Values.FirstOrDefault();
                if (character == null)
                {
                    error = "Character creation failed, see the server log";
                    return false;
                }

                var position = appearanceSource.Transform.CloneAsSpawnPosition();
                position.X += PlacementOffset;
                character.Transform.ApplyWorldSpawnPosition(position);
                character.AccessLevel = 0;
                character.SaveDirectlyToDatabase();

                bot = new Bot(character.Name, character.Id, accountId);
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

                var entered =
                    bot.Send<CSSelectCharacterPacket>(s => s.Write(bot.CharacterId).Write(false).Write((byte)0))
                    && connection.ActiveChar != null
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

        // No client is driving this character, so the server moves it and shows it again to everyone nearby
        character.Hide();
        character.SetPosition(position.X + PlacementOffset, position.Y, position.Z, rotation.X, rotation.Y, rotation.Z);
        character.Show();
        return true;
    }

    /// <summary>
    /// Moves an online bot to a position in its current world instance, keeping the way it faces
    /// </summary>
    public bool Teleport(Bot bot, float x, float y, float z)
    {
        var character = bot.Character;
        if (character == null)
            return false;

        var rotation = character.Transform.World.Rotation;
        character.Hide();
        character.SetPosition(x, y, z, rotation.X, rotation.Y, rotation.Z);
        character.Show();
        return true;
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
        KeepAlive(now);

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
        if (!Config.AutoLogin)
            return;

        foreach (var bot in GetBots())
        {
            if (!Login(bot, out var error))
                Logger.Warn($"Automatic login of bot {bot.Name} failed: {error}");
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

        var seconds = (float)delta.TotalSeconds;
        foreach (var bot in _bots.Values)
        {
            if (!bot.IsOnline || bot.IsLeaving)
                continue;

            try
            {
                bot.Mover.Update(seconds);
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Bot {bot.Name} failed to move, stopping it");
                bot.Mover.Reset();
            }
        }
    }

    private void BrainTick(TimeSpan delta)
    {
        if (!Config.Enabled)
            return;

        foreach (var bot in _bots.Values)
        {
            if (!bot.IsOnline || bot.IsLeaving)
                continue;

            try
            {
                bot.Brain.Update();
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Bot {bot.Name} failed to think, stopping its fight");
                bot.Brain.Reset();
                bot.Mover.StopChase();
            }
        }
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

        Logger.Info($"The server closed the connection of bot {bot.Name}");
        Disconnect(bot);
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

    private static UnitCustomModelParams CloneModelParams(UnitCustomModelParams source)
    {
        var clone = new UnitCustomModelParams();
        clone.Read(new PacketStream(source.Write(new PacketStream()).GetBytes()));
        return clone;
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
            command.CommandText = "SELECT id, name, account_id FROM characters WHERE account_id >= @base AND deleted = 0";
            command.Parameters.AddWithValue("@base", Config.AccountIdBase);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var bot = new Bot(reader.GetString("name"), reader.GetUInt32("id"), reader.GetUInt32("account_id"));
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
