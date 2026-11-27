using System.Buffers.Binary;
using System.IO.Compression;

namespace Grove.Core.Tests;

public class ShellIconsTests
{
    [Theory]
    [InlineData("notes.txt")]
    [InlineData("App.sln")]
    [InlineData("App.slnx")]
    public void Saves_the_shell_icon_as_a_valid_png(string fileName)
    {
        using var temp = new TempDir();
        var file = temp.File(fileName, "x");
        var png = temp.Combine("icon.png");

        var error = ShellIcons.TrySaveAsPng(file, png);

        Assert.Null(error);
        var (width, height, pixels) = DecodePng(File.ReadAllBytes(png));
        Assert.InRange(width, 16, 256);
        Assert.Equal(width, height);
        Assert.Contains(pixels.Where((_, i) => i % 4 == 3), alpha => alpha > 0);
    }

    [Fact]
    public void Png_crc_matches_the_reference_value()
    {
        // CRC-32 of "IEND" with no data, as in every PNG file.
        Assert.Equal(0xAE426082u, Png.Crc32("IEND"u8) ^ 0xFFFFFFFF);
    }

    /// <summary>Checks the signature and every chunk CRC, then inflates IDAT and strips filter bytes.</summary>
    private static (int Width, int Height, byte[] Rgba) DecodePng(byte[] data)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, data[..8]);
        int width = 0, height = 0;
        using var idat = new MemoryStream();
        var offset = 8;
        while (offset < data.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset));
            var type = System.Text.Encoding.ASCII.GetString(data, offset + 4, 4);
            var body = data.AsSpan(offset + 8, length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 8 + length));
            Assert.Equal(crc, Png.Crc32(body, Png.Crc32(data.AsSpan(offset + 4, 4))) ^ 0xFFFFFFFF);
            if (type == "IHDR")
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(body);
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                Assert.Equal(8, body[8]);
                Assert.Equal(6, body[9]);
            }
            else if (type == "IDAT")
            {
                idat.Write(body);
            }

            offset += 12 + length;
        }

        idat.Position = 0;
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        {
            zlib.CopyTo(inflated);
        }

        var raw = inflated.ToArray();
        Assert.Equal(height * ((width * 4) + 1), raw.Length);
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(0, raw[y * ((width * 4) + 1)]);
            Array.Copy(raw, (y * ((width * 4) + 1)) + 1, rgba, y * width * 4, width * 4);
        }

        return (width, height, rgba);
    }
}
