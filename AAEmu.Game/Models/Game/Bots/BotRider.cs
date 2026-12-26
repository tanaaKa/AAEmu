using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.DoodadObj.Static;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.Skills;
using AAEmu.Game.Models.Game.Skills.Static;
using AAEmu.Game.Models.Game.Units;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Has a bot ride on long trips: it calls its mount with the mount's item, gets on, and gets off and sends the
/// mount away when it arrives or a fight starts. The mover moves the mount instead of the bot while it rides.
/// A bot without a mount item is given the one its race starts with.
/// </summary>
public class BotRider(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    /// <summary>A riding bot gets off this close to where it is going, in meters</summary>
    private const float DismountDistance = 20f;

    /// <summary>How many different mount items of one kind the bots share out among themselves</summary>
    private const int MountChoicesPerKind = 6;

    private static readonly TimeSpan s_summonTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_retryAfterFailure = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_retryWithoutItem = TimeSpan.FromMinutes(30);

    /// <summary>How long a bot that left its mount at the shore has to get into the water before it may call it again</summary>
    private static readonly TimeSpan s_afterShore = TimeSpan.FromSeconds(20);

    /// <summary>What the first mount of each race is called in the item names</summary>
    private static readonly Dictionary<Race, string> s_raceMounts = new()
    {
        [Race.Nuian] = "horse",
        [Race.Elf] = "elk",
        [Race.Hariharan] = "leomorph",
        [Race.Ferre] = "snowlion"
    };

    private static readonly object s_lock = new();
    private static Dictionary<string, List<uint>> s_mountItems;
    private static int s_rides;
    private static int s_failures;

    private DateTime _nextTry;
    private DateTime _summonDeadline;
    private bool _summoning;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>For the bot list: rides started since the server started, and what mounts the game data offers</summary>
    public static string Diagnostics => s_mountItems == null
        ? $"{s_rides} rides"
        : $"{s_rides} rides, {s_failures} failed calls, mount items known: {string.Join(", ", s_mountItems.Select(entry => $"{entry.Key} {entry.Value.Count}"))}";

    /// <summary>Whether the bot is waiting for its mount to appear</summary>
    public bool IsCalling => _summoning;

    public void Reset()
    {
        _summoning = false;
        _nextTry = default;
    }

    /// <summary>
    /// The mount a character sits on, null when it is on foot
    /// </summary>
    public static Units.Mate MountOf(Character character)
    {
        if (!character.IsRiding)
            return null;

        return character.ParentWorld?.MateManager?.GetActiveMates(character.Id)?.FirstOrDefault();
    }

    /// <summary>
    /// Whether a trip is worth getting on a mount for
    /// </summary>
    public static bool ShouldMount(bool enabled, int level, int minLevel, float remaining, float minDistance)
    {
        return enabled && level >= minLevel && remaining >= minDistance;
    }

    /// <summary>
    /// Picks the item a bot's mount comes from out of the ones its race can have. The same bot always gets the same
    /// one, different bots get different colours.
    /// </summary>
    public static uint PickMountItem(IReadOnlyList<uint> candidates, string botName)
    {
        if (candidates == null || candidates.Count == 0)
            return 0;

        var hash = 17;
        foreach (var c in botName ?? "")
            hash = unchecked(hash * 31 + char.ToLowerInvariant(c));
        return candidates[(hash % candidates.Count + candidates.Count) % candidates.Count];
    }

    /// <summary>
    /// Called on every decision tick
    /// </summary>
    /// <param name="character">The bot's character</param>
    /// <param name="now">Current time</param>
    /// <param name="remaining">How far the bot still has to go, 0 when it is not travelling</param>
    /// <param name="mayRide">False when the bot is busy with something a rider cannot do: a fight, a duel, gathering, resting</param>
    public void Update(Character character, DateTime now, float remaining, bool mayRide)
    {
        try
        {
            var mates = character.ParentWorld?.MateManager?.GetActiveMates(character.Id);
            var mate = mates?.FirstOrDefault();

            if (character.IsRiding)
            {
                _summoning = false;
                if (!Config.Mounts || !mayRide || remaining < DismountDistance)
                    Dismount(character, mate);
                return;
            }

            // The companion that is about to appear is the pet's, not a mount
            if (bot.Brain.Pet.IsCalling)
                return;

            if (_summoning)
            {
                // It is listed a moment before it stands in the world
                if (mate is { IsVisible: true })
                {
                    // The mount is there: get on
                    _summoning = false;
                    bot.Mover.PauseUntil(default);
                    if (!mayRide)
                    {
                        character.Mates.DespawnMate(mate.TlId);
                        return;
                    }

                    var tlId = (ushort)mate.TlId;
                    // Field order of CSMountMatePacket
                    bot.Send<CSMountMatePacket>(stream =>
                    {
                        stream.Write(tlId);
                        stream.Write((byte)AttachPointKind.Driver);
                        stream.Write((byte)AttachUnitReason.MountMateLeft);
                    });

                    if (character.IsRiding)
                    {
                        Interlocked.Increment(ref s_rides);
                    }
                    else
                    {
                        Interlocked.Increment(ref s_failures);
                        character.Mates.DespawnMate(mate.TlId);
                        _nextTry = now + s_retryAfterFailure;
                    }
                }
                else if (now >= _summonDeadline)
                {
                    _summoning = false;
                    _nextTry = now + s_retryAfterFailure;
                    bot.Mover.PauseUntil(default);
                    if (Interlocked.Increment(ref s_failures) <= 10)
                        Logger.Warn($"Bot {bot.Name} called its mount and none came");
                }

                return;
            }

            if (bot.Brain.Pet.Owns(mate))
            {
                // Only one companion can be out, so the pet goes when the bot wants to ride
                if (mayRide && now >= _nextTry && character.SkillTask == null
                    && ShouldMount(Config.Mounts, character.Level, Config.MountMinLevel, remaining, Config.MountMinDistance))
                    bot.Brain.Pet.Dismiss(character);
                return;
            }

            if (mate != null)
            {
                // A mount standing around that the bot is not on: left over from an interrupted ride
                if (mate.IsDead || mate.Hp <= 0)
                    _nextTry = now + s_retryAfterFailure;
                character.Mates.DespawnMate(mate.TlId);
                return;
            }

            if (!mayRide || now < _nextTry || character.SkillTask != null)
                return;
            if (!ShouldMount(Config.Mounts, character.Level, Config.MountMinLevel, remaining, Config.MountMinDistance))
                return;

            Summon(character, now);
        }
        catch (Exception e)
        {
            _summoning = false;
            _nextTry = now + s_retryAfterFailure;
            bot.Mover.PauseUntil(default);
            Logger.Warn(e, $"Bot {bot.Name} had trouble with its mount");
        }
    }

    /// <summary>
    /// Gets the bot off its mount and sends the mount away
    /// </summary>
    public void Dismount(Character character, Units.Mate mate = null)
    {
        mate ??= character.ParentWorld?.MateManager?.GetActiveMates(character.Id)?.FirstOrDefault();
        if (mate == null)
        {
            GetOutOfTheSaddle(character);
            return;
        }

        if (character.IsRiding)
        {
            var tlId = (ushort)mate.TlId;
            // Field order of CSUnMountMatePacket
            bot.Send<CSUnMountMatePacket>(stream =>
            {
                stream.Write(tlId);
                stream.Write((byte)AttachPointKind.Driver);
                stream.Write((byte)AttachUnitReason.None);
            });
        }

        character.Mates.DespawnMate(mate.TlId);
        GetOutOfTheSaddle(character);
        bot.Mover.ClearPath();
    }

    /// <summary>
    /// Ends a ride the game did not end, because the mount was already gone. The bot would never take another step.
    /// </summary>
    private static void GetOutOfTheSaddle(Character character)
    {
        if (!character.IsRiding)
            return;

        character.Transform.Parent = null;
        character.IsRiding = false;
        character.AttachedPoint = AttachPointKind.None;
    }

    /// <summary>
    /// Leaves the mount behind where the water gets deep. The bot still stands on land then, and calling the mount
    /// again at once had it get on and off every second without ever starting to swim.
    /// </summary>
    public void LeaveAtShore(Character character)
    {
        _nextTry = DateTime.UtcNow + s_afterShore;
        Dismount(character);
    }

    private void Summon(Character character, DateTime now)
    {
        var item = FindMountItem(character) ?? GiveMountItem(character);
        if (item == null)
        {
            _nextTry = now + s_retryWithoutItem;
            return;
        }

        var skillTemplate = SkillManager.Instance.GetSkillTemplate(item.Template.UseSkillId);
        if (skillTemplate == null)
        {
            _nextTry = now + s_retryWithoutItem;
            return;
        }

        // Calling a mount takes a moment of standing still
        bot.Mover.PauseUntil(now + s_summonTimeout);
        var caster = new SkillItem { ObjId = character.ObjId, ItemId = item.Id };
        var skill = new Skill(skillTemplate, character);
        var result = skill.Use(character, caster, new SkillCastUnitTarget(character.ObjId),
            SkillObject.GetByType(SkillObjectType.None), true, out _);
        if (result != SkillResult.Success)
        {
            bot.Mover.PauseUntil(default);
            _nextTry = now + s_retryAfterFailure;
            if (Interlocked.Increment(ref s_failures) <= 10)
                Logger.Warn($"Bot {bot.Name} could not call its mount with item {item.TemplateId}, skill {skillTemplate.Id}: {result}");
            return;
        }

        _summoning = true;
        _summonDeadline = now + s_summonTimeout;
    }

    private static Item FindMountItem(Character character)
    {
        if (character.Inventory.Bag.Items.FirstOrDefault(item => item != null && BotSavings.IsSpecialMount(item.TemplateId)) is { } special)
            return special;

        var known = MountItems();
        foreach (var item in character.Inventory.Bag.Items)
        {
            if (item.Template is SummonMateTemplate { UseSkillId: > 0 } && known.Values.Any(ids => ids.Contains(item.TemplateId)))
                return item;
        }

        return null;
    }

    private Item GiveMountItem(Character character)
    {
        if (!Config.GiveMounts || character.Inventory.Bag.FreeSlotCount < 1)
            return null;

        var known = MountItems();
        var kind = s_raceMounts.GetValueOrDefault(character.Race, "horse");
        if (!known.TryGetValue(kind, out var candidates) || candidates.Count == 0)
            known.TryGetValue("horse", out candidates);

        var templateId = Config.MountItemId != 0 ? Config.MountItemId : PickMountItem(candidates, bot.Name);
        if (templateId == 0)
            return null;

        var item = ItemManager.Instance.Create(templateId, 1, 0);
        if (item == null || !character.Inventory.Bag.AddOrMoveExistingItem(ItemTaskType.Invalid, item))
            return null;

        Logger.Info($"Bot {bot.Name} got a mount: item {templateId} \"{LocalizationManager.Instance.Get("items", "name", templateId)}\"");
        return item;
    }

    /// <summary>
    /// Mount items by kind of mount, found once by their English names. The game data does not say which pet items
    /// can be ridden, the names of the four starting mounts do.
    /// </summary>
    private static Dictionary<string, List<uint>> MountItems()
    {
        if (s_mountItems != null)
            return s_mountItems;

        lock (s_lock)
        {
#pragma warning disable CA1508 // Another thread may have built it while this one waited for the lock
            if (s_mountItems != null)
                return s_mountItems;
#pragma warning restore CA1508

            var byKind = s_raceMounts.Values.Distinct().ToDictionary(kind => kind, _ => new List<(int Level, uint Id)>());
            foreach (var template in ItemManager.Instance.GetAllItems())
            {
                if (template is not SummonMateTemplate { UseSkillId: > 0 } mountTemplate || mountTemplate.NpcId == 0)
                    continue;

                // "Seahorse" is not a horse
                var name = LocalizationManager.Instance.Get("items", "name", template.Id, template.Name ?? "").ToLowerInvariant();
                if (name.Contains("sea", StringComparison.Ordinal))
                    continue;

                foreach (var (kind, items) in byKind)
                {
                    if (name.Contains(kind, StringComparison.Ordinal))
                        items.Add((template.Level, template.Id));
                }
            }

            // The plainest few of each kind: the ones with the lowest level are what new characters get,
            // the rest are rare or bought ones
            var found = byKind.ToDictionary(
                entry => entry.Key,
                entry => entry.Value.OrderBy(item => item.Level).ThenBy(item => item.Id).Take(MountChoicesPerKind).Select(item => item.Id).ToList());

            Logger.Info($"Bot mounts: {string.Join(", ", found.Select(entry => $"{entry.Value.Count} {entry.Key} items"))}");
            s_mountItems = found;
            return found;
        }
    }
}
