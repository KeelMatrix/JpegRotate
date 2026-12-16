namespace KeelMatrix.JpegRotate;

/// <summary>Rotates supported JPEGs in memory by permuting quantized coefficients.</summary>
public static class JpegRotator
{
    /// <summary>Rotates an MCU-aligned, 8-bit Huffman YCbCr JPEG without re-quantizing its DCT coefficients.</summary>
    /// <param name="source">Caller-owned JPEG bytes. Keep the memory stable until this method returns.</param>
    /// <param name="rotation">Clockwise angle relative to the encoded raster. Exif orientation is ignored.</param>
    /// <param name="limits">Optional positive per-call limits no greater than the defaults. Null selects the defaults.</param>
    /// <param name="cancellationToken">Token checked during admission, between block rows and around codec phases.</param>
    /// <returns>A new baseline JPEG. Admitted ICC chunks and JFIF density are retained. Density axes swap for quarter-turns.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The angle or a limit is outside the supported range.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was observed. Codec phases may defer observation until they return.</exception>
    /// <exception cref="JpegRotationException">The source is malformed, outside the supported profile, or exceeds a resource limit.</exception>
    /// <remarks>Exif, XMP, APP13, comments and JFIF thumbnails are discarded. ICC packaging is checked without interpreting profile content. See the
    /// <see href="https://github.com/KeelMatrix/JpegRotate/blob/main/README.md#supported-profile">supported JPEG profile</see>
    /// for scan, sampling, and marker requirements.</remarks>
    public static JpegRotationResult Rotate(
        ReadOnlyMemory<byte> source,
        JpegRotation rotation,
        JpegRotationLimits? limits = null,
        CancellationToken cancellationToken = default)
    {
        if (rotation is not (JpegRotation.Clockwise90 or JpegRotation.HalfTurn or JpegRotation.Clockwise270))
        {
            throw new ArgumentOutOfRangeException(nameof(rotation));
        }

        limits ??= JpegRotationLimits.Default;
        limits.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        // The codec is reached only after complete-image admission.
        var frame = JpegPreflight.Read(source.Span, limits, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return CoefficientRotation.Rotate(source, frame, rotation, limits.MaxOutputBytes, cancellationToken);
    }
}
