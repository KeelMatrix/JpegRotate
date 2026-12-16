namespace KeelMatrix.JpegRotate;

/// <summary>A rotation clockwise relative to the encoded JPEG raster.</summary>
public enum JpegRotation
{
    /// <summary>Rotate clockwise by 90 degrees.</summary>
    Clockwise90 = 90,
    /// <summary>Rotate by 180 degrees.</summary>
    HalfTurn = 180,
    /// <summary>Rotate clockwise by 270 degrees.</summary>
    Clockwise270 = 270,
}

/// <summary>Output chroma sampling relative to the luma component.</summary>
public enum JpegSampling
{
    /// <summary>Full chroma resolution in both axes.</summary>
    Y444,
    /// <summary>Half chroma resolution across the width.</summary>
    Y422Horizontal,
    /// <summary>Half chroma resolution across the height.</summary>
    Y422Vertical,
    /// <summary>Half chroma resolution in both axes.</summary>
    Y420,
}

/// <summary>The rotated JPEG and its encoded frame properties.</summary>
public sealed class JpegRotationResult
{
    internal JpegRotationResult(byte[] data, int width, int height, JpegSampling sampling, bool iccProfilePreserved)
    {
        Data = data;
        Width = width;
        Height = height;
        Sampling = sampling;
        IccProfilePreserved = iccProfilePreserved;
    }

    /// <summary>Gets the new caller-owned JPEG byte array.</summary>
    public byte[] Data { get; }
    /// <summary>Gets the output frame width in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets the output frame height in pixels.</summary>
    public int Height { get; }
    /// <summary>Gets the output sampling factors as a named profile.</summary>
    public JpegSampling Sampling { get; }
    /// <summary>Gets true when the input ICC profile was preserved, or false when the input had no ICC profile.</summary>
    public bool IccProfilePreserved { get; }
}
