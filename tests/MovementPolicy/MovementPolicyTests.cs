using Uohd.Movement;
using Xunit;

public class MovementPolicyTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    public void BackpedalAndFractionalMovementAreIndependent(bool enabled, byte flags)
    {
        Assert.Equal(flags, MovementPolicyWire.Encode(enabled));
        Assert.True(MovementPolicyWire.AllowsBackpedal(flags));
        Assert.False(MovementPolicyWire.AllowsBackpedal((byte)(flags & 1)));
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
