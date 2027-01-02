using System.Runtime.InteropServices;

namespace Luma.Core;

// ABI subset from libmpv client.h v2. Event data is borrowed until the next
// mpv_wait_event call, so copy any data exposed to the UI immediately.
internal static unsafe partial class MpvNative
{
    private const string Library = "libmpv-2.dll";

    static MpvNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(MpvNative).Assembly, (name, _, _) =>
            name != Library ? 0 : OperatingSystem.IsWindows()
                ? MpvDistribution.LoadWindows()
                : NativeLibrary.Load("libmpv.so.2"));
    }

    [LibraryImport(Library)]
    internal static partial nint mpv_create();

    [LibraryImport(Library)]
    internal static partial int mpv_initialize(nint ctx);

    [LibraryImport(Library)]
    internal static partial void mpv_terminate_destroy(nint ctx);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_set_option_string(nint ctx, string name, string value);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_observe_property(nint ctx, ulong id, string name, Format format);

    [LibraryImport(Library)]
    internal static partial int mpv_unobserve_property(nint ctx, ulong id);

    [LibraryImport(Library)]
    internal static partial Event* mpv_wait_event(nint ctx, double timeout);

    [LibraryImport(Library)]
    private static partial int mpv_command_async(nint ctx, ulong id, nint* args);

    [LibraryImport(Library)]
    private static partial nint mpv_error_string(int error);

    internal static string Text(nint address) => Marshal.PtrToStringUTF8(address) ?? "";
    internal static string ErrorText(int error) => Text(mpv_error_string(error));

    // Separate arguments prevent command parsing, interpolation or quoting
    // problems with paths that contain spaces, punctuation or Unicode.
    internal static int Command(nint ctx, ulong id, string[] args)
    {
        nint* argv = stackalloc nint[args.Length + 1];
        int count = 0;
        try
        {
            for (; count < args.Length; count++)
                argv[count] = Marshal.StringToCoTaskMemUTF8(args[count]);
            argv[count] = 0;
            return mpv_command_async(ctx, id, argv);
        }
        finally
        {
            for (int i = 0; i < count; i++)
                Marshal.FreeCoTaskMem(argv[i]);
        }
    }

    internal enum EventId
    {
        None = 0, Shutdown = 1, CommandReply = 5, StartFile = 6, EndFile = 7,
        FileLoaded = 8, Seek = 20, PlaybackRestart = 21, PropertyChange = 22, QueueOverflow = 24
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Event
    {
        internal EventId Id;
        internal int Error;
        internal ulong UserData;
        internal void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EndFile
    {
        internal int Reason;
        internal int Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Property
    {
        internal nint Name;
        internal Format Format;
        internal Node* Data;
    }

    internal enum Format
    {
        String = 1, Flag = 3, Int64 = 4, Double = 5, Node = 6, Array = 7, Map = 8, ByteArray = 9
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByteArray
    {
        internal byte* Data;
        internal nuint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NodeList
    {
        internal int Count;
        internal Node* Values;
        internal nint* Keys;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal readonly struct Node
    {
        [FieldOffset(0)] private readonly long _integer;
        [FieldOffset(0)] private readonly double _real;
        [FieldOffset(0)] private readonly int _flag;
        [FieldOffset(0)] private readonly nint _string;
        [FieldOffset(0)] private readonly NodeList* _list;
        [FieldOffset(0)] private readonly ByteArray* _bytes;
        [FieldOffset(8)] private readonly Format _format;

        internal bool Flag => _format == Format.Flag && _flag != 0;
        internal string String => _format == Format.String ? Text(_string) : "";
        internal bool IsNumber => _format is Format.Double or Format.Int64;
        internal ReadOnlySpan<byte> Bytes => _format == Format.ByteArray && _bytes != null &&
            _bytes->Data != null && _bytes->Size <= int.MaxValue ? new(_bytes->Data, (int)_bytes->Size) : [];
        internal double Number => _format == Format.Double ? _real : _format == Format.Int64 ? _integer : 0;

        internal ReadOnlySpan<Node> Items => _format == Format.Array && _list != null
            ? new ReadOnlySpan<Node>(_list->Values, _list->Count) : [];

        internal Node this[string key]
        {
            get
            {
                if (_format == Format.Map && _list != null)
                    for (int i = 0; i < _list->Count; i++)
                        if (Text(_list->Keys[i]) == key)
                            return _list->Values[i];
                return default;
            }
        }
    }
}
