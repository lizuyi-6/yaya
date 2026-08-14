using DentalStability.Protocol;
using Xunit;

namespace DentalStability.Protocol.Tests;

public class Crc32Tests
{
    [Fact]
    public void KnownVector_MatchesIeee8023()
    {
        // Standard check value for CRC-32/ISO-HDLC.
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8.ToArray()));
    }

    [Fact]
    public void EmptyData_ReturnsZero()
    {
        Assert.Equal(0u, Crc32.Compute(Array.Empty<byte>()));
    }

    [Fact]
    public void SingleBitFlip_ChangesCrc()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var a = Crc32.Compute(data);
        data[2] ^= 0x01;
        Assert.NotEqual(a, Crc32.Compute(data));
    }
}
