using Excalibur.Core.Hardware;

namespace Excalibur.Core.Tests;

public class EcStatusTests
{
    // Status bytes seen on the G870 (EcProbe statuswatch, 2026-12-22): 0x08 between Windows' transactions (CMD stays set
    // after its burst-disable command); 0x0A, 0x19, 0x18, 0x1A, 0x10, 0x11 inside one; 0x28/0x2A with an event pending.
    [Theory]
    [InlineData(0x00)]
    [InlineData(0x08)]
    public void Idle(byte status) => Assert.True(EmbeddedController.LooksIdle(status));

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x02)]
    [InlineData(0x0A)]
    [InlineData(0x10)] // burst, OBF = IBF = 0: looked idle before 2026-12-22
    [InlineData(0x18)] // burst after Windows' read command was taken, its address not yet sent
    [InlineData(0x19)]
    [InlineData(0x28)] // SCI_EVT: Windows is about to query the event
    public void Busy(byte status) => Assert.False(EmbeddedController.LooksIdle(status));
}
