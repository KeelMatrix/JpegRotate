namespace KeelMatrix.JpegRotate;

/// <summary>A JPEG data, profile, or resource failure.</summary>
public enum JpegRotationError
{
    /// <summary>The JPEG is malformed, truncated, or rejected by the strict codec.</summary>
    InvalidJpeg,
    /// <summary>The encoding or JPEG marker is outside the supported profile.</summary>
    UnsupportedEncoding,
    /// <summary>The component layout or subsampling is outside the supported profile.</summary>
    UnsupportedSampling,
    /// <summary>One or both dimensions are not aligned to a full MCU.</summary>
    ImperfectTransform,
    /// <summary>The color markers do not establish the supported YCbCr interpretation.</summary>
    AmbiguousColor,
    /// <summary>A metadata segment has an unsupported identifier, layout, or location.</summary>
    UnsupportedMetadata,
    /// <summary>The ICC chunks have invalid or incomplete packaging.</summary>
    InvalidIcc,
    /// <summary>A configured resource limit was exceeded.</summary>
    ResourceLimitExceeded,
}

/// <summary>Reports a sanitized JPEG data, profile, or resource failure.</summary>
public sealed class JpegRotationException : IOException
{
    internal JpegRotationException(JpegRotationError reason) : base(reason switch
    {
        JpegRotationError.InvalidJpeg => "The input must be one complete, well-formed JPEG image.",
        JpegRotationError.UnsupportedEncoding => "Use a supported 8-bit Huffman baseline or progressive JPEG.",
        JpegRotationError.UnsupportedSampling => "Use three ordered YCbCr components with supported sampling.",
        JpegRotationError.ImperfectTransform => "Both JPEG dimensions must be multiples of the MCU dimensions.",
        JpegRotationError.AmbiguousColor => "The color markers must be consistent with YCbCr.",
        JpegRotationError.UnsupportedMetadata => "The JPEG uses an unsupported metadata segment or placement.",
        JpegRotationError.InvalidIcc => "ICC profile chunks must form one complete, ordered sequence.",
        JpegRotationError.ResourceLimitExceeded => "The JPEG exceeds a configured rotation resource limit.",
        _ => "JPEG rotation failed.",
    }) => Reason = reason;

    /// <summary>Gets the machine-readable reason for refusal.</summary>
    public JpegRotationError Reason { get; }
}
