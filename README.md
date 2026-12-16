# KeelMatrix.JpegRotate

![Status: Unreleased](https://img.shields.io/badge/Status-Unreleased-yellow)

Rotate supported JPEGs by 90, 180 or 270 degrees without re-quantizing their DCT coefficients.

> [!IMPORTANT]
> This project is currently under active development and has not yet
> been released. The NuGet package is not available at this time.
> Installation instructions are provided in anticipation of the first
> public release.

The managed .NET 10 library accepts one complete 8-bit Huffman baseline or progressive YCbCr JPEG with ordered component IDs 1, 2, 3. It supports 4:4:4, horizontal and vertical 4:2:2, and 4:2:0. Both dimensions must be multiples of the minimum coded unit (MCU). The rotation uses encoded raster coordinates and ignores Exif orientation. JPEGs outside the supported profile are refused.

<a name="package-installation"></a>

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

The library also supports `HalfTurn` and `Clockwise270`. The result includes the output dimensions, sampling and whether an ICC profile was preserved. The returned array belongs to the caller. Keep the caller-owned source stable during the synchronous operation. Each concurrent call uses its own resources.

## Supported profile

| Luma sampling | Required width multiple | Required height multiple |
| --- | ---: | ---: |
| 4:4:4 | 8 | 8 |
| Horizontal 4:2:2 | 16 | 8 |
| Vertical 4:2:2 | 8 | 16 |
| 4:2:0 | 16 | 16 |

The input must end at EOI. Baseline uses one interleaved scan. Progressive images may use up to 128 scans. Quantization tables must be 8-bit, nonzero and defined once before the first scan. Scan components follow frame order. Baseline Huffman destinations are 0 and 1, and progressive destinations are 0 through 3. Each scan and restart interval must end at its coded boundary with valid padding. Huffman table and restart interval definitions must precede a scan. The library checks the complete image and treats codec warnings as errors. Grayscale, RGB, CMYK, arithmetic and lossless JPEG encodings, multiple images, extension markers and partial MCUs are outside the profile.

The library permutes quantized DCT coefficients and transposes sampling and quantization tables where required. Applying the inverse transform recovers the original quantized coefficients and tables. Compressed bytes and the exact pixels produced by an independent decoder can differ.

A JFIF 1.00–1.02 marker may provide density with unit 0, 1 or 2 and positive unsigned 16-bit values. Quarter-turns swap the two density values. The output has JFIF 1.01 and uses unit 0 and density 1:1 when no JFIF was supplied. A single Adobe YCbCr marker is accepted, and its color interpretation is represented by the output JFIF. Recognized Exif, standard and extended XMP, APP13, comments and embedded JFIF thumbnails are discarded. Metadata must precede the first scan. Unknown application markers and layouts are refused.

ICC APP2 chunks must form a complete, ordered sequence before the first scan. The chunk payloads are preserved byte for byte. Admission checks the ICC packaging. Profile meaning, trust and privacy require separate evaluation.

## Limits and errors

Use a `JpegRotationLimits` object initializer to lower any per-call limit.

| Property | Default and maximum |
| --- | ---: |
| `MaxInputBytes` | 33,554,432 |
| `MaxOutputBytes` | 67,108,864 |
| `MaxPixels` | 16,777,216 |
| `MaxDimension` | 16,384 |
| `MaxCoefficientBlocks` | 786,432 |
| `MaxHeaderBytes` | 8,388,608 |
| `MaxIccBytes` | 4,194,304 |
| `MaxMarkers` | 4,096 |
| `MaxScans` | 128 |
| `MaxEstimatedWorkingBytes` | 536,870,912 |

The working-size estimate is 8 MiB plus input length, twice the selected output cap, 384 bytes per coefficient block, twice the header length through the first SOS, and twice the ICC payload length. It controls admission before coefficient allocation. Process memory and cumulative managed allocations can differ from this estimate. Output can be larger than input, especially when converting from progressive JPEG.

Invalid options or angles throw `ArgumentOutOfRangeException`. A pre-cancelled token is checked before the source. Cancellation is checked while traversing the image, between component block rows, and before and after codec phases. Cancellation inside an opaque codec phase can take effect after that phase returns. Observed cancellation throws `OperationCanceledException` with the supplied token.

`JpegRotationException.Reason` identifies malformed input (`InvalidJpeg`), an unsupported encoding or sampling (`UnsupportedEncoding`, `UnsupportedSampling`), incomplete MCU alignment (`ImperfectTransform`), ambiguous color (`AmbiguousColor`), unsupported metadata (`UnsupportedMetadata`), malformed ICC packaging (`InvalidIcc`) or a resource limit (`ResourceLimitExceeded`). Failure and cancellation return no partial result.

## Troubleshooting

- For `ImperfectTransform`, check the dimensions against the sampling table. Choose an MCU-aligned source or crop it separately if changing the image is acceptable.
- For `InvalidJpeg`, obtain a complete export from the source application. For an unsupported encoding or sampling, check the supported profile or export a compatible YCbCr JPEG.
- For `ResourceLimitExceeded`, check any limits you lowered and restore the default for the relevant limit when your host budget permits. If defaults still refuse the image, use a smaller input or another tool.

## Runtime and privacy

The library targets .NET 10 and uses BitMiracle.LibJpeg.NET 1.5.324. The qualification matrix targets Debian 13 x64, Windows 11 x64 and macOS 15 arm64. The library does no file I/O, process execution, network access or telemetry. Exceptions omit input bytes and metadata. Use the [security policy](https://github.com/KeelMatrix/JpegRotate/blob/main/SECURITY.md) for private vulnerability reporting and supported versions. For ordinary bugs, use [GitHub Issues](https://github.com/KeelMatrix/JpegRotate/issues). See [third-party notices](https://github.com/KeelMatrix/JpegRotate/blob/main/THIRD-PARTY-NOTICES.md).

## Documentation

See the [runnable sample](samples/Rotate/README.md) and the [development and fixture guide](docs/Development.md).
