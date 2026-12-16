using System.Buffers.Binary;

namespace KeelMatrix.JpegRotate.Tests;

public sealed class MetadataTests
{
    [Theory]
    [InlineData(JpegRotation.Clockwise90, 1)]
    [InlineData(JpegRotation.HalfTurn, 2)]
    [InlineData(JpegRotation.Clockwise270, 2)]
    public void RetainsIccChunksAndRotatesDensityWhileDiscardingMetadata(JpegRotation angle, int chunks)
    {
        var image = WithoutJfif(RotationTests.Fixture("420-baseline"));
        var profile = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "synthetic-srgb.icc"));
        var icc = chunks == 1
            ? Segment(0xe2, Icc(1, 1, profile))
            : Segment(0xe2, Icc(1, 2, profile[..257])).Concat(Segment(0xe2, Icc(2, 2, profile[257..]))).ToArray();
        var exif = Segment(0xe1, [.. "Exif\0\0"u8, .. Convert.FromHexString(
            "49492A0008000000010012010300010000000600000000000000")]);
        byte[] jfif = [.. "JFIF\0"u8, 1, 2, 1, 0xff, 0xfe, 0, 144, 1, 1, 12, 48, 96];
        var selected = BeforeScans(image, Segment(0xe0, jfif), exif,
            Segment(0xe1, "http://ns.adobe.com/xap/1.0/\0sample"u8),
            Segment(0xe1, "http://ns.adobe.com/xmp/extension/\0sample"u8),
            Segment(0xed, "iptc"u8), Segment(0xfe, "comment"u8), icc);

        var result = JpegRotator.Rotate(selected, angle);
        Assert.True(result.IccProfilePreserved);
        var bare = JpegRotator.Rotate(image, angle);
        var expectedJfif = bare.Data.AsSpan(0, 20).ToArray();
        expectedJfif[13] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(expectedJfif.AsSpan(14), angle == JpegRotation.HalfTurn ? (ushort)65_534 : (ushort)144);
        BinaryPrimitives.WriteUInt16BigEndian(expectedJfif.AsSpan(16), angle == JpegRotation.HalfTurn ? (ushort)144 : (ushort)65_534);
        Assert.Equal(expectedJfif.Concat(icc).Concat(bare.Data[20..]), result.Data);
    }

    [Fact]
    public void MarkerFreeAndAdobeYcbcrUseTheSameOutputColor()
    {
        var input = RotationTests.Fixture("422h-baseline");
        var markerFree = WithoutJfif(input);
        var withAdobe = BeforeScans(markerFree, Segment(0xee, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, 1]));
        var expected = RotationTests.Fixture("422h-baseline-90");
        Assert.Equal(expected, JpegRotator.Rotate(markerFree, JpegRotation.Clockwise90).Data);
        Assert.Equal(expected, JpegRotator.Rotate(withAdobe, JpegRotation.Clockwise90).Data);
    }

    internal static byte[] WithoutJfif(byte[] image) => [.. image[..2], .. image[20..]];

    internal static byte[] BeforeScans(byte[] image, params byte[][] segments) =>
        [.. image[..2], .. segments.SelectMany(segment => segment), .. image[2..]];

    internal static byte[] Segment(byte code, ReadOnlySpan<byte> payload)
    {
        var bytes = new byte[4 + payload.Length];
        bytes[0] = 0xff;
        bytes[1] = code;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), checked((ushort)(2 + payload.Length)));
        payload.CopyTo(bytes.AsSpan(4));
        return bytes;
    }

    internal static byte[] Icc(byte sequence, byte count, ReadOnlySpan<byte> data) =>
        [.. "ICC_PROFILE\0"u8, sequence, count, .. data];
}
