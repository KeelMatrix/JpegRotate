# KeelMatrix.JpegRotate

![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)

Rotate supported JPEGs by 90, 180 or 270 degrees without re-quantizing their DCT coefficients.

> [!IMPORTANT]
> This project is currently under active development and has not yet
> been released. The NuGet package is not available at this time.
> Installation instructions are provided in anticipation of the first
> public release.

`KeelMatrix.JpegRotate` is a managed .NET 10 library for rotating JPEG data in memory. It returns a new baseline JPEG byte array and reports the dimensions, sampling and ICC-preservation status.

## Installation (Coming Soon)

```bash
dotnet add package KeelMatrix.JpegRotate --version 0.1.0
```

## Rotate a JPEG

Use [aligned.jpg](https://github.com/KeelMatrix/JpegRotate/blob/main/samples/Rotate/aligned.jpg) from the sample for a 32×48 input. This example produces a 48×32 baseline JPEG and refuses to overwrite an existing `rotated.jpg`.

```csharp
using KeelMatrix.JpegRotate;

var bytes = File.ReadAllBytes("aligned.jpg");
var result = JpegRotator.Rotate(bytes, JpegRotation.Clockwise90);
using var output = new FileStream("rotated.jpg", FileMode.CreateNew);
output.Write(result.Data);
Console.WriteLine($"{result.Width}x{result.Height}");
```

Use `HalfTurn` for 180° or `Clockwise270` for 270°. The angle is relative to the encoded raster. Exif orientation is ignored.

## Input and output

Use one complete 8-bit Huffman baseline or progressive YCbCr JPEG with 4:4:4, horizontal or vertical 4:2:2, or 4:2:0 sampling. The dimensions must be multiples of the minimum coded unit for the sampling. The library refuses malformed image data, including invalid scan endings, and discards recognized descriptive and orientation metadata. It preserves correctly packaged ICC chunks without interpreting the profile.

Use positive values up to the defaults to lower the per-call limits. See the [supported profile](https://github.com/KeelMatrix/JpegRotate/blob/main/README.md#supported-profile), [limits and errors](https://github.com/KeelMatrix/JpegRotate/blob/main/README.md#limits-and-errors), and [troubleshooting](https://github.com/KeelMatrix/JpegRotate/blob/main/README.md#troubleshooting).

## Runtime and security

The library does no file, network, process or telemetry work. The example handles files on behalf of the caller. Use the [security policy](https://github.com/KeelMatrix/JpegRotate/blob/main/SECURITY.md) for private vulnerability reporting and supported versions. For ordinary bugs, use [GitHub Issues](https://github.com/KeelMatrix/JpegRotate/issues).

See the [runnable sample](https://github.com/KeelMatrix/JpegRotate/tree/main/samples/Rotate), [development and fixture guide](https://github.com/KeelMatrix/JpegRotate/blob/main/docs/Development.md), and [third-party notices](https://github.com/KeelMatrix/JpegRotate/blob/main/THIRD-PARTY-NOTICES.md).
