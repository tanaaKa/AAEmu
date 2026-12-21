using System.Net;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Models.Game.Bots;

namespace AAEmu.UnitTests.Game.Models.Game.Bots;

public class BotSessionTests
{
    [Test]
    public async Task SessionId_TwoSessions_AreDifferent()
    {
        var first = new BotSession();
        var second = new BotSession();

        await Assert.That(first.SessionId).IsNotEqualTo(second.SessionId);
    }

    [Test]
    public async Task SendPacket_NoSocket_DropsAndCountsPacket()
    {
        var session = new BotSession();
        byte[] seen = null;
        session.PacketSink = packet => seen = packet;

        session.SendPacket([1, 2, 3]);

        await Assert.That(session.PacketsDropped).IsEqualTo(1);
        await Assert.That(seen).IsNotNull();
        await Assert.That(seen.Length).IsEqualTo(3);
    }

    [Test]
    public async Task DropWithoutEncoding_SkipEncodingOnAndNoObserver_CountsThePacket()
    {
        var session = new BotSession { SkipEncoding = true };

        await Assert.That(session.DropWithoutEncoding()).IsTrue();
        await Assert.That(session.PacketsDropped).IsEqualTo(1);
    }

    [Test]
    public async Task DropWithoutEncoding_SkipEncodingOff_LeavesThePacketToBeEncoded()
    {
        var session = new BotSession();

        await Assert.That(session.DropWithoutEncoding()).IsFalse();
        await Assert.That(session.PacketsDropped).IsEqualTo(0);
    }

    [Test]
    public async Task DropWithoutEncoding_ObserverAttached_LeavesThePacketToBeEncoded()
    {
        var session = new BotSession { SkipEncoding = true, PacketSink = _ => { } };

        await Assert.That(session.DropWithoutEncoding()).IsFalse();
    }

    [Test]
    public async Task Attributes_AddTwiceThenClear_KeepsLastValueUntilCleared()
    {
        var session = new BotSession();

        session.AddAttribute("key", 1);
        session.AddAttribute("key", 2);
        await Assert.That(session.GetAttribute("key")).IsEqualTo(2);

        session.ClearAttribute("key");
        await Assert.That(session.GetAttribute("key")).IsNull();
    }

    [Test]
    public async Task Close_CalledTwice_RaisesClosedOnce()
    {
        var session = new BotSession();
        var closedCount = 0;
        session.Closed += _ => closedCount++;

        session.Close();
        session.Close();

        await Assert.That(closedCount).IsEqualTo(1);
        await Assert.That(session.IsClosed).IsTrue();
    }

    [Test]
    public async Task GameConnection_OverBotSession_ExposesSessionIdentity()
    {
        var session = new BotSession();
        var connection = new GameConnection(session);

        await Assert.That(connection.Id).IsEqualTo(session.SessionId);
        await Assert.That(connection.Ip).IsEqualTo(IPAddress.Loopback);
    }

    [Test]
    public async Task GameConnection_Shutdown_ClosesBotSession()
    {
        var session = new BotSession();
        var connection = new GameConnection(session);

        connection.Shutdown();

        await Assert.That(session.IsClosed).IsTrue();
    }
}
