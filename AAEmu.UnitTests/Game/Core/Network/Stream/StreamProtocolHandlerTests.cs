using AAEmu.Commons.Network.Core;
using AAEmu.Game.Core.Network.Connections;
using AAEmu.Game.Core.Network.Stream;

namespace AAEmu.UnitTests.Game.Core.Network.Stream;

public class StreamProtocolHandlerTests
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(5);

    private readonly StreamProtocolHandler _cut = new();
    private readonly Mock<ISession> _session = Mock.Of<ISession>();

    private Task Receive(StreamConnection connection, params byte[] data) =>
        Task.Run(() => _cut.OnReceive(connection, data, 0, data.Length)).WaitAsync(s_limit);

    [Test]
    public async Task OnReceive_SingleByte_WaitsForMoreData()
    {
        var connection = new StreamConnection(_session.Object);

        await Receive(connection, 0x0A);

        await Assert.That(connection.LastPacket.Count).IsEqualTo(1);
        _session.Close().WasCalled(Times.Never);
    }

    [Test]
    public async Task OnReceive_LengthSplitAcrossReads_ParsesPacket()
    {
        var connection = new StreamConnection(_session.Object);

        await Receive(connection, 0x02);
        await Receive(connection, 0x00, 0xFF, 0xFF);

        await Assert.That(connection.LastPacket).IsNull();
        _session.Close().WasCalled(Times.Never);
    }

    [Test]
    public async Task OnReceive_LengthTooShortForType_ClosesConnection()
    {
        var connection = new StreamConnection(_session.Object);

        await Receive(connection, 0x00, 0x00, 0x00, 0x00, 0x00);

        _session.Close().WasCalled(Times.Once);
    }
}
