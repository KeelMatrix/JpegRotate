using static KeelMatrix.JpegRotate.Tests.MetadataTests;

namespace KeelMatrix.JpegRotate.Tests;

public sealed class AdmissionTests
{
    public static IEnumerable<object[]> Refusals()
    {
        var image = RotationTests.Fixture("420-baseline");
        var progressive = RotationTests.Fixture("420-progressive");
        var frame = Find(image, 0xc0);
        var quant = Find(image, 0xdb);
        var scan = Find(image, 0xda);
        yield return Case(image[1..], JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..2], 0xff, 0xd8, .. image[2..]], JpegRotationError.InvalidJpeg);
        yield return Case(image[..^2], JpegRotationError.InvalidJpeg);
        yield return Case([.. image, 0xff, 0xd9], JpegRotationError.InvalidJpeg);
        yield return Case([.. image, .. image], JpegRotationError.InvalidJpeg);
        yield return Case([.. image, 0], JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..frame], .. image[scan..]], JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..frame], .. image[frame..(frame + 19)], .. image[frame..]], JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..(scan + 16)], 0xff, 0xd9], JpegRotationError.InvalidJpeg);
        yield return Case(Changed(image, frame + 1, 0xc1), JpegRotationError.UnsupportedEncoding);
        yield return Case(Changed(image, frame + 1, 0xc3), JpegRotationError.UnsupportedEncoding);
        yield return Case(Changed(image, frame + 1, 0xc9), JpegRotationError.UnsupportedEncoding);
        yield return Case(Changed(image, frame + 4, 12), JpegRotationError.UnsupportedEncoding);
        yield return Case(Changed(image, frame + 11, 0x31), JpegRotationError.UnsupportedSampling);
        yield return Case(Changed(image, frame + 13, 1), JpegRotationError.UnsupportedSampling);
        yield return Case(Changed(image, frame + 8, 31), JpegRotationError.ImperfectTransform);
        yield return Case(Changed(image, quant + 3, 0), JpegRotationError.InvalidJpeg);
        yield return Case(Changed(image, quant + 5, 0), JpegRotationError.InvalidJpeg);
        yield return Case(Changed(image, quant + 4, 0x10), JpegRotationError.UnsupportedEncoding);
        yield return Case([.. image[..quant], .. image[quant..(quant + 69)], .. image[quant..]], JpegRotationError.InvalidJpeg);
        yield return Case(BeforeScans(image, Segment(0xc4, [0, 3, .. new byte[18]])), JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..^2], 0xff, 0xd3, .. image[^2..]], JpegRotationError.InvalidJpeg);
        yield return Case([.. image[..^2], 0xff, 0xda, 0, 8, 1, 1, 0, 0, 63, 0, .. image[^2..]], JpegRotationError.UnsupportedEncoding);
        yield return Case(BeforeScans(image, Segment(0xe0, "JFXX\0"u8)), JpegRotationError.UnsupportedMetadata);
        yield return Case(BeforeScans(image, image[2..20]), JpegRotationError.UnsupportedMetadata);
        yield return Case(Changed(image, 18, 1), JpegRotationError.UnsupportedMetadata);
        yield return Case(Changed(image, 19, 1), JpegRotationError.UnsupportedMetadata);
        yield return Case(BeforeScans(image, Segment(0xe1, "private"u8)), JpegRotationError.UnsupportedMetadata);
        yield return Case(BeforeScans(image, Segment(0xe2, "MPF\0"u8)), JpegRotationError.UnsupportedMetadata);
        foreach (var marker in Enumerable.Range(0xe3, 10).Append(0xef))
        {
            yield return Case(BeforeScans(image, Segment((byte)marker, "private"u8)), JpegRotationError.UnsupportedMetadata);
        }

        foreach (var signal in new byte[] { 0, 2, 3 })
        {
            yield return Case(BeforeScans(image, Adobe(signal)), JpegRotationError.AmbiguousColor);
        }

        yield return Case(BeforeScans(image, Adobe(1), Adobe(1)), JpegRotationError.AmbiguousColor);
        yield return Case(BeforeScans(image, Segment(0xee, "Adobe"u8)), JpegRotationError.UnsupportedMetadata);
        yield return Case(BeforeScans(image, Segment(0xe2, "ICC_PROFILE\0"u8)), JpegRotationError.InvalidIcc);
        foreach (var sequence in new (byte Number, byte Count)[] { (0, 1), (1, 0), (2, 2), (1, 2) })
        {
            yield return Case(BeforeScans(image, Segment(0xe2, Icc(sequence.Number, sequence.Count, "data"u8))),
                JpegRotationError.InvalidIcc);
        }

        foreach (var sequence in new (byte Number, byte Count)[] { (1, 2), (2, 1), (2, 3) })
        {
            yield return Case(BeforeScans(image, Segment(0xe2, Icc(1, 2, "a"u8)),
                Segment(0xe2, Icc(sequence.Number, sequence.Count, "b"u8))), JpegRotationError.InvalidIcc);
        }

        foreach (var late in new[] { image[2..20], Adobe(1), Segment(0xe2, Icc(1, 1, "b"u8)), Segment(0xfe, "x"u8) })
        {
            yield return Case([.. progressive[..^2], .. late, .. progressive[^2..]], JpegRotationError.UnsupportedMetadata);
        }

        yield return Case([.. progressive[..^2], .. image[quant..(quant + 69)], .. progressive[^2..]],
            JpegRotationError.UnsupportedEncoding);

        static object[] Case(byte[] bytes, JpegRotationError reason) => [bytes, reason];
    }

    [Theory]
    [MemberData(nameof(Refusals), DisableDiscoveryEnumeration = true)]
    public void RefusesOutOfProfileData(byte[] bytes, JpegRotationError reason)
    {
        var error = Assert.Throws<JpegRotationException>(() => JpegRotator.Rotate(bytes, JpegRotation.Clockwise90));
        Assert.Equal(reason, error.Reason);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void CodecWarningBecomesSanitizedCorruptionError()
    {
        var source = RotationTests.Fixture("420-baseline");
        var headerEnd = Find(source, 0xda) + 14;
        var bytes = BeforeScans([.. source[..headerEnd], 0xff, 0xd9],
            Segment(0xfe, "never-include-this-secret"u8));
        var error = Assert.Throws<JpegRotationException>(() => JpegRotator.Rotate(bytes, JpegRotation.HalfTurn));
        Assert.Equal(JpegRotationError.InvalidJpeg, error.Reason);
        Assert.DoesNotContain("never-include-this-secret", error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void ResourceLimitsAdmitEqualityAndRefuseOneBelow()
    {
        var baseline = RotationTests.Fixture("420-baseline");
        var source = BeforeScans(baseline, Segment(0xe2, Icc(1, 1, "data"u8)));
        const JpegRotation angle = JpegRotation.Clockwise270;
        var headerBytes = Find(source, 0xda) + 14;
        var outputBytes = JpegRotator.Rotate(source, angle).Data.Length;
        const int blocks = (32 / 16) * (48 / 16) * 6;
        var exact = new JpegRotationLimits
        {
            MaxInputBytes = source.Length,
            MaxOutputBytes = outputBytes,
            MaxPixels = 32 * 48,
            MaxDimension = 48,
            MaxCoefficientBlocks = blocks,
            MaxHeaderBytes = headerBytes,
            MaxIccBytes = 4,
            MaxMarkers = CountMarkers(source),
            MaxScans = 1,
            MaxEstimatedWorkingBytes = 8 * 1024 * 1024 + source.Length + 2 * outputBytes +
                384 * blocks + 2 * headerBytes + 8,
        };
        Assert.Equal(outputBytes, JpegRotator.Rotate(source, angle, exact).Data.Length);
        foreach (var limits in new[]
                 {
                     exact with { MaxInputBytes = exact.MaxInputBytes - 1 },
                     exact with { MaxOutputBytes = exact.MaxOutputBytes - 1 },
                     exact with { MaxPixels = exact.MaxPixels - 1 },
                     exact with { MaxDimension = exact.MaxDimension - 1 },
                     exact with { MaxCoefficientBlocks = exact.MaxCoefficientBlocks - 1 },
                     exact with { MaxHeaderBytes = exact.MaxHeaderBytes - 1 },
                     exact with { MaxIccBytes = exact.MaxIccBytes - 1 },
                     exact with { MaxMarkers = exact.MaxMarkers - 1 },
                     exact with { MaxEstimatedWorkingBytes = exact.MaxEstimatedWorkingBytes - 1 },
                 })
        {
            var error = Assert.Throws<JpegRotationException>(() => JpegRotator.Rotate(source, angle, limits));
            Assert.Equal(JpegRotationError.ResourceLimitExceeded, error.Reason);
        }

        var progressive = RotationTests.Fixture("420-progressive");
        var scanCount = CountMarkers(progressive, 0xda);
        Assert.True(scanCount > 1);
        Assert.NotEmpty(JpegRotator.Rotate(progressive, angle, new() { MaxScans = scanCount }).Data);
        var scans = Assert.Throws<JpegRotationException>(
            () => JpegRotator.Rotate(progressive, angle, new() { MaxScans = scanCount - 1 }));
        Assert.Equal(JpegRotationError.ResourceLimitExceeded, scans.Reason);
    }

    private static byte[] Adobe(byte transform) => Segment(0xee, [.. "Adobe"u8, 0, 100, 0, 0, 0, 0, transform]);

    private static byte[] Changed(byte[] source, int offset, byte value)
    {
        var clone = source.ToArray();
        clone[offset] = value;
        return clone;
    }

    private static int Find(byte[] input, byte marker)
    {
        var index = input.AsSpan().IndexOf([(byte)0xff, marker]);
        Assert.True(index >= 0);
        return index;
    }

    private static int CountMarkers(byte[] bytes, int? selected = null)
    {
        var count = 0;
        for (var index = 0; index < bytes.Length - 1; index++)
        {
            if (bytes[index] != 0xff || bytes[index + 1] is 0 or 0xff)
            {
                continue;
            }

            var marker = bytes[++index];
            if (selected is null || marker == selected)
            {
                count++;
            }

            if (marker is not (0xd8 or 0xd9))
            {
                index += (bytes[index + 1] << 8) + bytes[index + 2];
            }
        }

        return count;
    }
}
