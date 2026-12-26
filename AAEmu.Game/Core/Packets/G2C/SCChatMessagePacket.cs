using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.Chat;

namespace AAEmu.Game.Core.Packets.G2C;

#pragma warning disable IDE0052 // Remove unread private members

public class SCChatMessagePacket : GamePacket
{
    private readonly ChatType _type;
    private readonly Character _character;
    private readonly string _message;
    private readonly int _ability;
    private readonly byte _languageType;

    /// <summary>Kind of chat the message belongs to</summary>
    public ChatType Type => _type;

    /// <summary>Who said it, null for messages of the server</summary>
    public Character Sender => _character;

    /// <summary>The words as they were typed, without the mark game masters get</summary>
    public string Message => _message;

    public SCChatMessagePacket(ChatType type, string message) : base(SCOffsets.SCChatMessagePacket, 1)
    {
        _type = type;
        _message = message;
    }

    public SCChatMessagePacket(ChatType type, Character character, string message, int ability, byte languageType) :
        base(SCOffsets.SCChatMessagePacket, 1)
    {
        _type = type;
        _character = character;
        _message = message;
        _ability = ability;
        _languageType = languageType;
    }

    /// <summary>
    /// Marks what a game master says, the name itself stays untouched so whispering back still works
    /// </summary>
    private string WithGmTag(string message)
    {
        var tagLevel = AppConfiguration.Instance?.Account?.GmChatTagAccessLevel ?? 0;
        if (_character == null || tagLevel <= 0 || _character.AccessLevel < tagLevel || string.IsNullOrEmpty(message))
            return message;

        return "|cFFFF6A00[GM]|r " + message;
    }

    public override PacketStream Write(PacketStream stream)
    {
        stream.Write((short)_type);
        stream.Write((short)(_character?.Faction.Id ?? 0)); //chat
        stream.Write((uint)(_character?.Faction.Id ?? 0)); //chat, factionId?
        stream.WriteBc(_character?.ObjId ?? 0);
        stream.Write(_character?.Id ?? 0);
        stream.Write((byte)0); // TODO: remove this, use line under
        // stream.Write(_character != null ? _languageType : (byte) 0);
        stream.Write(_character != null ? (byte)_character.Race : (byte)0);
        stream.Write((uint)(_character?.Faction.Id ?? 0)); //type, factionId?
        if (_character?.Connection?.GetAttribute("gmFlag") != null)
            stream.Write(_character != null ? "GM " + _character.Name : "");
        else
            stream.Write(_character != null ? _character.Name : "");
        stream.Write(WithGmTag(_message));
        stream.Write(_character != null ? _ability : 0);
        stream.Write(0); //option
        return stream;
    }
}
