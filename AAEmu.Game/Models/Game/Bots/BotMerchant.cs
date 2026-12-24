using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.Core.Packets.C2G;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Faction;
using AAEmu.Game.Models.Game.Items;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.StaticValues;

namespace AAEmu.Game.Models.Game.Bots;

/// <summary>
/// Buying from a merchant with the packet a client sends for it
/// </summary>
public static class BotMerchant
{
    /// <summary>How close a bot stands to a merchant to buy, in meters. The game allows 3.</summary>
    public const float Reach = 2.5f;

    /// <summary>
    /// Buys one kind of item. The caller looks at the bot's purse or bag to see whether the game agreed.
    /// </summary>
    public static void Buy(Bot bot, Npc merchant, uint itemId, byte grade, int count, ShopCurrencyType currency = ShopCurrencyType.Money)
    {
        var merchantObjId = merchant.ObjId;

        // Field order of CSBuyItemsPacket, with one item to buy and nothing from the buy back list
        bot.Send<CSBuyItemsPacket>(stream =>
        {
            stream.WriteBc(merchantObjId);
            stream.WriteBc(0);
            stream.Write(0u);
            stream.Write((byte)1);
            stream.Write((byte)0);
            stream.Write(itemId);
            stream.Write(grade);
            stream.Write(count);
            stream.Write((byte)currency);
            stream.Write(false); // pays with AA points
        });
    }

    /// <summary>
    /// Whether an NPC of a faction deals with a character, which it does unless the two factions are at war
    /// </summary>
    public static bool DealsWith(Character character, uint factionId)
    {
        if (factionId == 0 || character.Faction == null)
            return true;

        var faction = FactionManager.Instance.GetFaction((FactionsEnum)factionId);
        return faction == null || character.Faction.GetRelationState(faction) != RelationState.Hostile;
    }
}
