using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Luma.Core;

/// <summary>Optional Windows shell integration shared by both desktop players.</summary>
public static class ShellMedia
{
    /// <summary>Call on the window's UI thread. Editable tags live on the Details tab.</summary>
    public static bool ShowProperties(nint owner, string path)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            if (LocalFile(path) is not { } file) return false;
            const uint invokeIdList = 0x0c, noErrorUi = 0x400;
            var request = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(), Mask = invokeIdList | noErrorUi,
                Window = owner, Verb = "properties", File = file, Show = 1
            };
            return ShellExecuteExW(ref request);
        }
        catch (Exception) { return false; }
    }

    /// <summary>Read an actual shell thumbnail off the UI thread, never the file-type icon.</summary>
    public static Task<byte[]?> ArtworkAsync(string path) => Task.Run(() =>
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            return LocalFile(path) is { } file ? ReadThumbnail(file) : null;
        }
        catch (Exception) { return null; }
    });

    private static string? LocalFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
        var file = Path.GetFullPath(path);
        var root = Path.GetPathRoot(file);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':') return null;
        var type = new DriveInfo(root).DriveType;
        if (type is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram)) return null;
        return File.Exists(file) ? file : null;
    }

    [SupportedOSPlatform("windows")]
    private static byte[]? ReadThumbnail(string file)
    {
        const uint thumbnailOnly = 0x08;
        if (CoInitializeEx(0, 0) < 0) return null; // MTA worker
        IShellItemImageFactory? factory = null;
        nint bitmap = 0;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(file, 0, in iid, out factory) < 0 || factory is null) return null;
            if (factory.GetImage(new Size(512, 512), thumbnailOnly, out bitmap) < 0 || bitmap == 0) return null;
            return EncodeBitmap(bitmap);
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
            CoUninitialize();
        }
    }

    // Copy into a padded 24-bit bottom-up BMP so either framework can decode the same
    // bytes after all GDI handles are released. A 24-bit DIB has no palette or alpha.
    private static unsafe byte[]? EncodeBitmap(nint bitmap)
    {
        if (GetObjectW(bitmap, sizeof(Bitmap), out var source) != sizeof(Bitmap) ||
            source.Width is <= 0 or > 1024 || source.Height is <= 0 or > 1024) return null;

        const int pixels = 14 + 40; // BITMAPFILEHEADER + BITMAPINFOHEADER
        int stride = (source.Width * 3 + 3) & ~3;
        byte[] data = new byte[pixels + stride * source.Height];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(2), data.Length);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(10), pixels);
        var header = new BitmapInfoHeader
        {
            Size = sizeof(BitmapInfoHeader), Width = source.Width, Height = source.Height,
            Planes = 1, BitCount = 24, ImageSize = data.Length - pixels
        };
        nint dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            fixed (byte* buffer = data)
            {
                if (GetDIBits(dc, bitmap, 0, source.Height, buffer + pixels, ref header, 0) != source.Height)
                    return null;
            }
            MemoryMarshal.Write(data.AsSpan(14), in header);
            return data;
        }
        finally { ReleaseDC(0, dc); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public nint Window;
        public string Verb, File;
        public nint Parameters, Directory;
        public int Show;
        public nint Instance, IdList, ClassName, ClassKey;
        public uint HotKey;
        public nint Icon, Process;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size(int width, int height)
    {
        public int Width = width, Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPerPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, ImageSize, XResolution, YResolution, Colors, Important;
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size size, uint flags, out nint bitmap);
    }

    [DllImport("shell32", ExactSpelling = true)]
    private static extern bool ShellExecuteExW(ref ShellExecuteInfo request);
    [DllImport("shell32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? factory);
    [DllImport("ole32")] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32")] private static extern void CoUninitialize();
    [DllImport("user32")] private static extern nint GetDC(nint window);
    [DllImport("user32")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32", ExactSpelling = true)] private static extern int GetObjectW(nint item, int size, out Bitmap bitmap);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32")] private static extern unsafe int GetDIBits(nint dc, nint bitmap, int start, int lines,
        byte* pixels, ref BitmapInfoHeader header, int usage);
}
