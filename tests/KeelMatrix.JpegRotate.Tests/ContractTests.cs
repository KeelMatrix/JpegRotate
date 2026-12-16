namespace KeelMatrix.JpegRotate.Tests;

public sealed class ContractTests
{
    [Fact]
    public void MissingImageIsInvalidJpeg()
    {
        var error = Assert.Throws<JpegRotationException>(
            () => JpegRotator.Rotate(default, JpegRotation.Clockwise90));
        Assert.Equal(JpegRotationError.InvalidJpeg, error.Reason);
    }
}
