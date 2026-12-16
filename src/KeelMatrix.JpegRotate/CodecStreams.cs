namespace KeelMatrix.JpegRotate;

internal sealed class JpegInputStream(ReadOnlyMemory<byte> data) : Stream
{
    private int _offset;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => data.Length;
    public override long Position
    {
        get => _offset;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = Math.Min(buffer.Length, data.Length - _offset);
        data.Span.Slice(_offset, count).CopyTo(buffer);
        _offset += count;
        return count;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin)
    {
        var position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => checked(_offset + offset),
            SeekOrigin.End => checked(data.Length + offset),
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        if (position < 0 || position > data.Length)
        {
            throw new IOException("Invalid JPEG stream position.");
        }

        _offset = (int)position;
        return _offset;
    }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal sealed class CappedJpegOutput(int limit) : Stream
{
    private readonly MemoryStream _buffer = new();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _buffer.Length;
    public override long Position
    {
        get => _buffer.Position;
        set => throw new NotSupportedException();
    }

    internal bool WasLimitExceeded { get; private set; }

    internal byte[] ToArray() => _buffer.ToArray();

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        var end = checked(Position + buffer.Length);
        if (end > limit)
        {
            WasLimitExceeded = true;
            throw new JpegRotationException(JpegRotationError.ResourceLimitExceeded);
        }

        if (end > _buffer.Capacity)
        {
            _buffer.Capacity = (int)Math.Min(limit, Math.Max(end, 2L * _buffer.Capacity));
        }

        _buffer.Write(buffer);
    }

    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _buffer.Dispose();
        }

        base.Dispose(disposing);
    }
}
