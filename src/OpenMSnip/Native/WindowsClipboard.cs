namespace OpenMSnip.Native;

/// <summary>The clipboard of Windows, including the formats that the framework does not know.</summary>
sealed class WindowsClipboard : IRawClipboard
{
    const uint EnhancedMetafile = 14, Movable = 2;

    public uint Version => Win32.GetClipboardSequenceNumber();
    public uint Format(string name) => Win32.RegisterClipboardFormatW(name);

    /// <summary>
    /// What is written belongs to a window, and other programs send messages to it when they replace the content. A thread of
    /// its own answers them, so that a busy window of the app never holds up another program.
    /// </summary>
    static readonly Lazy<nint> s_window = new(() =>
    {
        nint window = 0;
        using var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            window = Win32.CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, parent: -3, 0, 0, 0);
            ready.Set();
            Answer();
        }) { IsBackground = true, Name = "Clipboard" }.Start();
        ready.Wait();
        return window;
    });

    static unsafe void Answer()
    {
        Win32.MSG message;
        while (Win32.GetMessageW(&message, 0, 0, 0) > 0) { }
    }

    public bool Use(Action<IClipboardContent> action)
    {
        for (int i = 0; Win32.OpenClipboard(s_window.Value) == 0; i++)
        {
            if (i == 25) return false;
            Thread.Sleep(10);
        }
        try { action(new Content()); return true; }
        finally { Win32.CloseClipboard(); }
    }

    sealed class Content : IClipboardContent
    {
        public int Owner => Win32.GetClipboardOwner() is var w and not 0 && Win32.GetWindowThreadProcessId(w, out uint process) != 0 ? (int)process : 0;

        public IReadOnlyList<uint> Formats
        {
            get
            {
                var formats = new List<uint>();
                for (uint f = Win32.EnumClipboardFormats(0); f != 0; f = Win32.EnumClipboardFormats(f)) formats.Add(f);
                return formats;
            }
        }

        /// <summary>Bitmaps, palettes and private objects are handles that mean nothing outside. Windows makes the bitmap from the picture data again.</summary>
        static bool IsHandle(uint format) => format is 2 or 3 or 9 or (>= 0x80 and <= 0x8F) or (>= 0x200 and <= 0x3FF);

        public unsafe bool TryRead(uint format, long limit, out byte[]? data)
        {
            data = null;
            // The program that owns the content may have to produce it first. One that hangs would keep the clipboard closed for everyone.
            if (IsHandle(format) || Win32.IsHungAppWindow(Win32.GetClipboardOwner()) != 0) return true;
            nint handle = Win32.GetClipboardData(format);
            if (handle == 0) return true;
            long size = format == EnhancedMetafile ? Win32.GetEnhMetaFileBits(handle, 0, null) : (long)Win32.GlobalSize(handle);
            if (size > limit) return false;
            var bytes = new byte[size];
            if (format == EnhancedMetafile) { fixed (byte* p = bytes) data = Win32.GetEnhMetaFileBits(handle, (uint)size, p) == size ? bytes : null; return true; }
            if (Win32.GlobalLock(handle) is var source && source is null) return true;
            new ReadOnlySpan<byte>(source, (int)size).CopyTo(bytes);
            Win32.GlobalUnlock(handle);
            data = bytes;
            return true;
        }

        public void Replace(IReadOnlyList<ClipboardItem> items)
        {
            Win32.EmptyClipboard();
            foreach (var (format, data) in items)
            {
                bool metafile = format == EnhancedMetafile;
                nint handle = metafile ? Metafile(data) : Memory(data);
                // The clipboard owns the memory only when it took it.
                if (handle == 0 || Win32.SetClipboardData(format, handle) != 0) continue;
                if (metafile) Win32.DeleteEnhMetaFile(handle); else Win32.GlobalFree(handle);
            }
        }

        static unsafe nint Metafile(byte[] data) { fixed (byte* p = data) return Win32.SetEnhMetaFileBits((uint)data.Length, p); }

        static unsafe nint Memory(byte[] data)
        {
            nint handle = Win32.GlobalAlloc(Movable, (nuint)Math.Max(1, data.Length));
            if (handle == 0) return 0;
            data.CopyTo(new Span<byte>(Win32.GlobalLock(handle), data.Length));
            Win32.GlobalUnlock(handle);
            return handle;
        }
    }
}
