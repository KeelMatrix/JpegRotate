namespace KeelMatrix.JpegRotate.Tests;

public sealed class RotationTests
{
    public static IEnumerable<object[]> OracleCases()
    {
        foreach (var (name, sample) in new[]
                 {
                     ("444", JpegSampling.Y444), ("422h", JpegSampling.Y422Horizontal),
                     ("422v", JpegSampling.Y422Vertical), ("420", JpegSampling.Y420),
                 })
        {
            foreach (var mode in new[] { "baseline", "progressive" })
            {
                foreach (var angle in new[] { JpegRotation.Clockwise90, JpegRotation.HalfTurn, JpegRotation.Clockwise270 })
                {
                    yield return [$"{name}-{mode}", sample, angle];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(OracleCases))]
    public void MatchNativeOracle(string name, JpegSampling sampling, JpegRotation angle)
    {
        var source = Fixture(name);
        var before = source.ToArray();
        var result = JpegRotator.Rotate(source, angle);
        var quarterTurn = angle != JpegRotation.HalfTurn;
        Assert.Equal(quarterTurn ? (48, 32) : (32, 48), (result.Width, result.Height));
        Assert.Equal((quarterTurn, sampling) switch
        {
            (true, JpegSampling.Y422Horizontal) => JpegSampling.Y422Vertical,
            (true, JpegSampling.Y422Vertical) => JpegSampling.Y422Horizontal,
            _ => sampling,
        }, result.Sampling);
        Assert.False(result.IccProfilePreserved);
        Assert.Equal(before, source);
        Assert.NotSame(source, result.Data);
        Assert.Equal(Fixture($"{name}-{(int)angle}"), result.Data);
    }

    [Theory]
    [InlineData("444")]
    [InlineData("422h")]
    [InlineData("422v")]
    [InlineData("420")]
    public void FourQuarterTurnsRecoverOriginalCoefficients(string sampling)
    {
        var source = Fixture($"{sampling}-baseline");
        var output = source;
        for (var turn = 0; turn < 4; turn++)
        {
            output = JpegRotator.Rotate(output, JpegRotation.Clockwise90).Data;
        }

        Assert.Equal(source, output);
    }

    [Fact]
    public void RestartIntervalsAreDecodedBeforeRotation()
    {
        var input = Fixture("420-restarts");
        ReadOnlySpan<byte> firstRestart = [0xff, 0xd0];
        Assert.True(input.AsSpan().IndexOf(firstRestart) >= 0);
        Assert.Equal(Fixture("420-baseline-90"), JpegRotator.Rotate(input, JpegRotation.Clockwise90).Data);
    }

    [Fact]
    public async Task ConcurrentCallsHaveIndependentResults()
    {
        var source = Fixture("422v-progressive");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => JpegRotator.Rotate(source, JpegRotation.Clockwise270).Data)));
        Assert.Equal(results.Length, results.Distinct(ReferenceEqualityComparer.Instance).Count());
        foreach (var bytes in results)
        {
            Assert.Equal(Fixture("422v-progressive-270"), bytes);
        }
    }

    internal static byte[] Fixture(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".jpg"));
}
