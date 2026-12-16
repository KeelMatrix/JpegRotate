using BitMiracle.LibJpeg.Classic;

namespace KeelMatrix.JpegRotate;

internal static class CoefficientRotation
{
    // Natural coefficient indices in JPEG's serialized quantizer order.
    private static ReadOnlySpan<byte> Zigzag =>
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    internal static JpegRotationResult Rotate(
        ReadOnlyMemory<byte> source, JpegFrame frame, JpegRotation angle, int outputLimit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var sourceStream = new JpegInputStream(source);
        var input = new jpeg_decompress_struct(new StrictErrors());
        input.jpeg_stdio_src(sourceStream);
        ReadHeader(input, token);
        var blocks = input.jpeg_read_coefficients();
        token.ThrowIfCancellationRequested();
        if (blocks is null || (input.Coef_bits is { } precision &&
            (precision[0][0] < 0 || precision[1][0] < 0 || precision[2][0] < 0)))
        {
            throw new JpegRotationException(JpegRotationError.InvalidJpeg);
        }

        using var outputStream = new CappedJpegOutput(outputLimit);
        var output = new jpeg_compress_struct(new StrictErrors(outputStream));
        var quarterTurn = angle != JpegRotation.HalfTurn;
        if (quarterTurn)
        {
            // Initialize the released codec through its public header API. Input entropy stays untouched.
            var header = source.Span[..frame.HeaderLength].ToArray();
            TransposeHeader(header, frame.FrameOffset, token);
            using var bridgeStream = new MemoryStream(header, writable: false);
            var bridge = new jpeg_decompress_struct(new StrictErrors());
            bridge.jpeg_stdio_src(bridgeStream);
            ReadHeader(bridge, token);
            bridge.jpeg_copy_critical_parameters(output);
        }
        else
        {
            input.jpeg_copy_critical_parameters(output);
        }

        token.ThrowIfCancellationRequested();
        var (rotated, reusesInput) = RotateBlocks(input, frame, blocks, angle, token);
        if (!reusesInput)
        {
            input.jpeg_finish_decompress();
        }

        token.ThrowIfCancellationRequested();

        output.Optimize_coding = true;
        output.Restart_interval = 0;
        output.Write_Adobe_marker = false;
        output.Write_JFIF_header = true;
        output.JFIF_major_version = 1;
        output.JFIF_minor_version = 1;
        output.Density_unit = (DensityUnit)frame.DensityUnit;
        output.X_density = (short)(quarterTurn ? frame.DensityY : frame.DensityX);
        output.Y_density = (short)(quarterTurn ? frame.DensityX : frame.DensityY);

        output.jpeg_stdio_dest(outputStream);
        output.jpeg_write_coefficients(rotated);
        token.ThrowIfCancellationRequested();
        foreach (var chunk in frame.IccChunks)
        {
            output.jpeg_write_marker(0xe2, source.Span[chunk].ToArray());
            token.ThrowIfCancellationRequested();
        }

        output.jpeg_finish_compress();
        token.ThrowIfCancellationRequested();
        if (reusesInput)
        {
            // The compressor must finish using the borrowed coefficient arrays before the decoder releases them.
            input.jpeg_finish_decompress();
            token.ThrowIfCancellationRequested();
        }

        var data = outputStream.ToArray();
        token.ThrowIfCancellationRequested();
        return new JpegRotationResult(data,
            quarterTurn ? frame.Height : frame.Width, quarterTurn ? frame.Width : frame.Height,
            quarterTurn ? JpegFrame.Sampling(frame.VerticalSampling, frame.HorizontalSampling) :
                JpegFrame.Sampling(frame.HorizontalSampling, frame.VerticalSampling),
            frame.IccChunks.Count > 0);
    }

    private static void ReadHeader(jpeg_decompress_struct codec, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (codec.jpeg_read_header(require_image: true) != ReadResult.JPEG_HEADER_OK)
        {
            throw new JpegRotationException(JpegRotationError.InvalidJpeg);
        }

        token.ThrowIfCancellationRequested();
        codec.jpeg_calc_output_dimensions();
        token.ThrowIfCancellationRequested();
    }

    private static void TransposeHeader(Span<byte> header, int frameOffset, CancellationToken token)
    {
        (header[frameOffset + 1], header[frameOffset + 3]) = (header[frameOffset + 3], header[frameOffset + 1]);
        (header[frameOffset + 2], header[frameOffset + 4]) = (header[frameOffset + 4], header[frameOffset + 2]);
        var sampling = header[frameOffset + 7];
        header[frameOffset + 7] = (byte)((sampling >> 4) | (sampling << 4));

        // DQT locations come from the already-validated prefix. Transpose each serialized table in place.
        var position = 2;
        Span<byte> natural = stackalloc byte[64];
        while (position < header.Length)
        {
            token.ThrowIfCancellationRequested();
            while (header[position++] == 0xff)
            {
                if ((position & 65_535) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
            }

            var marker = header[position - 1];
            var end = position + (header[position] << 8) + header[position + 1];
            if (marker == 0xdb)
            {
                for (var offset = position + 3; offset < end; offset += 65)
                {
                    var table = header.Slice(offset, 64);
                    var zigzag = Zigzag;
                    for (var index = 0; index < 64; index++)
                    {
                        natural[zigzag[index]] = table[index];
                    }

                    for (var index = 0; index < 64; index++)
                    {
                        var coefficient = zigzag[index];
                        table[index] = natural[8 * (coefficient % 8) + coefficient / 8];
                    }
                }
            }

            position = end;
        }
    }

    private static (jvirt_array<JBLOCK>[] Blocks, bool ReusesInput) RotateBlocks(
        jpeg_decompress_struct input, JpegFrame frame,
        jvirt_array<JBLOCK>[] source, JpegRotation angle, CancellationToken token)
    {
        var target = new jvirt_array<JBLOCK>[3];
        var quarterTurn = angle != JpegRotation.HalfTurn;
        var reusesInput = false;
        Span<short> coefficients = stackalloc short[64];
        Span<int> indices = stackalloc int[64];
        for (var index = 0; index < indices.Length; index++)
        {
            var (u, v) = (index % 8, index / 8);
            var sourceIndex = quarterTurn ? 8 * u + v : index;
            var parity = angle switch
            {
                JpegRotation.Clockwise90 => u,
                JpegRotation.Clockwise270 => v,
                _ => u + v,
            };
            indices[index] = (parity & 1) == 0 ? sourceIndex + 1 : -(sourceIndex + 1);
        }

        for (var component = 0; component < target.Length; component++)
        {
            token.ThrowIfCancellationRequested();
            var info = input.Comp_info[component];
            var width = frame.Width / (8 * frame.HorizontalSampling) * info.H_samp_factor;
            var height = frame.Height / (8 * frame.VerticalSampling) * info.V_samp_factor;
            var targetWidth = quarterTurn ? height : width;
            var targetHeight = quarterTurn ? width : height;
            var sameLayout = !quarterTurn || width == height;
            target[component] = sameLayout ? source[component] : jpeg_common_struct.CreateBlocksArray(targetWidth, targetHeight);
            reusesInput |= sameLayout;

            // Snapshot block references when source and destination share a grid. Every original
            // block is transformed once, even after its position in the grid has been overwritten.
            var sourceRows = new JBLOCK[height][];
            for (var row = 0; row < height; row++)
            {
                token.ThrowIfCancellationRequested();
                var sourceRow = source[component].Access(row, 1)[0];
                sourceRows[row] = sameLayout ? (JBLOCK[])sourceRow.Clone() : sourceRow;
            }

            for (var y = 0; y < targetHeight; y++)
            {
                token.ThrowIfCancellationRequested();
                var destination = target[component].Access(y, 1)[0];
                for (var x = 0; x < targetWidth; x++)
                {
                    var original = angle switch
                    {
                        JpegRotation.Clockwise90 => sourceRows[height - 1 - x][y],
                        JpegRotation.Clockwise270 => sourceRows[x][width - 1 - y],
                        _ => sourceRows[height - 1 - y][width - 1 - x],
                    };
                    for (var index = 0; index < indices.Length; index++)
                    {
                        var signedIndex = indices[index];
                        var value = original[Math.Abs(signedIndex) - 1];
                        if (signedIndex < 0)
                        {
                            if (value == short.MinValue)
                            {
                                throw new JpegRotationException(JpegRotationError.InvalidJpeg);
                            }

                            value = (short)-value;
                        }

                        coefficients[index] = value;
                    }

                    var block = sameLayout ? original : destination[x];
                    for (var index = 0; index < coefficients.Length; index++)
                    {
                        block[index] = coefficients[index];
                    }

                    destination[x] = block;
                }
            }
        }

        return (target, reusesInput);
    }

    private sealed class StrictErrors(CappedJpegOutput? output = null) : jpeg_error_mgr
    {
        // The codec converts write IOExceptions to its generic fatal callback.
        public override void error_exit() => throw new JpegRotationException(output?.WasLimitExceeded == true
            ? JpegRotationError.ResourceLimitExceeded : JpegRotationError.InvalidJpeg);

        public override void emit_message(int msg_level)
        {
            if (msg_level < 0)
            {
                error_exit();
            }
        }
    }
}
