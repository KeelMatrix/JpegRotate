using System.Buffers;

namespace KeelMatrix.JpegRotate.Tests;

public sealed class CancellationTests
{
    [Fact]
    public void ValidationPrecedesCancellationAndCancellationPrecedesData()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => JpegRotator.Rotate(default, (JpegRotation)45, cancellationToken: cancellation.Token));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => JpegRotator.Rotate(default, JpegRotation.HalfTurn, new() { MaxScans = 129 }, cancellation.Token));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => JpegRotator.Rotate(default, JpegRotation.HalfTurn, new() { MaxOutputBytes = 0 }, cancellation.Token));
        var error = Assert.Throws<OperationCanceledException>(
            () => JpegRotator.Rotate(default, JpegRotation.Clockwise90, cancellationToken: cancellation.Token));
        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    [Fact]
    public void CancellationAfterEntryIsObservedInPreflight()
    {
        using var cancellation = new CancellationTokenSource();
        var source = RotationTests.Fixture("420-progressive");
        using var memory = new CancellingMemory(source, cancellation);

        var error = Assert.Throws<OperationCanceledException>(() =>
            JpegRotator.Rotate(memory.Input, JpegRotation.Clockwise90, cancellationToken: cancellation.Token));

        Assert.Equal(cancellation.Token, error.CancellationToken);
    }

    private sealed class CancellingMemory(byte[] data, CancellationTokenSource cancellation) : MemoryManager<byte>
    {
        internal Memory<byte> Input => CreateMemory(data.Length);

        public override Span<byte> GetSpan()
        {
            cancellation.Cancel();
            return data;
        }

        public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();
        public override void Unpin() { }
        protected override void Dispose(bool disposing) { }
    }
}
