using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CameraToolsXIV.Igcs;

/// <summary>What came of trying to set an add-on's starting values.</summary>
internal enum DofDefaultsResult
{
    /// <summary>The module has neither setting: some other add-on.</summary>
    NotFound,

    /// <summary>Something looked like the settings but not certainly enough to write to.</summary>
    Refused,

    /// <summary>At least one factory default was replaced.</summary>
    Applied,

    /// <summary>Both defaults were already ours, so no value was written.</summary>
    AlreadySet,
}

/// <summary>
/// Gives Parallax DoF starting values that suit FFXIV, in place of its factory ones.
/// </summary>
/// <remarks>
/// <para>
/// Parallax DoF saves its settings nowhere and offers no way to set them, so this writes to
/// them in its memory. Each is a static object that points at its own internal name, which
/// is how it is found; see ADR 0002 for the layout and the evidence behind it. No address or
/// version is assumed: unless both settings are recognised beyond doubt, nothing is written.
/// </para>
/// <para>
/// The reset default is replaced as well as the value. That makes the add-on's own reset
/// return to a usable number, and it records in the add-on itself that this instance has
/// been dealt with, so a user who goes back to the factory value on purpose keeps it even
/// across plugin reloads.
/// </para>
/// <para>
/// Everything is read through ReadProcessMemory, because .NET cannot catch an access
/// violation. The caller must keep the module mapped for the duration. Kept free of Dalamud
/// so the harness can run it on a synthetic module.
/// </para>
/// </remarks>
internal static unsafe class ParallaxDofDefaults
{
    // The add-on's internal names, not the labels it shows ("Blur Radius", "Rangefinder
    // Focus Delta"). Those are in the module too, but the settings do not point at them.
    private const string BlurRadiusName = "MMIGCS_BLUR_RADIUS";
    private const string RangefinderName = "MMIGCS_FOCUS_DELTA_RATIO";

    private const float FactoryBlurRadius = 1f;
    private const float FactoryRangefinder = 0f;

    // One setting object.
    private const int VTableOffset = 0x00;
    private const int NeedsUploadOffset = 0x08;
    private const int ValueOffset = 0x10;
    private const int DefaultOffset = 0x14;
    private const int NameOffset = 0x18;
    private const int CountOffset = 0x20;
    private const int ObjectSize = 0x28;

    private const int HeaderBytes = 0x1000;

    // Parallax DoF's sections are far below both. The limits only stop an unrelated add-on
    // with a huge one from costing a visible hitch.
    private const long MaxWritableSection = 1L << 20;
    private const long MaxReadOnlySection = 16L << 20;

    /// <summary>Runs per connection: one to set the values and one to repair the flag.</summary>
    /// <remarks>
    /// The render thread may clear the needs-upload flag just after we set it, having sent
    /// the old value, which leaves the slider and the shader disagreeing. One upload call is
    /// all that window lasts, so setting the flag again a tick later closes it.
    /// </remarks>
    private const int RunsPerConnection = 2;

    private readonly record struct Block(long Address, byte[] Bytes);

    private readonly record struct Range(long Start, long End);

    /// <summary>Whether a connection is still owed a run, and may have it now.</summary>
    /// <remarks>Never during a session: the aperture must not change under a stack.</remarks>
    public static bool ShouldRun(int completedRuns, bool sessionActive)
        => completedRuns < RunsPerConnection && !sessionActive;

    /// <summary>Sets the starting values in a loaded module, if it is Parallax DoF.</summary>
    /// <param name="module">The module's base address. Must stay mapped throughout.</param>
    /// <param name="detail">Why, for the log.</param>
    public static DofDefaultsResult Apply(nint module, out string detail)
    {
        if (!TryReadSections(module, out var readOnly, out var writable, out var executable, out detail))
        {
            return DofDefaultsResult.Refused;
        }

        var blurNames = FindString(readOnly, BlurRadiusName);
        var rangefinderNames = FindString(readOnly, RangefinderName);
        if (blurNames.Count == 0 && rangefinderNames.Count == 0)
        {
            detail = "no Parallax DoF setting names" + detail;
            return DofDefaultsResult.NotFound;
        }

        var blurs = new List<Block>();
        var rangefinders = new List<Block>();
        foreach (var range in writable)
        {
            if (!TryRead(range.Start, range.End - range.Start, out var bytes))
            {
                detail = "a data section could not be read";
                return DofDefaultsResult.Refused;
            }

            for (var offset = 0; offset + ObjectSize <= bytes.Length; offset += sizeof(long))
            {
                var name = ReadInt64(bytes, offset + NameOffset);
                var matches = blurNames.Contains(name) ? blurs
                    : rangefinderNames.Contains(name) ? rangefinders
                    : null;
                matches?.Add(new Block(range.Start + offset, bytes[offset..(offset + ObjectSize)]));
            }
        }

        if (blurs.Count == 0 && rangefinders.Count == 0)
        {
            detail = "nothing refers to the Parallax DoF setting names" + detail;
            return DofDefaultsResult.NotFound;
        }

        if (blurs.Count != 1 || rangefinders.Count != 1)
        {
            detail = $"expected one of each setting, found {blurs.Count} and {rangefinders.Count}" + detail;
            return DofDefaultsResult.Refused;
        }

        var blur = blurs[0];
        var rangefinder = rangefinders[0];
        var problem =
            Problem(blur, FactoryBlurRadius, ParallaxDofGuidance.BlurRadius, readOnly, executable) is { } b
                ? $"{BlurRadiusName}: {b}"
            : Problem(rangefinder, FactoryRangefinder, ParallaxDofGuidance.RangefinderFocus, readOnly, executable) is { } r
                ? $"{RangefinderName}: {r}"
            : ReadInt64(blur.Bytes, VTableOffset) != ReadInt64(rangefinder.Bytes, VTableOffset)
                ? "the settings are of different types"
            : null;
        if (problem is not null)
        {
            detail = problem;
            return DofDefaultsResult.Refused;
        }

        // Both are certain before either is touched.
        var blurSet = Set(blur.Address, FactoryBlurRadius, ParallaxDofGuidance.BlurRadius);
        var rangefinderSet = Set(rangefinder.Address, FactoryRangefinder, ParallaxDofGuidance.RangefinderFocus);

        detail = $"{BlurRadiusName}: {blurSet}, {RangefinderName}: {rangefinderSet}";
        return blurSet == SetOutcome.AlreadySet && rangefinderSet == SetOutcome.AlreadySet
            ? DofDefaultsResult.AlreadySet
            : DofDefaultsResult.Applied;
    }

    private enum SetOutcome
    {
        AlreadySet,
        ValueSet,
        UserValueKept,
    }

    /// <summary>Claims one setting's default and, if that is new, sets its value.</summary>
    /// <remarks>
    /// The default goes first, as the claim. The value follows only if this call made the
    /// claim and the value is still the factory one, so nothing the user chose is lost. Both
    /// are compare-and-swaps because the add-on edits them from the render thread.
    /// </remarks>
    private static SetOutcome Set(long address, float factory, float recommended)
    {
        var from = BitConverter.SingleToInt32Bits(factory);
        var to = BitConverter.SingleToInt32Bits(recommended);
        var outcome = SetOutcome.AlreadySet;

        if (Interlocked.CompareExchange(ref *(int*)(address + DefaultOffset), to, from) == from)
        {
            outcome = Interlocked.CompareExchange(ref *(int*)(address + ValueOffset), to, from) == from
                ? SetOutcome.ValueSet
                : SetOutcome.UserValueKept;
        }

        // After the value, so an upload that sees the flag sends the new one. One byte: the
        // seven after it are not ours. Harmless when nothing changed, as it only makes the
        // add-on send its current value again.
        Volatile.Write(ref *(byte*)(address + NeedsUploadOffset), 1);
        return outcome;
    }

    /// <summary>Why an object is not the setting it appears to be; null if it is.</summary>
    private static string? Problem(
        Block setting, float factory, float recommended, List<Block> readOnly, List<Range> executable)
    {
        var bytes = setting.Bytes;

        if (!IsVTable(ReadInt64(bytes, VTableOffset), readOnly, executable))
        {
            return "no valid vtable";
        }

        if (bytes[NeedsUploadOffset] > 1)
        {
            return $"unexpected flag {bytes[NeedsUploadOffset]}";
        }

        if (ReadInt64(bytes, CountOffset) != 1)
        {
            return $"unexpected element count {ReadInt64(bytes, CountOffset)}";
        }

        if (!float.IsFinite(BitConverter.Int32BitsToSingle(ReadInt32(bytes, ValueOffset))))
        {
            return "the value is not a finite number";
        }

        var current = ReadInt32(bytes, DefaultOffset);
        if (current != BitConverter.SingleToInt32Bits(factory) &&
            current != BitConverter.SingleToInt32Bits(recommended))
        {
            return FormattableString.Invariant($"unexpected default {BitConverter.Int32BitsToSingle(current)}");
        }

        return IsWritable(setting.Address) ? null : "its memory is not writable";
    }

    private static bool IsVTable(long address, List<Block> readOnly, List<Range> executable)
    {
        if (address % sizeof(long) != 0)
        {
            return false;
        }

        foreach (var block in readOnly)
        {
            var offset = address - block.Address;
            if (offset < 0 || offset + (2 * sizeof(long)) > block.Bytes.Length)
            {
                continue;
            }

            var first = ReadInt64(block.Bytes, (int)offset);
            var second = ReadInt64(block.Bytes, (int)offset + sizeof(long));
            return executable.Exists(r => first >= r.Start && first < r.End)
                && executable.Exists(r => second >= r.Start && second < r.End);
        }

        return false;
    }

    /// <summary>Every address in the blocks where the string starts, terminator included.</summary>
    private static HashSet<long> FindString(List<Block> blocks, string text)
    {
        var needle = Encoding.ASCII.GetBytes(text + '\0');
        var found = new HashSet<long>();

        foreach (var block in blocks)
        {
            var start = 0;
            while (block.Bytes.AsSpan(start).IndexOf(needle) is var index and >= 0)
            {
                found.Add(block.Address + start + index);
                start += index + 1;
            }
        }

        return found;
    }

    /// <summary>Sorts the module's sections by what they permit.</summary>
    /// <remarks>
    /// Sized by VirtualSize, never SizeOfRawData: the settings are in the zero-filled tail
    /// of the data section, which exists only in memory.
    /// </remarks>
    /// <param name="detail">The failure, or a note on skipped sections to append.</param>
    private static bool TryReadSections(
        nint module, out List<Block> readOnly, out List<Range> writable, out List<Range> executable, out string detail)
    {
        readOnly = [];
        writable = [];
        executable = [];
        detail = string.Empty;

        if (!TryRead(module, HeaderBytes, out var headerBytes))
        {
            detail = "the module headers could not be read";
            return false;
        }

        PEHeaders headers;
        try
        {
            using var stream = new MemoryStream(headerBytes);
            headers = new PEHeaders(stream, headerBytes.Length, isLoadedImage: true);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or ArgumentException)
        {
            detail = "the module headers are not valid";
            return false;
        }

        if (headers.PEHeader is not { } pe)
        {
            detail = "the module has no PE header";
            return false;
        }

        foreach (var section in headers.SectionHeaders)
        {
            // Unsigned in the format, though PEHeaders hands them over as int.
            long start = (uint)section.VirtualAddress;
            long size = (uint)section.VirtualSize;
            if (start + size > (uint)pe.SizeOfImage)
            {
                detail = $"section {section.Name} lies outside the module";
                return false;
            }

            var traits = section.SectionCharacteristics;
            var range = new Range(module + start, module + start + size);

            if ((traits & SectionCharacteristics.MemExecute) != 0)
            {
                executable.Add(range);
            }
            else if (size == 0 || (traits & SectionCharacteristics.MemRead) == 0)
            {
                continue;
            }
            else if ((traits & SectionCharacteristics.MemWrite) != 0)
            {
                if (size > MaxWritableSection)
                {
                    detail += $"; skipped {section.Name}, {size} bytes";
                    continue;
                }

                writable.Add(range);
            }
            else if (size > MaxReadOnlySection)
            {
                detail += $"; skipped {section.Name}, {size} bytes";
            }
            else if (TryRead(range.Start, size, out var bytes))
            {
                readOnly.Add(new Block(range.Start, bytes));
            }
            else
            {
                detail = $"section {section.Name} could not be read";
                return false;
            }
        }

        return true;
    }

    /// <summary>Copies memory, failing rather than faulting if any of it is unreadable.</summary>
    private static bool TryRead(long address, long size, out byte[] bytes)
    {
        bytes = new byte[size];
        fixed (byte* destination = bytes)
        {
            return ReadProcessMemory(GetCurrentProcess(), (nint)address, destination, (nuint)size, out var read)
                && read == (nuint)size;
        }
    }

    private static bool IsWritable(long address)
    {
        const uint committed = 0x1000;
        const uint readWrite = 0x04;
        const uint writeCopy = 0x08;

        // Compared whole, so a guard flag on top of either one fails it.
        return VirtualQuery((nint)address, out var info, (nuint)sizeof(MemoryInfo)) != 0
            && info.State == committed
            && info.Protect is readWrite or writeCopy
            && address + ObjectSize <= info.BaseAddress + (long)info.RegionSize;
    }

    private static long ReadInt64(byte[] bytes, int offset)
        => BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset));

    private static int ReadInt32(byte[] bytes, int offset)
        => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    /// <summary>MEMORY_BASIC_INFORMATION, as laid out for x64.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(nint process, nint address, byte* buffer, nuint size, out nuint read);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nuint VirtualQuery(nint address, out MemoryInfo info, nuint length);
}
