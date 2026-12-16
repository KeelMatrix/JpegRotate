using System.Numerics;

namespace KeelMatrix.JpegRotate;

internal sealed class JpegHuffmanTable
{
    internal readonly ushort[] ShortCodes = new ushort[256];
    internal readonly int[] FirstCode = new int[16];
    internal readonly int[] FirstSymbol = new int[17];
    internal readonly byte[] Symbols;

    internal JpegHuffmanTable(ReadOnlySpan<byte> counts, ReadOnlySpan<byte> symbols)
    {
        Symbols = symbols.ToArray();
        var code = 0;
        var symbol = 0;
        for (var length = 1; length <= 16; length++)
        {
            var count = counts[length - 1];
            FirstCode[length - 1] = code;
            FirstSymbol[length - 1] = symbol;
            if (length <= 8)
            {
                for (var offset = 0; offset < count; offset++)
                {
                    var suffixBits = 8 - length;
                    ShortCodes.AsSpan((code + offset) << suffixBits, 1 << suffixBits)
                        .Fill((ushort)((length << 8) | Symbols[symbol + offset]));
                }
            }

            code = (code + count) << 1;
            symbol += count;
        }

        FirstSymbol[16] = symbol;
    }
}

// Count coded MCUs and bits according to T.81 Annexes F and G. The codec still
// reads actual coefficient values and handles image decoding and encoding.
internal ref struct JpegEntropyReader(
    ReadOnlySpan<byte> source, int position, CancellationToken cancellationToken)
{
    private readonly ReadOnlySpan<byte> _source = source;
    private int _position = position;
    private int _nextCancellationCheck = position;
    private uint _bits;
    private int _bitCount;
    private int _restartNumber;
    private int _eobRun;

    internal void ReadDcOrSequential(JpegHuffmanTable?[] tables, scoped ReadOnlySpan<byte> scan,
        scoped ReadOnlySpan<int> blocksPerComponent, int mcuCount, int restartInterval,
        bool progressive, bool refinement)
    {
        var untilRestart = restartInterval;
        for (var mcu = 0; mcu < mcuCount; mcu++)
        {
            CheckMcu(mcu, restartInterval, ref untilRestart);
            for (var component = 0; component < blocksPerComponent.Length; component++)
            {
                var selectors = scan[2 + 2 * component];
                for (var block = 0; block < blocksPerComponent[component]; block++)
                {
                    _ = ReadBits(refinement ? 1 : ReadSymbol(tables[selectors >> 4]!));
                    if (!progressive)
                    {
                        ReadSequentialAc(tables[4 + (selectors & 15)]!);
                    }
                }
            }
        }
    }

    private void ReadSequentialAc(JpegHuffmanTable table)
    {
        for (var frequency = 1; frequency < 64; frequency++)
        {
            var symbol = ReadSymbol(table);
            if (symbol == 0)
            {
                return;
            }

            frequency += symbol >> 4;
            if (frequency >= 64)
            {
                throw InvalidEntropy();
            }

            _ = ReadBits(symbol & 15);
        }
    }

    internal void ReadProgressiveAc(JpegHuffmanTable table, Span<ulong> blocks,
        int first, int last, bool refinement, int restartInterval)
    {
        var band = (ulong.MaxValue << first) & (ulong.MaxValue >> (63 - last));
        var untilRestart = restartInterval;
        for (var mcu = 0; mcu < blocks.Length; mcu++)
        {
            CheckMcu(mcu, restartInterval, ref untilRestart);
            ref var nonzero = ref blocks[mcu];
            var frequency = first;
            while (_eobRun == 0 && frequency <= last)
            {
                var symbol = ReadSymbol(table);
                var run = symbol >> 4;
                var size = symbol & 15;
                if (size == 0 && run != 15)
                {
                    _eobRun = (1 << run) + ReadBits(run);
                    break;
                }

                if (refinement)
                {
                    if (size > 1)
                    {
                        throw InvalidEntropy();
                    }

                    // The sign bit precedes correction bits for coefficients
                    // that were already nonzero. Runs count only zero coefficients.
                    _ = ReadBits(size);
                    while (frequency <= last)
                    {
                        if ((nonzero & (1UL << frequency)) != 0)
                        {
                            _ = ReadBits(1);
                        }
                        else if (run-- == 0)
                        {
                            break;
                        }

                        frequency++;
                    }
                }
                else
                {
                    frequency += run;
                    _ = ReadBits(size);
                }

                if (frequency > last)
                {
                    throw InvalidEntropy();
                }

                if (size != 0)
                {
                    nonzero |= 1UL << frequency;
                }

                frequency++;
            }

            if (_eobRun != 0)
            {
                if (refinement)
                {
                    var corrections = BitOperations.PopCount(nonzero & band & (ulong.MaxValue << frequency));
                    while (corrections > 16)
                    {
                        _ = ReadBits(16);
                        corrections -= 16;
                    }

                    _ = ReadBits(corrections);
                }

                _eobRun--;
            }
        }
    }

    private void CheckMcu(int mcu, int interval, ref int untilRestart)
    {
        if ((mcu & 4095) == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        if (interval != 0 && untilRestart-- == 0)
        {
            _ = EndPosition();
            do
            {
                _position++;
                CheckCancellation();
            }
            while (_position < _source.Length && _source[_position] == 0xff);

            if (_position >= _source.Length || _source[_position++] != 0xd0 + _restartNumber)
            {
                throw InvalidEntropy();
            }

            _restartNumber = (_restartNumber + 1) & 7;
            untilRestart = interval - 1;
        }
    }

    internal int EndPosition()
    {
        var paddingMask = (1U << _bitCount) - 1;
        if (_eobRun != 0 || _bitCount > 7 || (_bits & paddingMask) != paddingMask ||
            _position >= _source.Length || _source[_position] != 0xff)
        {
            throw InvalidEntropy();
        }

        _bitCount = 0;
        return _position;
    }

    private int ReadSymbol(JpegHuffmanTable table)
    {
        var code = 0;
        var length = 0;
        if (FillBits(8))
        {
            code = (int)((_bits >> (_bitCount - 8)) & 255);
            var entry = table.ShortCodes[code];
            if (entry != 0)
            {
                _bitCount -= entry >> 8;
                return entry & 255;
            }

            _bitCount -= 8;
            length = 8;
        }

        for (; length < 16; length++)
        {
            code = (code << 1) | ReadBits(1);
            var offset = code - table.FirstCode[length];
            var first = table.FirstSymbol[length];
            if ((uint)offset < (uint)(table.FirstSymbol[length + 1] - first))
            {
                return table.Symbols[first + offset];
            }
        }

        throw InvalidEntropy();
    }

    private int ReadBits(int count)
    {
        if (!FillBits(count))
        {
            throw InvalidEntropy();
        }

        _bitCount -= count;
        return (int)((_bits >> _bitCount) & ((1U << count) - 1));
    }

    private bool FillBits(int count)
    {
        while (_bitCount < count)
        {
            if (_position >= _source.Length)
            {
                return false;
            }

            var value = _source[_position];
            if (value == 0xff)
            {
                if (_position + 1 == _source.Length || _source[_position + 1] != 0)
                {
                    return false;
                }

                _position++;
            }

            _position++;
            CheckCancellation();
            _bits = (_bits << 8) | value;
            _bitCount += 8;
        }

        return true;
    }

    private void CheckCancellation()
    {
        if (_position >= _nextCancellationCheck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _nextCancellationCheck = _position + 65_535;
        }
    }

    private static JpegRotationException InvalidEntropy() => new(JpegRotationError.InvalidJpeg);
}
