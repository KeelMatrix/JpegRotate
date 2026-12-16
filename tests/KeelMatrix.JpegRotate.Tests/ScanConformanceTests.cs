using static KeelMatrix.JpegRotate.Tests.MetadataTests;

namespace KeelMatrix.JpegRotate.Tests;

public sealed class ScanConformanceTests
{
    private static readonly byte[] Dc0 = Huffman(0);
    private static readonly byte[] Ac0 = Huffman(0x10);
    private static readonly byte[] AllComponents = [1, 0, 2, 0, 3, 0];
    private static readonly byte[] Eoi = [0xff, 0xd9];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChecksTableDefinitionsEvenBeforeTheFrame(bool progressive)
    {
        var scan = progressive ? Scan(AllComponents, 0, 0, 0) : Scan(AllComponents, 0, 63, 0);
        byte[] entropy = progressive ? [0x1f] : [0x03];
        var header = Header(progressive, 1, Dc0, Ac0);
        var beforeFrame = Header(progressive, 1);
        var frame = beforeFrame.AsSpan().IndexOf([(byte)0xff, (byte)(progressive ? 0xc2 : 0xc0)]);
        var wellFormed = new byte[][] { Huffman(1), Huffman(0x11), Huffman(2), Huffman(0x13) };
        for (var index = 0; index < wellFormed.Length; index++)
        {
            if (progressive || index < 2)
            {
                Rotates([.. beforeFrame[..frame], .. Dc0, .. Ac0, .. wellFormed[index],
                    .. beforeFrame[frame..], .. scan, .. entropy, .. Eoi]);
            }
            else
            {
                Refuses([.. beforeFrame[..frame], .. wellFormed[index], .. header[frame..], .. scan, .. entropy, .. Eoi]);
            }
        }

        foreach (var invalid in new[] { Huffman(4), Huffman(0x20), Huffman(1, 12), Huffman(0x11, 0x0b) })
        {
            Refuses([.. header, .. invalid, .. scan, .. entropy, .. Eoi]);
            Refuses([.. header[..frame], .. invalid, .. header[frame..], .. scan, .. entropy, .. Eoi]);
        }

        if (!progressive)
        {
            Refuses([.. header, .. Huffman(0x11, 0x10), .. scan, .. entropy, .. Eoi]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChecksScanSelectorsAndKeepsSeparateQuantizerDestinations(bool progressive)
    {
        var last = (byte)(progressive ? 0 : 63);
        byte[] entropy = progressive ? [0x1f] : [0x03];
        var header = Header(progressive, 1, Huffman(1), Huffman(0x11));
        Rotates([.. header, .. Scan([1, 0x11, 2, 0x11, 3, 0x11], 0, last, 0), .. entropy, .. Eoi]);
        foreach (var selectors in new byte[][]
                 {
                     [1, 0x11, 3, 0x11, 2, 0x11], [1, 0x11, 1, 0x11, 3, 0x11],
                     [1, 0x11, 2, 0x11, 4, 0x11], [1, 0x41, 2, 0x11, 3, 0x11],
                     [1, 0x01, 2, 0x11, 3, 0x11],
                 })
        {
            Refuses([.. header, .. Scan(selectors, 0, last, 0), .. entropy, .. Eoi]);
        }

        var missingComponent = new byte[] { 1, 0x11, 3, 0x11 };
        Refuses([.. header, .. Scan(missingComponent, 0, last, 0), 0x3f, .. Eoi],
            progressive ? JpegRotationError.InvalidJpeg : JpegRotationError.UnsupportedEncoding);

        var otherTables = Header(progressive, 1, Huffman(2), Huffman(0x13));
        byte[] upper = [.. otherTables, .. Scan([1, 0x23, 2, 0x23, 3, 0x23], 0, last, 0), .. entropy, .. Eoi];
        if (progressive)
        {
            Rotates(upper);
            Rotates([.. upper[..^2], .. Scan([1, 0x03], 1, 63, 0), 0x7f, .. Eoi]);
        }
        else
        {
            Refuses(upper);
            Refuses([.. header, .. Scan([1, 0x10, 2, 0x11, 3, 0x11], 0, 63, 0), 0x03, .. Eoi]);
        }
    }

    [Fact]
    public void ChecksProgressiveSubsetsRefinementsAndInterScanDefinitions()
    {
        byte[] dc = [.. Header(true, 1, Dc0),
            .. Scan([1, 0, 3, 0], 0, 0, 1), 0x3f, .. Scan([2, 0], 0, 0, 1), 0x7f];
        byte[] ac = [.. Huffman(0x13), .. Dri(0), .. Scan([1, 0x03], 1, 63, 0), 0x7f];
        byte[] refine = [.. Scan(AllComponents, 0, 0, 0x10), 0xff, 0x00];
        Rotates([.. dc, .. ac, .. refine, 0xff, .. Eoi]);
        Refuses([.. dc, .. Scan([1, 0x03], 1, 63, 0), 0x7f, .. Eoi]);
        Refuses([.. dc, .. Scan([2, 0, 1, 0], 0, 0, 0x10), 0x3f, .. Eoi]);
        Refuses([.. dc, .. Scan(AllComponents, 0, 0, 0), 0x1f, .. Eoi]);
        Refuses([.. dc, .. Scan(AllComponents, 0, 0, 0x20), 0x1f, .. Eoi]);
        Refuses([.. dc, .. Huffman(0x13), .. Scan([1, 0x03, 2, 0x03], 1, 63, 0), 0x3f, .. Eoi]);
        Refuses([.. dc, .. ac, .. refine, 0xff, 0, .. Eoi]);
        Refuses([.. dc, .. ac[..^1], 0x7e, .. refine, .. Eoi]);
        Refuses([.. dc, .. ac, 0, .. refine, .. Eoi]);

        // Two one-component MCUs. The end-of-band run cannot cross a restart or the end of the scan.
        byte[] dcPair = [.. Header(true, 2, Dc0), .. Scan(AllComponents, 0, 0, 0), 0x03];
        byte[] acPair = [.. Huffman(0x10, 0x10), .. Scan([1, 0], 1, 63, 0)];
        Rotates([.. dcPair, .. acPair, 0x3f, .. Eoi]);
        Refuses([.. dcPair, .. acPair, 0x7f, .. Eoi]);
        Refuses([.. dcPair, .. Dri(1), .. acPair, 0x3f, 0xff, 0xd0, 0x3f, .. Eoi]);
    }

    [Theory]
    [InlineData(false, 0x03, 0x02)]
    [InlineData(true, 0x1f, 0x1e)]
    public void ChecksPaddingExtraBytesAndOrphanTables(bool progressive, byte padding, byte badPadding)
    {
        byte[] start = [.. Header(progressive, 1, Dc0, Ac0), .. Scan(AllComponents, 0, progressive ? (byte)0 : (byte)63, 0)];
        Rotates([.. start, padding, 0xff, .. Eoi]);
        Refuses([.. start, badPadding, .. Eoi]);
        foreach (var suffix in new byte[][] { [0], [0xff, 0], [0xff, 0xff, 0], [0xff, 0xd0], Dc0, Dri(0), [.. Dri(1), .. Ac0] })
        {
            Refuses([.. start, padding, .. suffix, 0xff, .. Eoi]);
        }
    }

    [Theory]
    [InlineData(false, 0x03, 0x0f)]
    [InlineData(true, 0x1f, 0x03)]
    public void ChecksRestartBoundariesAndResets(bool progressive, byte oneMcu, byte twoMcusTail)
    {
        var scan = Scan(AllComponents, 0, progressive ? (byte)0 : (byte)63, 0);
        byte[] partial = [.. Header(progressive, 3, Dc0, Ac0), .. Dri(2), .. scan];
        byte[] firstInterval = progressive ? [twoMcusTail] : [0, twoMcusTail];
        if (!progressive)
        {
            Rotates([.. partial, .. firstInterval, 0xff, 0xff, 0xd0, oneMcu, .. Eoi]);
        }
        Refuses([.. partial, .. firstInterval, 0xff, 0xd1, oneMcu, .. Eoi]);
        Refuses([.. partial, .. firstInterval, oneMcu, .. Eoi]);
        Refuses([.. partial, .. firstInterval, 0, 0xff, 0xd0, oneMcu, .. Eoi]);
        Refuses([.. partial, .. firstInterval, 0xff, 0, 0xff, 0xd0, oneMcu, .. Eoi]);
        Refuses([.. partial, .. firstInterval[..^1], (byte)(twoMcusTail ^ 1), 0xff, 0xd0, oneMcu, .. Eoi]);
        Refuses([.. partial, oneMcu, 0xff, 0xd0, .. firstInterval, .. Eoi]);

        byte[] exact = [.. Header(progressive, 2, Dc0, Ac0), .. Dri(1), .. scan, oneMcu, 0xff, 0xd0, oneMcu];
        Refuses([.. exact, 0xff, 0xd1, .. Eoi]);
        if (!progressive)
        {
            Rotates([.. exact, .. Eoi]);
            var wrapped = Enumerable.Range(0, 9).SelectMany(index => new byte[] { oneMcu, 0xff, (byte)(0xd0 + (index & 7)) });
            Rotates([.. Header(false, 10, Dc0, Ac0), .. Dri(1), .. scan, .. wrapped, oneMcu, .. Eoi]);
        }

        if (progressive)
        {
            byte[] dc = [.. Header(true, 2, Dc0, Ac0), .. scan, twoMcusTail];
            byte[] ac = [.. Dri(1), .. Scan([1, 0], 1, 63, 0), 0x7f];
            Rotates([.. dc, .. Dri(1), .. Dri(0), .. Scan([1, 0], 1, 63, 0), 0x3f, .. Eoi]);
            Refuses([.. dc, .. ac, 0xff, 0xd1, 0x7f, .. Eoi]);
        }

        // Eight MCUs end on a byte boundary with either scan type.
        var bytes = new byte[progressive ? 3 : 6];
        byte[] aligned = [.. Header(progressive, 8, Dc0, Ac0), .. scan, .. bytes];
        Rotates([.. aligned, .. Eoi]);
        Refuses([.. aligned, 0, .. Eoi]);
    }

    private static byte[] Header(bool progressive, int mcus, params byte[][] tables) =>
        [0xff, 0xd8, .. Segment(0xdb, [2, .. Enumerable.Repeat((byte)1, 64)]),
            .. Segment(progressive ? (byte)0xc2 : (byte)0xc0, [8, 0, 8, 0, (byte)(8 * mcus), 3, 1, 0x11, 2, 2, 0x11, 2, 3, 0x11, 2]),
            .. tables.SelectMany(table => table)];

    private static byte[] Huffman(byte selector, byte value = 0) => Segment(0xc4, [selector, 1, .. new byte[15], value]);

    private static byte[] Dri(byte interval) => Segment(0xdd, [0, interval]);

    private static byte[] Scan(byte[] selectors, byte first, byte last, byte successive) =>
        Segment(0xda, [(byte)(selectors.Length / 2), .. selectors, first, last, successive]);

    private static void Rotates(byte[] image) =>
        Assert.Equal(8, JpegRotator.Rotate(image, JpegRotation.Clockwise90).Width);

    private static void Refuses(byte[] image, JpegRotationError reason = JpegRotationError.InvalidJpeg) =>
        Assert.Equal(reason, Assert.Throws<JpegRotationException>(
            () => JpegRotator.Rotate(image, JpegRotation.Clockwise90)).Reason);
}
