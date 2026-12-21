using AAEmu.Commons.Network;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Network.Game;
using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotTests
{
    /// <summary>
    /// Stands in for a client-to-server packet handler and records what it was given
    /// </summary>
    private sealed class RecordingPacket() : GamePacket(0x7F0, 1)
    {
        public static uint LastValue;
        public static bool LastFlag;
        public static GameConnection LastConnection;
        public static bool Executed;

        public override void Read(PacketStream stream)
        {
            LastValue = stream.ReadUInt32();
            LastFlag = stream.ReadBoolean();
            LastConnection = Connection;
        }

        public override void Execute()
        {
            Executed = true;
        }
    }

    private sealed class ThrowingPacket() : GamePacket(0x7F1, 1)
    {
        public override void Read(PacketStream stream)
        {
            throw new InvalidOperationException("handler failure");
        }
    }

    [Test]
    public async Task OpenConnection_NewBot_StartsInLobbyOnItsAccount()
    {
        var bot = new Bot("Tester", 10, 1_900_000_000);

        var connection = bot.OpenConnection();

        await Assert.That(connection.AccountId).IsEqualTo(1_900_000_000u);
        await Assert.That(connection.State).IsEqualTo(GameState.Lobby);
        await Assert.That(bot.Session).IsNotNull();
        await Assert.That(bot.IsOnline).IsFalse();
    }

    [Test]
    public async Task Send_WithBody_RunsHandlerOnBotConnection()
    {
        var bot = new Bot("Tester", 10, 1_900_000_000);
        var connection = bot.OpenConnection();

        var sent = bot.Send<RecordingPacket>(s => s.Write(1234u).Write(true));

        await Assert.That(sent).IsTrue();
        await Assert.That(RecordingPacket.LastValue).IsEqualTo(1234u);
        await Assert.That(RecordingPacket.LastFlag).IsTrue();
        await Assert.That(RecordingPacket.LastConnection).IsSameReferenceAs(connection);
        await Assert.That(RecordingPacket.Executed).IsTrue();
    }

    [Test]
    public async Task Send_HandlerThrows_ReturnsFalse()
    {
        var bot = new Bot("Tester", 10, 1_900_000_000);
        bot.OpenConnection();

        var sent = bot.Send<ThrowingPacket>();

        await Assert.That(sent).IsFalse();
    }

    [Test]
    public async Task Send_WithoutConnection_ReturnsFalse()
    {
        var bot = new Bot("Tester", 10, 1_900_000_000);

        var sent = bot.Send<RecordingPacket>(s => s.Write(1u).Write(false));

        await Assert.That(sent).IsFalse();
    }
}
