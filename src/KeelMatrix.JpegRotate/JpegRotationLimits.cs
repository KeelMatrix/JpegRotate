namespace KeelMatrix.JpegRotate;

/// <summary>Per-call resource limits. Each setting accepts a positive value up to its default.</summary>
public sealed record JpegRotationLimits
{
    internal static JpegRotationLimits Default { get; } = new();

    /// <summary>Initializes a new instance with the default limits.</summary>
    public JpegRotationLimits() { }

    /// <summary>Gets or initializes the maximum source length in bytes.
    /// The default and hard maximum are 33554432.</summary>
    public int MaxInputBytes { get; init; } = 33_554_432;

    /// <summary>Gets or initializes the maximum returned JPEG length in bytes.
    /// The default and hard maximum are 67108864.</summary>
    public int MaxOutputBytes { get; init; } = 67_108_864;

    /// <summary>Gets or initializes the maximum product of frame width and height.
    /// The default and hard maximum are 16777216.</summary>
    public int MaxPixels { get; init; } = 16_777_216;

    /// <summary>Gets or initializes the maximum width or height.
    /// The default and hard maximum are 16384.</summary>
    public int MaxDimension { get; init; } = 16_384;

    /// <summary>Gets or initializes the maximum number of coefficient blocks across all components.
    /// The default and hard maximum are 786432.</summary>
    public int MaxCoefficientBlocks { get; init; } = 786_432;

    /// <summary>Gets or initializes the maximum prefix length through the first scan header.
    /// The default and hard maximum are 8388608.</summary>
    public int MaxHeaderBytes { get; init; } = 8_388_608;

    /// <summary>Gets or initializes the maximum combined ICC profile bytes.
    /// The default and hard maximum are 4194304.</summary>
    public int MaxIccBytes { get; init; } = 4_194_304;

    /// <summary>Gets or initializes the maximum number of non-restart markers.
    /// The default and hard maximum are 4096.</summary>
    public int MaxMarkers { get; init; } = 4_096;

    /// <summary>Gets or initializes the maximum number of scan headers.
    /// The default and hard maximum are 128.</summary>
    public int MaxScans { get; init; } = 128;

    /// <summary>Gets or initializes the maximum estimated working bytes per call.
    /// The default and hard maximum are 536870912.</summary>
    public int MaxEstimatedWorkingBytes { get; init; } = 536_870_912;

    internal void Validate()
    {
        ValidateLimit(MaxInputBytes, Default.MaxInputBytes, nameof(MaxInputBytes));
        ValidateLimit(MaxOutputBytes, Default.MaxOutputBytes, nameof(MaxOutputBytes));
        ValidateLimit(MaxPixels, Default.MaxPixels, nameof(MaxPixels));
        ValidateLimit(MaxDimension, Default.MaxDimension, nameof(MaxDimension));
        ValidateLimit(MaxCoefficientBlocks, Default.MaxCoefficientBlocks, nameof(MaxCoefficientBlocks));
        ValidateLimit(MaxHeaderBytes, Default.MaxHeaderBytes, nameof(MaxHeaderBytes));
        ValidateLimit(MaxIccBytes, Default.MaxIccBytes, nameof(MaxIccBytes));
        ValidateLimit(MaxMarkers, Default.MaxMarkers, nameof(MaxMarkers));
        ValidateLimit(MaxScans, Default.MaxScans, nameof(MaxScans));
        ValidateLimit(MaxEstimatedWorkingBytes, Default.MaxEstimatedWorkingBytes, nameof(MaxEstimatedWorkingBytes));
    }

    private static void ValidateLimit(int value, int maximum, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum, name);
    }
}
