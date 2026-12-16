using System.Buffers.Binary;

namespace KeelMatrix.JpegRotate;

internal sealed record JpegFrame(
    int Width, int Height, int HorizontalSampling, int VerticalSampling, int FrameOffset,
    int HeaderLength, int DensityUnit, int DensityX, int DensityY, IReadOnlyList<Range> IccChunks)
{
    internal static JpegSampling Sampling(int horizontal, int vertical) => (horizontal, vertical) switch
    {
        (1, 1) => JpegSampling.Y444,
        (2, 1) => JpegSampling.Y422Horizontal,
        (1, 2) => JpegSampling.Y422Vertical,
        (2, 2) => JpegSampling.Y420,
        _ => throw new JpegRotationException(JpegRotationError.UnsupportedSampling),
    };
}

internal ref struct JpegPreflight(
    ReadOnlySpan<byte> source, JpegRotationLimits limits, CancellationToken cancellationToken)
{
    private readonly ReadOnlySpan<byte> _source = source;
    private readonly List<Range> _iccChunks = [];
    private int _position = 2;
    private int _markers = 1;
    private int _scans;
    private int _headerLength;
    private int _frameOffset;
    private int _width;
    private int _height;
    private int _horizontal;
    private int _vertical;
    private int _tableMask;
    private int _usedTables;
    private bool _progressive;
    private bool _hasJfif;
    private bool _hasAdobe;
    private int _densityUnit;
    private int _densityX = 1;
    private int _densityY = 1;
    private int _iccCount;
    private long _iccBytes;
    private int _restartInterval;
    private readonly JpegHuffmanTable?[] _huffman = new JpegHuffmanTable?[8];
    private readonly byte[] _successiveBits = new byte[3 * 64];
    private ulong[][]? _nonzeroAc;
    private bool _needsProgressiveFrame;

    internal static JpegFrame Read(ReadOnlySpan<byte> data, JpegRotationLimits limits, CancellationToken token)
        => new JpegPreflight(data, limits, token).ReadImage();

    private JpegFrame ReadImage()
    {
        Require(_source.Length <= limits.MaxInputBytes, JpegRotationError.ResourceLimitExceeded);
        Require(_source.Length >= 2 && _source[0] == 0xff && _source[1] == 0xd8);
        CheckHeaderLength(_position);
        var tablesPending = false;
        while (true)
        {
            var marker = ReadMarker();
            cancellationToken.ThrowIfCancellationRequested();
            Require(++_markers <= limits.MaxMarkers, JpegRotationError.ResourceLimitExceeded);
            CheckHeaderLength(_position);

            switch (marker)
            {
                case 0xd9:
                    Require(_scans > 0 && !tablesPending && _position == _source.Length);
                    Require(!_progressive || (_successiveBits[0] != 0 &&
                        _successiveBits[64] != 0 && _successiveBits[128] != 0));
                    return new JpegFrame(_width, _height, _horizontal, _vertical, _frameOffset,
                        _headerLength, _densityUnit, _densityX, _densityY, _iccChunks);
                case 0xc0:
                case 0xc2:
                    Require(_frameOffset == 0 && _scans == 0);
                    _frameOffset = _position + 2;
                    ReadFrame(ReadSegment(), marker == 0xc2);
                    break;
                case 0xdb:
                    Require(_scans == 0, JpegRotationError.UnsupportedEncoding);
                    ReadQuantizers(ReadSegment());
                    break;
                case 0xc4:
                    ReadHuffmanTables(ReadSegment());
                    tablesPending = true;
                    break;
                case 0xdd:
                    var interval = ReadSegment();
                    Require(interval.Length == 2);
                    _restartInterval = BinaryPrimitives.ReadUInt16BigEndian(interval);
                    tablesPending = true;
                    break;
                case 0xda:
                    var scan = ReadSegment();
                    if (_scans == 0)
                    {
                        _headerLength = _position;
                    }

                    Require(++_scans <= limits.MaxScans, JpegRotationError.ResourceLimitExceeded);
                    ReadScan(scan);
                    tablesPending = false;
                    break;
                case >= 0xe0 and <= 0xef:
                case 0xfe:
                    Require(_scans == 0, JpegRotationError.UnsupportedMetadata);
                    var payloadOffset = _position + 2;
                    ReadMetadata(marker, ReadSegment(), payloadOffset);
                    break;
                case 0xd8:
                case >= 0xd0 and <= 0xd7:
                case 0:
                    throw new JpegRotationException(JpegRotationError.InvalidJpeg);
                default:
                    throw new JpegRotationException(JpegRotationError.UnsupportedEncoding);
            }
        }
    }

    private void ReadFrame(ReadOnlySpan<byte> frame, bool progressive)
    {
        Require(frame.Length >= 6 && frame.Length == 6 + 3 * frame[5]);
        Require(frame[0] == 8, JpegRotationError.UnsupportedEncoding);
        _height = BinaryPrimitives.ReadUInt16BigEndian(frame[1..]);
        _width = BinaryPrimitives.ReadUInt16BigEndian(frame[3..]);
        Require(_width > 0 && _height > 0);
        Require(_width <= limits.MaxDimension && _height <= limits.MaxDimension &&
            checked((long)_width * _height) <= limits.MaxPixels, JpegRotationError.ResourceLimitExceeded);
        Require(frame[5] == 3, JpegRotationError.UnsupportedSampling);
        _horizontal = frame[7] >> 4;
        _vertical = frame[7] & 15;
        _ = JpegFrame.Sampling(_horizontal, _vertical);
        Require(frame[6] == 1 && frame[9] == 2 && frame[12] == 3 &&
            frame[10] == 0x11 && frame[13] == 0x11, JpegRotationError.UnsupportedSampling);

        for (var index = 8; index < frame.Length; index += 3)
        {
            Require(frame[index] <= 3);
            _usedTables |= 1 << frame[index];
        }

        var mcuWidth = 8 * _horizontal;
        var mcuHeight = 8 * _vertical;
        Require(_width % mcuWidth == 0 && _height % mcuHeight == 0, JpegRotationError.ImperfectTransform);
        var blocks = CountBlocks();
        Require(blocks <= limits.MaxCoefficientBlocks, JpegRotationError.ResourceLimitExceeded);
        Require(progressive || !_needsProgressiveFrame);
        _progressive = progressive;
    }

    private void ReadQuantizers(ReadOnlySpan<byte> segment)
    {
        Require(!segment.IsEmpty);
        while (!segment.IsEmpty)
        {
            int table = segment[0];
            Require((table >> 4) == 0, JpegRotationError.UnsupportedEncoding);
            Require(table <= 3 && segment.Length >= 65 && (_tableMask & (1 << table)) == 0);
            Require(!segment.Slice(1, 64).Contains((byte)0));
            _tableMask |= 1 << table;
            segment = segment[65..];
        }
    }

    private void ReadHuffmanTables(ReadOnlySpan<byte> segment)
    {
        Require(!segment.IsEmpty);
        while (!segment.IsEmpty)
        {
            Require(segment.Length >= 17 && (segment[0] >> 4) <= 1 && (segment[0] & 15) <= 3);
            var slots = 1;
            var count = 0;
            foreach (var lengthCount in segment.Slice(1, 16))
            {
                slots = 2 * slots - lengthCount;
                Require(slots > 0);
                count += lengthCount;
            }

            Require(count is > 0 and <= 256 && count <= segment.Length - 17);
            var destination = segment[0] & 15;
            var isAc = (segment[0] >> 4) == 1;
            var values = segment.Slice(17, count);
            _needsProgressiveFrame |= destination > 1;
            foreach (var value in values)
            {
                if (isAc)
                {
                    var size = value & 15;
                    Require(size <= 10);
                    _needsProgressiveFrame |= size == 0 && value is not (0x00 or 0xf0);
                }
                else
                {
                    Require(value <= 11);
                }
            }

            Require(_frameOffset == 0 || _progressive || !_needsProgressiveFrame);
            _huffman[(isAc ? 4 : 0) + destination] = new JpegHuffmanTable(segment.Slice(1, 16), values);
            segment = segment[(17 + count)..];
        }
    }

    private void ReadScan(ReadOnlySpan<byte> scan)
    {
        Require(_frameOffset != 0 && scan.Length >= 1);
        var components = scan[0];
        Require(components is >= 1 and <= 3 && scan.Length == 4 + 2 * components);
        Require((_tableMask & _usedTables) == _usedTables);

        var first = scan[^3];
        var last = scan[^2];
        var high = scan[^1] >> 4;
        var low = scan[^1] & 15;
        if (_progressive)
        {
            Require(first == 0 ? last == 0 : components == 1 && first <= last && last <= 63);
            Require(low <= 13 && (high == 0 || high == low + 1 && high <= 13));
        }
        else
        {
            Require(_scans == 1 && components == 3, JpegRotationError.UnsupportedEncoding);
            Require(first == 0 && last == 63 && scan[^1] == 0);
        }

        Span<byte> ids = stackalloc byte[3];
        var previousId = 0;
        for (var component = 0; component < components; component++)
        {
            var id = scan[1 + 2 * component];
            Require(id > previousId && id <= 3);
            ids[component] = id;
            previousId = id;

            var tables = scan[2 + 2 * component];
            var dc = tables >> 4;
            var ac = tables & 15;
            var maxDestination = _progressive ? 3 : 1;
            Require(dc <= maxDestination && ac <= maxDestination);
            Require((first != 0 || high != 0) || _huffman[dc] is not null);
            Require((_progressive && first == 0) || _huffman[4 + ac] is not null);

            if (_progressive)
            {
                var componentBits = _successiveBits.AsSpan(64 * (id - 1), 64);
                Require(first == 0 || componentBits[0] != 0);
                foreach (ref var bits in componentBits[first..(last + 1)])
                {
                    Require(bits == (high == 0 ? 0 : high + 1));
                    bits = (byte)(low + 1);
                }
            }
        }

        if (_scans == 1)
        {
            Require(_iccChunks.Count == _iccCount, JpegRotationError.InvalidIcc);
            var workingBytes = checked(8L * 1024 * 1024 + _source.Length + 2L * limits.MaxOutputBytes
                + 384L * CountBlocks() + 2L * _headerLength + 2L * _iccBytes);
            Require(workingBytes <= limits.MaxEstimatedWorkingBytes, JpegRotationError.ResourceLimitExceeded);
        }

        var frameMcus = _width / (8 * _horizontal) * (_height / (8 * _vertical));
        var lumaBlocks = _horizontal * _vertical;
        var blocksPerMcu = components == 1 && ids[0] == 1 ? lumaBlocks : 1;
        var mcuCount = frameMcus * blocksPerMcu;
        var entropy = new JpegEntropyReader(_source, _position, cancellationToken);

        if (_progressive && first != 0)
        {
            // Only AC refinement needs per-block history. One bit per frequency tracks whether
            // a correction bit is present without materializing a coefficient grid.
            _nonzeroAc ??= [new ulong[frameMcus * lumaBlocks], new ulong[frameMcus], new ulong[frameMcus]];
            var table = _huffman[4 + (scan[2] & 15)]!;
            var blocks = _nonzeroAc[ids[0] - 1];
            entropy.ReadProgressiveAc(table, blocks, first, last, high != 0, _restartInterval);
        }
        else
        {
            Span<int> samples = stackalloc int[3];
            for (var component = 0; component < components; component++)
            {
                samples[component] = components > 1 && ids[component] == 1 ? lumaBlocks : 1;
            }

            entropy.ReadDcOrSequential(_huffman, scan, samples[..components], mcuCount, _restartInterval,
                _progressive, high != 0);
        }

        _position = entropy.EndPosition();
    }

    private long CountBlocks() => checked(
        (long)(_width / (8 * _horizontal)) * (_height / (8 * _vertical)) * (_horizontal * _vertical + 2));

    private void ReadMetadata(int marker, ReadOnlySpan<byte> payload, int offset)
    {
        switch (marker)
        {
            case 0xe0:
                Require(!_hasJfif && payload.Length >= 14 && payload.StartsWith("JFIF\0"u8) &&
                    payload[5] == 1 && payload[6] <= 2 && payload[7] <= 2 &&
                    (payload[12] == 0) == (payload[13] == 0) &&
                    payload.Length == 14 + 3 * payload[12] * payload[13], JpegRotationError.UnsupportedMetadata);
                _densityUnit = payload[7];
                _densityX = BinaryPrimitives.ReadUInt16BigEndian(payload[8..]);
                _densityY = BinaryPrimitives.ReadUInt16BigEndian(payload[10..]);
                Require(_densityX > 0 && _densityY > 0, JpegRotationError.UnsupportedMetadata);
                _hasJfif = true;
                break;
            case 0xe1:
                Require(payload.StartsWith("Exif\0\0"u8) ||
                    payload.StartsWith("http://ns.adobe.com/xap/1.0/\0"u8) ||
                    payload.StartsWith("http://ns.adobe.com/xmp/extension/\0"u8), JpegRotationError.UnsupportedMetadata);
                break;
            case 0xe2:
                ReadIcc(payload, offset);
                break;
            case 0xed:
            case 0xfe:
                break;
            case 0xee:
                Require(payload.Length == 12 && payload.StartsWith("Adobe"u8), JpegRotationError.UnsupportedMetadata);
                Require(!_hasAdobe && payload[11] == 1, JpegRotationError.AmbiguousColor);
                _hasAdobe = true;
                break;
            default:
                throw new JpegRotationException(JpegRotationError.UnsupportedMetadata);
        }
    }

    private void ReadIcc(ReadOnlySpan<byte> payload, int offset)
    {
        Require(payload.StartsWith("ICC_PROFILE\0"u8), JpegRotationError.UnsupportedMetadata);
        Require(payload.Length >= 14, JpegRotationError.InvalidIcc);
        int number = payload[12];
        int count = payload[13];
        Require(count > 0 && number == _iccChunks.Count + 1 && number <= count &&
            (_iccCount == 0 || count == _iccCount), JpegRotationError.InvalidIcc);
        _iccCount = count;
        _iccBytes = checked(_iccBytes + payload.Length - 14);
        Require(_iccBytes <= limits.MaxIccBytes, JpegRotationError.ResourceLimitExceeded);
        _iccChunks.Add(offset..(offset + payload.Length));
    }

    private ReadOnlySpan<byte> ReadSegment()
    {
        Require(_source.Length - _position >= 2);
        int length = BinaryPrimitives.ReadUInt16BigEndian(_source[_position..]);
        Require(length >= 2);
        CheckHeaderLength(checked(_position + length));
        Require(length <= _source.Length - _position);
        var payload = _source.Slice(_position + 2, length - 2);
        _position += length;
        cancellationToken.ThrowIfCancellationRequested();
        return payload;
    }

    private int ReadMarker()
    {
        Require(_position < _source.Length && _source[_position++] == 0xff);
        return ReadMarkerCode();
    }

    private int ReadMarkerCode()
    {
        while (_position < _source.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = _source.Slice(_position, Math.Min(65_536, _source.Length - _position));
            var code = chunk.IndexOfAnyExcept((byte)0xff);
            _position += code < 0 ? chunk.Length : code + 1;
            CheckHeaderLength(_position);
            if (code >= 0)
            {
                return chunk[code];
            }
        }

        throw new JpegRotationException(JpegRotationError.InvalidJpeg);
    }

    private void CheckHeaderLength(int end)
    {
        Require(_scans != 0 || end <= limits.MaxHeaderBytes, JpegRotationError.ResourceLimitExceeded);
    }

    private static void Require(bool condition, JpegRotationError reason = JpegRotationError.InvalidJpeg)
    {
        if (!condition)
        {
            throw new JpegRotationException(reason);
        }
    }
}
