using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using KeelMatrix.JpegRotate;

switch (args)
{
    case ["symbols", var assemblyFile, var symbolFile, var commit]:
        using (var assembly = new PEReader(File.OpenRead(assemblyFile)))
        using (var symbols = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(symbolFile)))
        {
            var reader = symbols.GetMetadataReader();
            var codeView = assembly.ReadDebugDirectory().Single(item => item.Type == DebugDirectoryEntryType.CodeView);
            var debugHeader = reader.DebugMetadataHeader ?? throw new InvalidDataException("Missing PDB metadata.");
            var id = debugHeader.Id.AsSpan();
            if (assembly.ReadCodeViewDebugDirectoryData(codeView).Guid != new Guid(id[..16]) ||
                codeView.Stamp != System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(id[16..]))
            {
                throw new InvalidDataException("The portable PDB does not match the assembly.");
            }

            var sourceLink = new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A");
            var module = MetadataTokens.EntityHandle(TableIndex.Module, 1);
            var mapping = reader.GetCustomDebugInformation(module).Select(reader.GetCustomDebugInformation)
                .Single(entry => reader.GetGuid(entry.Kind) == sourceLink);
            using var json = JsonDocument.Parse(reader.GetBlobBytes(mapping.Value));
            var mappings = json.RootElement.GetProperty("documents").EnumerateObject().ToArray();
            if (mappings.Length == 0 || mappings.Any(item =>
                    !item.Value.GetString()!.StartsWith(
                        $"https://raw.githubusercontent.com/KeelMatrix/JpegRotate/{commit}/", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException("SourceLink does not map to the candidate commit.");
            }

            Console.WriteLine($"Portable PDB and SourceLink match {commit}.");
        }

        break;

    case ["resource", var input, var expected]:
        var data = File.ReadAllBytes(input);
        var previous = GC.GetTotalAllocatedBytes(precise: true);
        var timer = Stopwatch.StartNew();
        var output = JpegRotator.Rotate(data, JpegRotation.Clockwise90).Data;
        timer.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - previous;
        var actual = Convert.ToHexString(SHA256.HashData(output));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Resource workload did not match the native reference.");
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            os = RuntimeInformation.OSDescription,
            arch = RuntimeInformation.ProcessArchitecture.ToString(),
            runtime = RuntimeInformation.FrameworkDescription,
            inputBytes = data.Length,
            outputBytes = output.Length,
            elapsedSeconds = timer.Elapsed.TotalSeconds,
            peakWorkingBytes = WorkerMemory.PeakWorkingBytes(),
            cumulativeAllocatedBytes = allocated,
            sha256 = actual,
        }));

        break;

    case ["corpus", var fixtures]:
        var random = new Random(3405);
        int accepted = 0, refused = 0;
        foreach (var file in Directory.GetFiles(fixtures, "*-baseline.jpg")
                     .Concat(Directory.GetFiles(fixtures, "*-progressive.jpg")).Order(StringComparer.Ordinal))
        {
            var seed = File.ReadAllBytes(file);
            for (var index = 0; index < 96; index++)
            {
                var mutated = seed.AsSpan(0, index % 4 == 0 ? random.Next(seed.Length) : seed.Length).ToArray();
                if (mutated.Length > 0)
                {
                    var offset = random.Next(mutated.Length);
                    mutated[offset] ^= (byte)(1 << random.Next(8));
                }

                try
                {
                    var result = JpegRotator.Rotate(mutated, JpegRotation.Clockwise90);
                    if (result.Data.Length < 4 || result.Data[0] != 0xff || result.Data[1] != 0xd8 ||
                        result.Data[^2] != 0xff || result.Data[^1] != 0xd9)
                    {
                        throw new InvalidDataException("Accepted mutation returned an incomplete JPEG.");
                    }

                    accepted++;
                }
                catch (JpegRotationException)
                {
                    refused++;
                }
            }
        }

        if (accepted == 0 || refused == 0 || accepted + refused != 768)
        {
            throw new InvalidDataException("Unexpected mutation corpus coverage.");
        }

        Console.WriteLine($"Mutation corpus: {accepted} accepted, {refused} refused.");
        Console.WriteLine(JsonSerializer.Serialize(new { peakWorkingBytes = WorkerMemory.PeakWorkingBytes() }));
        break;

    default:
        throw new ArgumentException("Expected symbols, resource, or corpus mode.");
}

internal static class WorkerMemory
{
    internal static long PeakWorkingBytes()
    {
        if (OperatingSystem.IsMacOS())
        {
            // .NET does not fill Process.PeakWorkingSet64 on macOS.
            const int self = 0;
            if (GetRUsage(self, out var usage) != 0)
            {
                throw new InvalidOperationException($"getrusage failed with errno {Marshal.GetLastPInvokeError()}.");
            }

            return usage.PeakResidentBytes;
        }

        using var process = Process.GetCurrentProcess();
        return process.PeakWorkingSet64;
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "getrusage", SetLastError = true)]
    private static extern int GetRUsage(int who, out DarwinResourceUsage usage);

    // 64-bit Darwin rusage has two 16-byte timevals followed by fourteen 64-bit longs.
    // ru_maxrss is the first long, measured in bytes on Darwin.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct DarwinResourceUsage
    {
        [FieldOffset(32)]
        internal long PeakResidentBytes;
    }
}
