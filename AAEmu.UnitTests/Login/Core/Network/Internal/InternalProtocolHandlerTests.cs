using AAEmu.Commons.Network.Core;
using AAEmu.Login.Core.Controllers;
using AAEmu.Login.Core.Network.Connections;
using AAEmu.Login.Core.Network.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace AAEmu.UnitTests.Login.Core.Network.Internal;

public class InternalProtocolHandlerTests
{
    private static readonly TimeSpan s_limit = TimeSpan.FromSeconds(5);

    private readonly InternalProtocolHandler _cut;
    private readonly InternalConnection _connection;
    private readonly Mock<ISession> _session = Mock.Of<ISession>();

    public InternalProtocolHandlerTests()
    {
        _session.Ip.Returns(System.Net.IPAddress.Loopback);
        _connection = new InternalConnection(_session.Object);
        var table = new InternalConnectionTable();
        table.AddConnection(_connection);
        _cut = new InternalProtocolHandler([], Mock.Of<IGameController>().Object, table,
            NullLogger<InternalProtocolHandler>.Instance);
    }

    private Task Receive(params byte[] data) =>
        Task.Run(() => _cut.OnReceive(_session.Object, data, 0, data.Length)).WaitAsync(s_limit);

    [Test]
    public async Task OnReceive_SingleByte_WaitsForMoreData()
    {
        await Receive(0x0A);

        await Assert.That(_connection.LastPacket!.Count).IsEqualTo(1);
        _session.Close().WasCalled(Times.Never);
    }

    [Test]
    public async Task OnReceive_LengthTooShortForType_ClosesConnection()
    {
        await Receive(0x00, 0x00, 0x00);

        _session.Close().WasCalled(Times.Once);
    }
}
