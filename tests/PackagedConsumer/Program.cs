using KeelMatrix.JpegRotate;

var bytes = File.ReadAllBytes("aligned.jpg");
var before = bytes.ToArray();
foreach (var (angle, width, height) in new[]
         {
             (JpegRotation.Clockwise90, 48, 32),
             (JpegRotation.HalfTurn, 32, 48),
             (JpegRotation.Clockwise270, 48, 32),
         })
{
    var result = JpegRotator.Rotate(bytes, angle);
    if (result.Width != width || result.Height != height || result.Sampling != JpegSampling.Y420 ||
        result.IccProfilePreserved || ReferenceEquals(bytes, result.Data) ||
        result.Data.AsSpan().SequenceEqual(bytes) || !bytes.AsSpan().SequenceEqual(before))
    {
        throw new InvalidDataException($"Unexpected result for rotation {(int)angle}.");
    }

    Console.WriteLine($"{(int)angle}: {width}x{height}, {result.Data.Length} bytes");
}
