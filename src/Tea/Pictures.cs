using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Teahouse;

/// <summary>Pictures that the person shows the others. Only text reaches a model at work, so a picture is a file, and the post says where it is.</summary>
public static partial class Pictures {
    public const int MaxLength = 20 * 1024 * 1024;
    private const uint Dib = 8;
    private const uint Files = 15;
    private const int HeaderLength = 40;

    public static string Folder => Path.Combine(Database.Home, "pictures");

    /// <summary>How a picture stands in a post, on a line of its own.</summary>
    public static string Mark(string path) {
        return $"[picture: {path.Replace('\\', '/')}]";
    }

    /// <summary>
    /// Whoever writes "[picture: some/file.png]" wants to show it, and it may lie in a folder that is gone tomorrow. So it's kept beside the board, and
    /// what isn't a picture on this machine stays the text it is.
    /// </summary>
    /// <param name="made">Gets the files that weren't there before, for somebody who changes their mind.</param>
    public static string TakeIn(string body, string root, List<string>? made = null) {
        return Wishes().Replace(body, match => {
            try {
                if (HasAny(match.Value) || Disk.Patiently(() => Read(match.Groups["path"].Value.Trim(), root), null) is not { } bytes || KindOf(bytes) is null) {
                    return match.Value;
                }

                var path = Save(bytes, out var isNew);
                if (isNew) {
                    made?.Add(path);
                }

                return Mark(path);
            } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
                return match.Value;
            }
        });
    }

    private static byte[]? Read(string name, string root) {
        if (Disk.Local(name, root) is not { } path || new FileInfo(path) is not { Exists: true, Length: > 0 and <= MaxLength and var length }) {
            return null;
        }

        using var bytes = new MemoryStream((int)length);
        return Disk.Read(path, length, piece => bytes.Write(piece)) ? bytes.ToArray() : null;
    }

    /// <summary>Takes away the pictures of this text that nothing else shows. Only what lies beside the board, by its name.</summary>
    public static void Forget(string body, Func<string, bool> isShownElsewhere) {
        foreach (var name in Own(body).Distinct().Where(name => !isShownElsewhere(name))) {
            File.Delete(Path.Combine(Folder, name));
        }
    }

    /// <summary>A post without the long names of its pictures, for a place where one line has to do.</summary>
    public static string Short(string body) {
        return Marks().Replace(body, "[picture]");
    }

    /// <summary>Whether there is a picture in it that lies beside this board. Anybody can write a mark with a folder of their own in it, and that one is text.</summary>
    public static bool HasAny(string body) {
        return Own(body).Any();
    }

    private static IEnumerable<string> Own(string body) {
        var folder = Folder.Replace('\\', '/');
        return Marks().Matches(body).Where(match => match.Groups["folder"].Value.Equals(folder, StringComparison.OrdinalIgnoreCase)).Select(static match => match.Groups["name"].Value);
    }

    /// <summary>Keeps a picture and says where. The same one twice is one file.</summary>
    public static string Save(ReadOnlySpan<byte> bytes) {
        return Save(bytes, out _);
    }

    private static string Save(ReadOnlySpan<byte> bytes, out bool isNew) {
        if (bytes.Length > MaxLength) {
            throw new Refusal($"That picture has {bytes.Length / 1024 / 1024} MB, and {MaxLength / 1024 / 1024} is the most.");
        }

        var ending = KindOf(bytes) ?? throw new Refusal("That isn't a picture that a model can look at. PNG, JPEG, GIF and WebP are.");
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{Convert.ToHexStringLower(SHA256.HashData(bytes))[..16]}.{ending}");
        isNew = !File.Exists(path);
        if (isNew) {
            // Under another name until it is whole: somebody may be told of it at any moment.
            var draft = $"{path}.{Environment.ProcessId}";
            File.WriteAllBytes(draft, bytes);
            File.Move(draft, path, true);
        }

        return path;
    }

    /// <summary>The kind by its first bytes, whatever its name says, or null.</summary>
    public static string? KindOf(ReadOnlySpan<byte> bytes) {
        return bytes switch {
            [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, ..] => "png",
            [0xFF, 0xD8, 0xFF, ..] => "jpg",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => "webp",
            _ => null
        };
    }

    /// <summary>The picture that was copied last, as the bytes of a file. Only called when the person asks for it: what else is on the clipboard is theirs.</summary>
    public static byte[] FromClipboard() {
        if (!OperatingSystem.IsWindows()) {
            throw new Refusal("Pictures from the clipboard work on Windows only, so far.");
        }

        // Another program may be looking at it just now.
        for (var attempt = 0; !OpenClipboard(0); attempt++) {
            if (attempt is 10) {
                throw new Refusal("Another program holds the clipboard. Try again.");
            }

            Thread.Sleep(20);
        }

        try {
            if (Take(RegisterClipboardFormat("PNG")) is { } png && KindOf(png) is "png") {
                return png;
            }

            if (GetClipboardData(Files) is not 0 and var files && FileOf(files) is { } file) {
                return File.ReadAllBytes(file);
            }

            return Take(Dib) is { } dib ? FromDib(dib) : throw new Refusal("There is no picture on the clipboard. Copy one first, for example with Win+Shift+S.");
        } finally {
            CloseClipboard();
        }
    }

    /// <summary>A PNG of what Windows keeps for a copied picture: a header, and rows of blue, green and red from the foot up.</summary>
    public static byte[] FromDib(ReadOnlySpan<byte> dib) {
        static Refusal Strange() {
            return new Refusal("The picture on the clipboard is of a kind that the teahouse can't read. Save it as a PNG and copy the file.");
        }

        if (dib.Length < HeaderLength) {
            throw Strange();
        }

        var header = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(dib[8..]);
        var bits = BinaryPrimitives.ReadInt16LittleEndian(dib[14..]);
        var packing = BinaryPrimitives.ReadInt32LittleEndian(dib[16..]);
        var isFromTop = height < 0;
        height = Math.Abs(height);
        if (header < HeaderLength || width is <= 0 or > 32_767 || height is <= 0 or > 32_767 || bits is not (24 or 32) || packing is not (0 or 3) || packing is 3 && bits is 24) {
            throw Strange();
        }

        // The masks stand behind a short header and inside a long one. Only the usual order is read.
        var start = header + (packing is 3 && header is HeaderLength ? 12 : 0);
        if (packing is 3 && (dib.Length < HeaderLength + 12 || BinaryPrimitives.ReadUInt32LittleEndian(dib[HeaderLength..]) is not 0xFF0000 || BinaryPrimitives.ReadUInt32LittleEndian(dib[(HeaderLength + 8)..]) is not 0xFF)) {
            throw Strange();
        }

        var size = bits / 8;
        var stride = (width * size + 3) & ~3;
        if (dib.Length < start + (long)stride * height) {
            throw Strange();
        }

        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, true)) {
            var line = new byte[1 + width * 3];
            for (var y = 0; y < height; y++) {
                var row = dib.Slice(start + stride * (isFromTop ? y : height - 1 - y), stride);
                for (var x = 0; x < width; x++) {
                    // Screenshots have no alpha, and many programs leave rubbish or zeros in its place.
                    (line[1 + x * 3], line[2 + x * 3], line[3 + x * 3]) = (row[x * size + 2], row[x * size + 1], row[x * size]);
                }

                zip.Write(line);
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        Span<byte> head = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head[4..], height);
        (head[8], head[9]) = (8, 2);
        Chunk(png, "IHDR"u8, head);
        Chunk(png, "IDAT"u8, packed.GetBuffer().AsSpan(0, (int)packed.Length));
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, ReadOnlySpan<byte> name, ReadOnlySpan<byte> bytes) {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, bytes.Length);
        png.Write(number);
        png.Write(name);
        png.Write(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~Sum(Sum(uint.MaxValue, name), bytes));
        png.Write(number);
    }

    private static uint Sum(uint sum, ReadOnlySpan<byte> bytes) {
        foreach (var one in bytes) {
            sum ^= one;
            for (var bit = 0; bit < 8; bit++) {
                sum = (sum & 1) is 0 ? sum >> 1 : sum >> 1 ^ 0xEDB88320;
            }
        }

        return sum;
    }

    private static byte[]? Take(uint format) {
        if (GetClipboardData(format) is not (not 0 and var handle) || GlobalLock(handle) is not (not 0 and var start)) {
            return null;
        }

        try {
            var length = (long)GlobalSize(handle);
            if (length > 512L * 1024 * 1024) {
                throw new Refusal("The picture on the clipboard is too big.");
            }

            var bytes = new byte[length];
            Marshal.Copy(start, bytes, 0, bytes.Length);
            return bytes;
        } finally {
            GlobalUnlock(handle);
        }
    }

    /// <summary>The first of the files that were copied, when it is a picture by its name.</summary>
    private static string? FileOf(nint files) {
        var name = new char[1024];
        var length = DragQueryFile(files, 0, name, (uint)name.Length);
        var path = new string(name, 0, (int)length);
        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" && new FileInfo(path) is { Exists: true, Length: <= MaxLength } ? path : null;
    }

    [GeneratedRegex(@"\[picture: (?<folder>[^\]\n]{1,500}/pictures)/(?<name>[0-9a-f]{16}\.(png|jpg|gif|webp))\]", RegexOptions.ExplicitCapture)]
    private static partial Regex Marks();

    [GeneratedRegex(@"\[picture: (?<path>[^\]\n]{1,500})\]", RegexOptions.ExplicitCapture)]
    private static partial Regex Wishes();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClipboardFormatW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormat(string name);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint handle);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(nint handle);

    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint DragQueryFile(nint files, uint index, [Out] char[] name, uint length);
}
