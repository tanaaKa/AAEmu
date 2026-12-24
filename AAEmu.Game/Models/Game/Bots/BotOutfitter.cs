using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.Items.Actions;
using AAEmu.Game.Models.Game.Items.Templates;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.Quests.Templates;
using AAEmu.Game.Models.Game.Skills;

using NLog;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Looks after what a bot carries: puts on better armor and weapons it picked up, and throws out the cheapest
/// things when the bag is nearly full. A full bag would stop loot and quest rewards.
/// Both go through the packets a client sends for dragging and destroying an item.
/// </summary>
public class BotOutfitter(Bot bot)
{
    private static Logger Logger { get; } = LogManager.GetCurrentClassLogger();

    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(15);

    /// <summary>Most items thrown out in one go, so a mistake in the rules cannot empty a bag at once</summary>
    private const int MaxDestroyedPerPass = 10;

    /// <summary>At most this many item stacks are sold to a merchant in one go</summary>
    private const int MaxSoldPerPass = 15;

    private DateTime _nextCheck;

    private static BotsConfig Config => AppConfiguration.Instance.Bots;

    /// <summary>Items put on by all bots since the server started, for the status line</summary>
    public static int Equipped => s_equipped;

    /// <summary>Item stacks thrown out by all bots since the server started, for the status line</summary>
    public static int Destroyed => s_destroyed;

    private static int s_equipped;
    private static int s_gearSeen;
    private static int s_gearWrongKind;
    private static int s_gearNotBetter;
    private static int s_gearSwapRefused;

    /// <summary>For the bot info: why gear in the bag was or was not put on</summary>
    public static string GearDiagnostics =>
        $"gear found in bags {s_gearSeen} times, {s_gearWrongKind} of another kind than what is worn, {s_gearNotBetter} no better, {s_gearSwapRefused} swaps refused, "
        + $"{s_repaired} worn items mended ({s_repairedBroken} of them were broken), {s_armed} weapons put into an empty hand, {s_unarmed} times a bot had no weapon to take";

    private static int s_repaired;
    private static int s_repairedBroken;
    private static int s_armed;
    private static int s_unarmed;
    private static int s_destroyed;
    private static int s_sold;

    /// <summary>Item stacks bots sold to merchants since the server started, for the status line</summary>
    public static int Sold => s_sold;

    /// <summary>
    /// The equipment slot an armor piece goes in
    /// </summary>
    /// <param name="slotTypeId">Slot type of the armor's template</param>
    /// <returns>Null for anything that is not one of the eight plain armor slots</returns>
    public static EquipmentItemSlot? ArmorSlot(uint slotTypeId)
    {
        return (EquipmentItemSlotType)slotTypeId switch
        {
            EquipmentItemSlotType.Head => EquipmentItemSlot.Head,
            EquipmentItemSlotType.Chest => EquipmentItemSlot.Chest,
            EquipmentItemSlotType.Waist => EquipmentItemSlot.Waist,
            EquipmentItemSlotType.Legs => EquipmentItemSlot.Legs,
            EquipmentItemSlotType.Hands => EquipmentItemSlot.Hands,
            EquipmentItemSlotType.Feet => EquipmentItemSlot.Feet,
            EquipmentItemSlotType.Arms => EquipmentItemSlot.Arms,
            EquipmentItemSlotType.Back => EquipmentItemSlot.Back,
            _ => null
        };
    }

    /// <summary>
    /// True when an item of the same kind is better than the one worn: higher item level, or the same level in a higher grade
    /// </summary>
    public static bool IsUpgrade(int level, byte grade, int wornLevel, byte wornGrade)
    {
        return level > wornLevel || (level == wornLevel && grade > wornGrade);
    }

    // The armor types as the item data numbers them
    public const uint Cloth = 1;
    public const uint Leather = 2;
    public const uint Plate = 3;

    /// <summary>A piece of the right armor type is worn in place of one of another type that is up to this many levels higher</summary>
    public const int ArmorTypeWorth = 10;

    /// <summary>
    /// The armor type that suits a main skill tree. Every character starts in cloth, whatever its tree.
    /// </summary>
    public static uint ArmorTypeOf(AbilityType tree)
    {
        return tree switch
        {
            AbilityType.Fight or AbilityType.Adamant => Plate,
            AbilityType.Wild or AbilityType.Vocation => Leather,
            _ => Cloth
        };
    }

    /// <summary>
    /// Whether an armor piece is better than the one worn. The right type comes first, then level and grade.
    /// </summary>
    /// <param name="wantedType">The armor type that suits the character</param>
    /// <param name="type">Armor type of the piece</param>
    /// <param name="wornType">Armor type of what is worn in its slot</param>
    public static bool IsBetterArmor(uint wantedType, uint type, int level, byte grade, uint wornType, int wornLevel, byte wornGrade)
    {
        if (type == wornType)
            return IsUpgrade(level, grade, wornLevel, wornGrade);
        return type == wantedType && level >= wornLevel - ArmorTypeWorth;
    }

    /// <summary>
    /// Whether a character is better off with an armor piece than with what it wears in that slot, where nothing is worse than anything
    /// </summary>
    public static bool IsBetterArmor(Character character, ArmorTemplate armor, byte grade, Item worn)
    {
        if (worn == null)
            return true;
        return worn.Template is ArmorTemplate { WearableTemplate: not null } wornArmor
            && IsBetterArmor(WantedArmorType(character), armor.WearableTemplate.TypeId, armor.Level, grade, wornArmor.WearableTemplate.TypeId, wornArmor.Level, worn.Grade);
    }

    /// <summary>
    /// The armor type a character looks for, 0 when it wears nothing to go by
    /// </summary>
    public static uint WantedArmorType(Character character)
    {
        return AppConfiguration.Instance.Bots.ArmorByClass ? ArmorTypeOf(character.Ability1) : ChestArmorType(character);
    }

    /// <summary>The type of the armor on a character's chest, 0 for none</summary>
    public static uint ChestArmorType(Character character)
    {
        var chest = character.Inventory?.Equipment?.GetItemBySlot((int)EquipmentItemSlot.Chest);
        return (chest?.Template as ArmorTemplate)?.WearableTemplate?.TypeId ?? 0;
    }

    /// <summary>
    /// Which stacks to throw out to get a bag back to the wanted free space: the cheapest first
    /// </summary>
    /// <param name="stacks">The stacks that may be thrown out, with what a merchant would pay for each</param>
    /// <param name="freeSlots">Free bag slots now</param>
    /// <param name="wantedFreeSlots">Free bag slots to get to</param>
    /// <param name="maxStacks">Most stacks to pick</param>
    public static List<ulong> PickJunk(IEnumerable<(ulong ItemId, long Value)> stacks, int freeSlots, int wantedFreeSlots, int maxStacks)
    {
        var needed = Math.Min(wantedFreeSlots - freeSlots, maxStacks);
        if (needed <= 0)
            return [];

        return stacks.OrderBy(stack => stack.Value).ThenBy(stack => stack.ItemId).Take(needed).Select(stack => stack.ItemId).ToList();
    }

    /// <summary>
    /// Whether an item is worth having for a character. It is armor of the type that suits it or the kind of weapon it holds,
    /// it may wear it, and it is better than what is in that slot.
    /// </summary>
    public static bool WantsGear(Character character, ItemTemplate template, byte grade)
    {
        if (character == null || template == null || template.LevelRequirement > character.Level)
            return false;
        if (template.CharGender != 0 && template.CharGender != (byte)character.Gender)
            return false;

        var equipment = character.Inventory.Equipment;
        Item worn;
        if (template is ArmorTemplate { WearableTemplate: not null } armor)
        {
            var slot = ArmorSlot(armor.WearableTemplate.SlotTypeId);
            if (slot == null)
                return false;

            worn = equipment.GetItemBySlot((int)slot.Value);
            if (worn != null)
                return IsBetterArmor(character, armor, grade, worn);

            // An empty slot takes the type that suits the character or that of its shirt, and any cloak
            var type = armor.WearableTemplate.TypeId;
            return slot == EquipmentItemSlot.Back || type == WantedArmorType(character) || type == ChestArmorType(character);
        }
        else if (template is WeaponTemplate { HoldableTemplate: not null } weapon)
        {
            worn = HeldLike(character, weapon, grade, out _);
            if (worn == null)
                return false;
        }
        else
        {
            return false;
        }

        return IsUpgrade(template.Level, grade, worn.Template?.Level ?? 0, worn.Grade);
    }

    private static readonly EquipmentItemSlot[] s_heldSlots = [EquipmentItemSlot.Mainhand, EquipmentItemSlot.Offhand, EquipmentItemSlot.Ranged];

    /// <summary>
    /// What a character holds of the same kind as a weapon, in either hand or on its back. The first one the weapon is better than.
    /// </summary>
    /// <returns>Null when it holds nothing of that kind</returns>
    public static Item HeldLike(Character character, WeaponTemplate weapon, byte grade, out EquipmentItemSlot slot)
    {
        Item held = null;
        slot = EquipmentItemSlot.Mainhand;
        foreach (var place in s_heldSlots)
        {
            var worn = character.Inventory.Equipment.GetItemBySlot((int)place);
            if (worn?.Template is not WeaponTemplate { HoldableTemplate: not null } wornWeapon || wornWeapon.HoldableTemplate.Id != weapon.HoldableTemplate.Id)
                continue;

            var isBetter = IsUpgrade(weapon.Level, grade, wornWeapon.Level, worn.Grade);
            if (held != null && !isBetter)
                continue;
            held = worn;
            slot = place;
            if (isBetter)
                break;
        }

        return held;
    }

    /// <summary>
    /// Whether the bag already holds a piece for the same slot that is at least as good and only waits to be put on
    /// </summary>
    public static bool HasAsGood(Character character, ItemTemplate template, byte grade)
    {
        foreach (var item in character.Inventory.Bag.Items.ToList())
        {
            if (item?.Template != null && SharesSlot(item.Template, template)
                && !IsUpgrade(template.Level, grade, item.Template.Level, item.Grade) && WantsGear(character, item.Template, item.Grade))
                return true;
        }

        return false;
    }

    private static bool SharesSlot(ItemTemplate one, ItemTemplate other)
    {
        if (one is ArmorTemplate { WearableTemplate: not null } armor && other is ArmorTemplate { WearableTemplate: not null } otherArmor)
            return armor.WearableTemplate.SlotTypeId == otherArmor.WearableTemplate.SlotTypeId;

        return one is WeaponTemplate && other is WeaponTemplate;
    }

    /// <summary>
    /// Checks the bag every now and then. Called while the bot is not fighting.
    /// </summary>
    public void Update(Character character, DateTime now)
    {
        if (now < _nextCheck)
            return;
        _nextCheck = now + s_interval;

        try
        {
            if (Config.RepairGear)
                MendGear(character);
            if (Config.ManageGear && !ArmEmptyHand(character))
                EquipUpgrades(character);
            if (Config.SellToMerchants)
                SellJunk(character);
            if (Config.CleanBags)
                CleanBag(character);
        }
        catch (Exception e)
        {
            Logger.Warn(e, $"Bot {bot.Name} could not sort out its bag");
        }
    }

    /// <summary>
    /// Brings worn gear that is nearly or fully worn out back to full durability, as a blacksmith would
    /// </summary>
    private static void MendGear(Character character)
    {
        var tasks = new List<ItemTask>();
        foreach (var item in character.Inventory.Equipment.Items.ToList())
        {
            if (item is not EquipItem { MaxDurability: > 0 } gear || gear.Durability * 100 >= gear.MaxDurability * Config.RepairGearBelowPercent)
                continue;

            var wasBroken = !gear.IsNotDestroyed;
            var cost = gear.RepairCost;
            if (cost > 0 && character.Money >= cost)
                character.SubtractMoney(SlotType.Inventory, cost);

            gear.Durability = gear.MaxDurability;
            gear.IsDirty = true;
            tasks.Add(new ItemUpdate(gear));
            Interlocked.Increment(ref s_repaired);
            if (!wasBroken)
                continue;

            // A broken item gave nothing, and players near the bot saw it as not worn
            Interlocked.Increment(ref s_repairedBroken);
            character.UpdateGearBonuses(gear, null);
            character.BroadcastPacket(new SCUnitEquipmentsChangedPacket(character.ObjId, (byte)gear.Slot, gear), false);
        }

        if (tasks.Count > 0)
            character.SendPacket(new SCItemTaskSuccessPacket(ItemTaskType.Repair, tasks, []));
    }

    /// <summary>
    /// Puts the best weapon from the bag into an empty main hand. Upgrades only ever replace a weapon of the same
    /// kind, so a bot that lost its weapon would otherwise fight with its fists for good.
    /// </summary>
    /// <returns>True when a weapon was put on</returns>
    private bool ArmEmptyHand(Character character)
    {
        var inventory = character.Inventory;
        if (inventory.Equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand) != null)
            return false;

        var weapon = inventory.Bag.Items
            .Where(item => item.Template is WeaponTemplate { HoldableTemplate: not null } template
                && template.LevelRequirement <= character.Level
                && !BotFishingRules.IsRod(item.TemplateId, Config.FishingRodItemId)
                && Items.Containers.EquipmentContainer
                    .GetAllowedGearSlots((EquipmentItemSlotType)template.HoldableTemplate.SlotTypeId).Contains(EquipmentItemSlot.Mainhand))
            .OrderByDescending(item => item.Template.Level)
            .ThenByDescending(item => item.Grade)
            .FirstOrDefault();
        if (weapon == null)
        {
            Interlocked.Increment(ref s_unarmed);
            return false;
        }

        var itemId = weapon.Id;
        var fromSlot = (byte)weapon.Slot;
        bot.Send<CSSwapItemsPacket>(stream =>
        {
            stream.Write(itemId);
            stream.Write(0UL);
            stream.Write((byte)SlotType.Inventory);
            stream.Write(fromSlot);
            stream.Write((byte)SlotType.Equipment);
            stream.Write((byte)EquipmentItemSlot.Mainhand);
        });

        if (inventory.Equipment.GetItemBySlot((int)EquipmentItemSlot.Mainhand)?.Id != itemId)
        {
            Interlocked.Increment(ref s_gearSwapRefused);
            return false;
        }

        Interlocked.Increment(ref s_armed);
        Logger.Info($"Bot {bot.Name} had nothing in its main hand and took {weapon.Template.Name} ({weapon.TemplateId}) from its bag");
        return true;
    }

    private void EquipUpgrades(Character character)
    {
        var inventory = character.Inventory;
        foreach (var item in inventory.Bag.Items.ToList())
        {
            var template = item.Template;
            if (template == null || template.LevelRequirement > character.Level)
                continue;

            EquipmentItemSlot? slot = null;
            var worn = (Item)null;

            if (template is ArmorTemplate or WeaponTemplate)
                Interlocked.Increment(ref s_gearSeen);

            if (template is ArmorTemplate armor && armor.WearableTemplate != null)
            {
                slot = ArmorSlot(armor.WearableTemplate.SlotTypeId);
                if (slot == null)
                {
                    Interlocked.Increment(ref s_gearWrongKind);
                    continue;
                }

                worn = inventory.Equipment.GetItemBySlot((int)slot.Value);
                if (!IsBetterArmor(character, armor, item.Grade, worn))
                {
                    var isSameType = worn.Template is ArmorTemplate wornArmor && wornArmor.WearableTemplate?.TypeId == armor.WearableTemplate.TypeId;
                    Interlocked.Increment(ref isSameType ? ref s_gearNotBetter : ref s_gearWrongKind);
                    continue;
                }
            }
            else if (template is WeaponTemplate weapon && weapon.HoldableTemplate != null)
            {
                // Only the same kind of weapon as the one in hand, so skills and attack range stay what they were
                worn = HeldLike(character, weapon, item.Grade, out var heldIn);
                if (worn == null)
                {
                    Interlocked.Increment(ref s_gearWrongKind);
                    continue;
                }
                if (!IsUpgrade(template.Level, item.Grade, worn.Template.Level, worn.Grade))
                {
                    Interlocked.Increment(ref s_gearNotBetter);
                    continue;
                }

                slot = heldIn;
            }

            if (slot == null)
                continue;

            var itemId = item.Id;
            var wornId = worn?.Id ?? 0;
            var fromSlot = (byte)item.Slot;
            var toSlot = (byte)slot.Value;
            bot.Send<CSSwapItemsPacket>(stream =>
            {
                stream.Write(itemId);
                stream.Write(wornId);
                stream.Write((byte)SlotType.Inventory);
                stream.Write(fromSlot);
                stream.Write((byte)SlotType.Equipment);
                stream.Write(toSlot);
            });

            if (inventory.Equipment.GetItemBySlot(toSlot)?.Id == itemId)
            {
                Interlocked.Increment(ref s_equipped);
                Logger.Info($"Bot {bot.Name} put on {template.Name} ({template.Id}) in slot {slot.Value}");
            }
            else
            {
                Interlocked.Increment(ref s_gearSwapRefused);
            }

            // The bag changed under the loop, the rest waits for the next check
            return;
        }
    }

    /// <summary>
    /// Whether a bot may part with an item. A merchant would take it, no quest needs it, and it is neither its mount
    /// nor something it eats or drinks.
    /// </summary>
    public static bool IsJunk(ItemTemplate template, bool questItem)
    {
        // Things a merchant will not buy are quest items, keys and the like
        if (template == null || !template.Sellable || template.LootQuestId != 0 || questItem)
            return false;

        return template is not SummonMateTemplate && !BotGliderRules.IsGlider(template) && !BotConsumables.IsConsumable(template)
            && !BotPointShopper.IsKept(template);
    }

    private static List<(ulong ItemId, long Value)> JunkIn(Character character, List<Item> items)
    {
        var questItems = QuestItems(character);
        var reserved = BotCrafter.ReservedBy(character);
        var candidates = new List<(ulong ItemId, long Value)>();
        foreach (var item in items)
        {
            if (reserved != null && reserved.Contains(item.TemplateId))
                continue;
            if (IsJunk(item.Template, questItems.Contains(item.TemplateId)))
                candidates.Add((item.Id, (long)item.Template.Refund * item.Count));
        }

        return candidates;
    }

    /// <summary>
    /// With a merchant in sight and the bag filling up, the cheapest things go to the merchant for money
    /// instead of being thrown out later. A player would walk up to the merchant; the server does not ask for that.
    /// </summary>
    /// <returns>How many stacks were sold, -1 when no merchant is near</returns>
    private int SellJunk(Character character, bool all = false)
    {
        var bag = character.Inventory.Bag;
        var free = bag.FreeSlotCount;
        var wanted = all ? free + MaxSoldPerPass : Config.BagMinFreeSlots * 3;
        if (!all && free >= Config.BagMinFreeSlots * 2)
            return 0;

        Npc merchant = null;
        foreach (var npc in WorldManager.GetAround<Npc>(character, Config.MerchantRadius))
        {
            if (npc.Template is { Merchant: true } && !npc.IsDead && !character.CanAttack(npc))
            {
                merchant = npc;
                break;
            }
        }

        if (merchant == null)
            return -1;

        var items = bag.Items.ToList();
        var junk = PickJunk(JunkIn(character, items), free, wanted, MaxSoldPerPass);
        if (junk.Count == 0)
            return 0;

        var sold = junk.Select(itemId => items.First(i => i.Id == itemId)).ToList();
        var before = character.Money;
        var merchantObjId = merchant.ObjId;
        // Field order of CSSellItemsPacket
        bot.Send<CSSellItemsPacket>(stream =>
        {
            stream.WriteBc(merchantObjId);
            stream.WriteBc(0);
            stream.Write((byte)sold.Count);
            foreach (var item in sold)
            {
                stream.Write((byte)SlotType.Inventory);
                stream.Write((byte)item.Slot);
                stream.Write(item.Id);
                stream.Write(0u);
            }
        });

        Interlocked.Add(ref s_sold, sold.Count);
        Logger.Info($"Bot {bot.Name} sold {sold.Count} item stacks to merchant {merchant.TemplateId} for {character.Money - before} copper");
        return sold.Count;
    }

    /// <summary>
    /// Sells junk to a merchant nearby because the party leader said so, whatever room is left in the bag
    /// </summary>
    /// <returns>What the bot answers</returns>
    public string SellNow(Character character)
    {
        var before = character.Money;
        var sold = SellJunk(character, true);
        return sold switch
        {
            < 0 => "There is no merchant near me",
            0 => "I have nothing to sell",
            _ => $"Sold {sold} stacks for {BotOrderRules.FormatMoney(character.Money - before)}"
        };
    }

    /// <summary>
    /// Puts on the item in the bag that the party leader named, better than what is worn or not
    /// </summary>
    /// <returns>What the bot answers</returns>
    public string EquipNamed(Character character, string name, Func<Item, string> nameOf)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Equip what? Name an item from my bags";

        var inventory = character.Inventory;
        var items = inventory.Bag.Items.ToList();
        var index = BotOrderRules.FindByName(items.Select(nameOf).ToList(), name);
        if (index < 0)
            return $"I have nothing called {name.Trim()}";

        var item = items[index];
        var template = item.Template;
        EquipmentItemSlot? slot = template switch
        {
            ArmorTemplate { WearableTemplate: not null } armor => ArmorSlot(armor.WearableTemplate.SlotTypeId),
            WeaponTemplate { HoldableTemplate: not null } weapon => Items.Containers.EquipmentContainer
                .GetAllowedGearSlots((EquipmentItemSlotType)weapon.HoldableTemplate.SlotTypeId).Cast<EquipmentItemSlot?>().FirstOrDefault(),
            _ => null
        };
        if (slot == null)
            return "I cannot wear that";
        if (template.LevelRequirement > character.Level)
            return $"I need level {template.LevelRequirement} for that";

        var itemId = item.Id;
        var wornId = inventory.Equipment.GetItemBySlot((int)slot.Value)?.Id ?? 0;
        var fromSlot = (byte)item.Slot;
        var toSlot = (byte)slot.Value;
        bot.Send<CSSwapItemsPacket>(stream =>
        {
            stream.Write(itemId);
            stream.Write(wornId);
            stream.Write((byte)SlotType.Inventory);
            stream.Write(fromSlot);
            stream.Write((byte)SlotType.Equipment);
            stream.Write(toSlot);
        });

        if (inventory.Equipment.GetItemBySlot(toSlot)?.Id != itemId)
            return "The game would not let me put that on";

        Interlocked.Increment(ref s_equipped);
        return $"Wearing {nameOf(item)} now";
    }

    private void CleanBag(Character character)
    {
        var bag = character.Inventory.Bag;
        var free = bag.FreeSlotCount;
        if (free >= Config.BagMinFreeSlots)
            return;

        var items = bag.Items.ToList();
        var candidates = JunkIn(character, items);

        var junk = PickJunk(candidates, free, Config.BagMinFreeSlots * 2, MaxDestroyedPerPass);
        foreach (var itemId in junk)
        {
            var item = items.First(i => i.Id == itemId);
            var slot = (byte)item.Slot;
            var count = item.Count;
            bot.Send<CSDestroyItemPacket>(stream =>
            {
                stream.Write(itemId);
                stream.Write((byte)SlotType.Inventory);
                stream.Write(slot);
                stream.Write(count);
            });
            Interlocked.Increment(ref s_destroyed);
        }

        if (junk.Count > 0)
            Logger.Info($"Bot {bot.Name} threw out {junk.Count} item stacks, {bag.FreeSlotCount} bag slots free");
    }

    /// <summary>
    /// Items the character's quests ask for or handed out
    /// </summary>
    public static HashSet<uint> QuestItems(Character character)
    {
        var result = new HashSet<uint>();
        foreach (var quest in character.Quests.ActiveQuests.Values.ToList())
        {
            var template = QuestManager.Instance.GetTemplate(quest.TemplateId);
            if (template == null)
                continue;

            foreach (var component in template.Components.Values)
            {
                foreach (var act in component.ActTemplates)
                {
                    if (act is IQuestActGenericItem { ItemId: > 0 } itemAct)
                        result.Add(itemAct.ItemId);
                }
            }
        }

        return result;
    }
}
