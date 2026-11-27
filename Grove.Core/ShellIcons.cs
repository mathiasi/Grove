using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Grove.Core;

/// <summary>
/// Saves the icon Explorer shows for a file as a PNG. Runs on its own STA thread, because shell icon
/// handlers (Visual Studio's for .sln/.slnx, for example) only give their real icon to STA callers.
/// </summary>
public static unsafe partial class ShellIcons
{
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiLargeIcon = 0x0;

    /// <summary>Writes <paramref name="filePath"/>'s large shell icon to <paramref name="pngPath"/>.</summary>
    /// <returns>Null on success, otherwise why it failed.</returns>
    public static string? TrySaveAsPng(string filePath, string pngPath)
    {
        string? error = "timed out";
        var thread = new Thread(() => error = Save(filePath, pngPath)) { IsBackground = true, Name = "Grove shell icon" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(10)) ? error : "timed out";
    }

    private static string? Save(string filePath, string pngPath)
    {
        ShFileInfo info = default;
        if (SHGetFileInfoW(filePath, 0, &info, (uint)sizeof(ShFileInfo), ShgfiIcon | ShgfiLargeIcon) == 0 || info.Icon == 0)
        {
            return "SHGetFileInfo returned no icon";
        }

        try
        {
            if (ReadIcon(info.Icon, out var width, out var height) is not { } rgba)
            {
                return "could not read the icon's pixels";
            }

            Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
            File.WriteAllBytes(pngPath, Png.Encode(width, height, rgba));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    /// <summary>The icon as top-down RGBA pixels.</summary>
    private static byte[]? ReadIcon(nint icon, out int width, out int height)
    {
        width = height = 0;
        IconInfo iconInfo;
        if (!GetIconInfo(icon, &iconInfo))
        {
            return null;
        }

        var screen = GetDC(0);
        try
        {
            if (iconInfo.Color == 0)
            {
                return null; // monochrome icon; not worth supporting
            }

            Bitmap bitmap;
            if (GetObjectW(iconInfo.Color, sizeof(Bitmap), &bitmap) == 0)
            {
                return null;
            }

            width = bitmap.Width;
            height = bitmap.Height;
            var pixels = ReadBits(screen, iconInfo.Color, width, height);
            if (pixels is null)
            {
                return null;
            }

            // Old-style icons have no alpha channel; take transparency from the mask instead.
            var hasAlpha = false;
            for (var i = 3; i < pixels.Length && !hasAlpha; i += 4)
            {
                hasAlpha = pixels[i] != 0;
            }

            var mask = hasAlpha || iconInfo.Mask == 0 ? null : ReadBits(screen, iconInfo.Mask, width, height);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); // BGRA → RGBA
                if (!hasAlpha)
                {
                    pixels[i + 3] = mask is null || mask[i] == 0 ? (byte)255 : (byte)0;
                }
            }

            return pixels;
        }
        finally
        {
            _ = ReleaseDC(0, screen);
            if (iconInfo.Color != 0)
            {
                DeleteObject(iconInfo.Color);
            }

            if (iconInfo.Mask != 0)
            {
                DeleteObject(iconInfo.Mask);
            }
        }
    }

    private static byte[]? ReadBits(nint deviceContext, nint bitmap, int width, int height)
    {
        var pixels = new byte[width * height * 4];

        // BITMAPINFOHEADER plus room for a color table, which GetDIBits may write.
        var info = stackalloc byte[40 + (256 * 4)];
        new Span<byte>(info, 40 + (256 * 4)).Clear();
        var header = (BitmapInfoHeader*)info;
        header->Size = 40;
        header->Width = width;
        header->Height = -height; // top-down
        header->Planes = 1;
        header->BitCount = 32;
        fixed (byte* destination = pixels)
        {
            return GetDIBits(deviceContext, bitmap, 0, (uint)height, destination, info, 0) == height ? pixels : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        public fixed char DisplayName[260];
        public fixed char TypeName[80];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfoW(string path, uint fileAttributes, ShFileInfo* info, uint size, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, IconInfo* info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint deviceContext);

    [LibraryImport("gdi32.dll")]
    private static partial int GetObjectW(nint handle, int size, void* buffer);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint deviceContext, nint bitmap, uint start, uint lines, void* bits, void* info, uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);
}

/// <summary>A minimal PNG encoder for 8-bit RGBA images.</summary>
internal static class Png
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(int width, int height, byte[] rgba)
    {
        using var output = new MemoryStream();
        output.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)width);
        WriteBigEndian(header, 4, (uint)height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        WriteChunk(output, "IHDR", header);

        using (var compressed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            {
                var stride = width * 4;
                for (var y = 0; y < height; y++)
                {
                    zlib.WriteByte(0); // filter: none
                    zlib.Write(rgba, y * stride, stride);
                }
            }

            WriteChunk(output, "IDAT", compressed.ToArray());
        }

        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    internal static uint Crc32(ReadOnlySpan<byte> data, uint crc = 0xFFFFFFFF)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)data.Length);
        output.Write(length);

        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        var crc = new byte[4];
        WriteBigEndian(crc, 0, Crc32(data, Crc32(typeBytes)) ^ 0xFFFFFFFF);
        output.Write(crc);
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
