using Uohd.Movement;
using Xunit;

public class MovementPolicyTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void PolicyUsesBitZero(bool enabled, byte flags)
    {
        Assert.Equal(flags, MovementPolicyWire.Encode(enabled));
        Assert.Equal(enabled, MovementPolicyWire.AllowsSubTileMovement(flags));
        Assert.Equal(enabled, MovementPolicyWire.AllowsSubTileMovement((byte)(flags | 0xFE)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PolicyChecksEveryEncodedStepAndFacing(bool enabled)
    {
        for (var step = 0; step < 256; step++)
        {
            for (var facing = 0; facing < 256; facing++)
            {
                var expected = facing < 16 &&
                    (enabled ? step >= 1 && step <= 22 : step == 22 && facing % 2 == 0);
                Assert.Equal(expected, MovementPolicyWire.AllowsStep(enabled, step, facing));
            }
        }
    }
}
