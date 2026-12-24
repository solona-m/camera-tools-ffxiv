// Checks that Parallax DoF's starting values are set only when they certainly are its own.
//
// ParallaxDofDefaults is linked in from the plugin's source and run, unmodified, against a
// synthetic module: real headers and sections in real memory, laid out as the add-on lays
// out its settings. That proves the reading, matching and writing. It cannot prove the real
// add-on still looks like this, which only the game can.

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using CameraToolsXIV.Igcs;

internal static unsafe class ParallaxDofDefaultsChecks
{
    private const string BlurName = "MMIGCS_BLUR_RADIUS";
    private const string FocusName = "MMIGCS_FOCUS_DELTA_RATIO";

    public static void Run(Action<string, bool, string?> check)
    {
        // Runs Apply on a module and expects a verdict and an untouched image.
        void ExpectUntouched(string name, DofDefaultsResult expected, Action<FakeAddon> arrange)
        {
            using var addon = new FakeAddon();
            arrange(addon);
            var before = addon.Snapshot();
            var result = ParallaxDofDefaults.Apply(addon.Base, out var detail);
            check(name, result == expected && before.AsSpan().SequenceEqual(addon.Snapshot()),
                $"expected {expected} and no writes, got {result}: {detail}");
        }

        // --- Setting the values ------------------------------------------------------

        using (var addon = new FakeAddon())
        {
            addon.Flag(FakeAddon.Blur) = 0;
            addon.Flag(FakeAddon.Focus) = 0;
            for (var i = 1; i < 8; i++)
            {
                (&addon.At(FakeAddon.Blur)[8])[i] = 0xAB;
            }

            var expected = addon.Snapshot();
            var result = ParallaxDofDefaults.Apply(addon.Base, out var detail);
            check("[AC-dof-starting-values-1] [EDGE-dof-starting-values-18] factory values are replaced, past the raw data",
                result == DofDefaultsResult.Applied && addon.Values() == (0.003f, 0.003f, 15f, 15f),
                $"{result} {addon.Values()}: {detail}");
            check("[AC-dof-starting-values-1] [EDGE-dof-starting-values-4] a cleared upload flag is set",
                addon.Flag(FakeAddon.Blur) == 1 && addon.Flag(FakeAddon.Focus) == 1, null);

            foreach (var (setting, value) in new[] { (FakeAddon.Blur, 0.003f), (FakeAddon.Focus, 15f) })
            {
                expected[setting + 8] = 1;
                BitConverter.TryWriteBytes(expected.AsSpan(setting + 0x10), value);
                BitConverter.TryWriteBytes(expected.AsSpan(setting + 0x14), value);
            }

            check("[AC-dof-starting-values-1] [EDGE-dof-starting-values-4] nothing else in the module changes",
                expected.AsSpan().SequenceEqual(addon.Snapshot()), null);

            addon.Value(FakeAddon.Blur) = addon.Default(FakeAddon.Blur);
            addon.Value(FakeAddon.Focus) = addon.Default(FakeAddon.Focus);
            check("[AC-dof-starting-values-2] the add-on's own reset gives our values",
                addon.Values() == (0.003f, 0.003f, 15f, 15f), $"{addon.Values()}");

            result = ParallaxDofDefaults.Apply(addon.Base, out _);
            check("[EDGE-dof-starting-values-2] a second run changes no value",
                result == DofDefaultsResult.AlreadySet && addon.Values() == (0.003f, 0.003f, 15f, 15f),
                $"{result} {addon.Values()}");

            addon.Value(FakeAddon.Blur) = 1f;
            addon.Value(FakeAddon.Focus) = 0f;
            result = ParallaxDofDefaults.Apply(addon.Base, out _);
            check("[AC-dof-starting-values-3] a deliberate return to the factory values is kept",
                result == DofDefaultsResult.AlreadySet && addon.Values() == (1f, 0.003f, 0f, 15f),
                $"{result} {addon.Values()}");

            addon.WriteFactorySettings();
            result = ParallaxDofDefaults.Apply(addon.Base, out _);
            check("[EDGE-dof-starting-values-3] a freshly loaded add-on is set again",
                result == DofDefaultsResult.Applied && addon.Values() == (0.003f, 0.003f, 15f, 15f),
                $"{result} {addon.Values()}");
        }

        using (var addon = new FakeAddon())
        {
            addon.Value(FakeAddon.Blur) = 0.005f;
            ParallaxDofDefaults.Apply(addon.Base, out _);
            var first = addon.Values();
            addon.Value(FakeAddon.Blur) = 1f;
            ParallaxDofDefaults.Apply(addon.Base, out _);
            check("[EDGE-dof-starting-values-1] a value changed before we connected is kept, then and later",
                first == (0.005f, 0.003f, 15f, 15f) && addon.Values() == (1f, 0.003f, 15f, 15f),
                $"{first} then {addon.Values()}");
        }

        // --- When it runs ------------------------------------------------------------

        using (var addon = new FakeAddon())
        {
            var results = new List<DofDefaultsResult>();
            for (var tick = 0; tick < 3; tick++)
            {
                if (ParallaxDofDefaults.ShouldRun(results.Count, sessionActive: false))
                {
                    results.Add(ParallaxDofDefaults.Apply(addon.Base, out _));
                }

                if (tick == 0)
                {
                    addon.Flag(FakeAddon.Blur) = 0;
                    addon.Flag(FakeAddon.Focus) = 0;
                }
            }

            check("[EDGE-dof-starting-values-5] an upload flag lost to a race is set again a tick later",
                results.SequenceEqual([DofDefaultsResult.Applied, DofDefaultsResult.AlreadySet])
                    && addon.Flag(FakeAddon.Blur) == 1 && addon.Flag(FakeAddon.Focus) == 1
                    && addon.Values() == (0.003f, 0.003f, 15f, 15f),
                $"{string.Join(", ", results)} {addon.Values()}");
        }

        check("[EDGE-dof-starting-values-13] both runs wait for a session to end",
            !ParallaxDofDefaults.ShouldRun(0, true) && !ParallaxDofDefaults.ShouldRun(1, true)
                && ParallaxDofDefaults.ShouldRun(0, false) && ParallaxDofDefaults.ShouldRun(1, false), null);
        check("[EDGE-dof-starting-values-14] a new connection gets two runs and no more",
            ParallaxDofDefaults.ShouldRun(0, false) && ParallaxDofDefaults.ShouldRun(1, false)
                && !ParallaxDofDefaults.ShouldRun(2, false), null);

        // --- Not recognised: nothing may be written ----------------------------------

        ExpectUntouched("[AC-dof-starting-values-4] another add-on is left alone",
            DofDefaultsResult.NotFound, a => a.ClearNamesAndSettings());
        ExpectUntouched("[EDGE-dof-starting-values-6] only one setting",
            DofDefaultsResult.Refused, a => a.Name(FakeAddon.Focus) = 0);
        ExpectUntouched("[EDGE-dof-starting-values-7] two settings with one name",
            DofDefaultsResult.Refused,
            a => Buffer.MemoryCopy(a.At(FakeAddon.Blur), a.At(FakeAddon.Spare), 0x28, 0x28));
        ExpectUntouched("[EDGE-dof-starting-values-8] an unknown default",
            DofDefaultsResult.Refused, a => a.Default(FakeAddon.Blur) = 2f);

        ExpectUntouched("[EDGE-dof-starting-values-9] a vtable outside read-only data",
            DofDefaultsResult.Refused, a =>
            {
                // A perfectly good vtable, but for being in writable data.
                Buffer.MemoryCopy(a.At(FakeAddon.VTableRva), a.At(FakeAddon.Data), 16, 16);
                a.VTable(FakeAddon.Blur) = a.VTable(FakeAddon.Focus) = a.Base + FakeAddon.Data;
            });
        for (var entry = 0; entry < 2; entry++)
        {
            var rva = FakeAddon.VTableRva + (entry * 8);
            ExpectUntouched($"[EDGE-dof-starting-values-9] a vtable whose entry {entry} is not code",
                DofDefaultsResult.Refused, a => *(long*)a.At(rva) = a.Base + FakeAddon.Data);
        }

        ExpectUntouched("[EDGE-dof-starting-values-9] settings of different types",
            DofDefaultsResult.Refused, a => a.VTable(FakeAddon.Focus) += 8);
        ExpectUntouched("[EDGE-dof-starting-values-9] a flag that is not a bool",
            DofDefaultsResult.Refused, a => a.Flag(FakeAddon.Focus) = 2);
        ExpectUntouched("[EDGE-dof-starting-values-9] a different element count",
            DofDefaultsResult.Refused, a => *(long*)a.At(FakeAddon.Focus + 0x20) = 2);
        ExpectUntouched("[EDGE-dof-starting-values-9] a value that is not finite",
            DofDefaultsResult.Refused, a => a.Value(FakeAddon.Blur) = float.NaN);
        ExpectUntouched("[EDGE-dof-starting-values-9] longer names sharing the prefix",
            DofDefaultsResult.NotFound, a =>
            {
                a.WriteText(FakeAddon.BlurNameRva, BlurName + "_X");
                a.WriteText(FakeAddon.FocusNameRva, FocusName + "_X");
            });

        ExpectUntouched("[EDGE-dof-starting-values-10] a bad signature",
            DofDefaultsResult.Refused, a => *a.At(0x80) = 0);
        ExpectUntouched("[EDGE-dof-starting-values-10] a section outside the module",
            DofDefaultsResult.Refused, a => a.SectionSize(2) = 0x7FFF_FFFF);

        using (var addon = new FakeAddon())
        {
            var before = addon.Snapshot();
            addon.ProtectData(FakeAddon.NoAccess);
            var hidden = ParallaxDofDefaults.Apply(addon.Base, out _);
            addon.ProtectData(FakeAddon.ReadOnly);
            var locked = ParallaxDofDefaults.Apply(addon.Base, out _);
            check("[EDGE-dof-starting-values-11] unreadable or read-only settings are refused, not faulted on",
                hidden == DofDefaultsResult.Refused && locked == DofDefaultsResult.Refused
                    && before.AsSpan().SequenceEqual(addon.Snapshot()),
                $"{hidden}, {locked}");
        }

        ExpectUntouched("[EDGE-dof-starting-values-12] a setting cut off by the end of its section",
            DofDefaultsResult.Refused, a => a.SectionSize(2) = FakeAddon.Focus - FakeAddon.Data + 0x20);
        ExpectUntouched("[EDGE-dof-starting-values-16] settings that point at the visible labels",
            DofDefaultsResult.NotFound, a =>
            {
                a.Name(FakeAddon.Blur) = a.Base + FakeAddon.BlurLabelRva;
                a.Name(FakeAddon.Focus) = a.Base + FakeAddon.FocusLabelRva;
            });
        ExpectUntouched("[EDGE-dof-starting-values-17] another add-on with a very large data section",
            DofDefaultsResult.NotFound, a =>
            {
                a.ClearNamesAndSettings();
                a.SectionSize(2) = FakeAddon.ImageSize - FakeAddon.Data;
            });

        using (var addon = new FakeAddon())
        {
            addon.SectionSize(2) = FakeAddon.ImageSize - FakeAddon.Data;
            var before = addon.Snapshot();
            var result = ParallaxDofDefaults.Apply(addon.Base, out var detail);
            check("[EDGE-dof-starting-values-17] a very large data section is skipped, and the log says so",
                result == DofDefaultsResult.NotFound && detail.Contains("skipped .data")
                    && before.AsSpan().SequenceEqual(addon.Snapshot()),
                $"{result}: {detail}");
        }

        // --- Wording -----------------------------------------------------------------

        var culture = CultureInfo.CurrentCulture;
        foreach (var name in new[] { "en-US", "de-DE" })
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            var set = ParallaxDofGuidance.DefaultsNote(true);
            var unset = ParallaxDofGuidance.DefaultsNote(false);
            var warning = ParallaxDofGuidance.WarningBody(1f);
            var id = name == "en-US" ? "AC-dof-starting-values-5" : "EDGE-dof-starting-values-15";

            check($"[{id}] the note says what was set, and what still needs typing ({name})",
                set.Contains("0.003") && set.Contains("15") && set.Contains("type"), set);
            check($"[{id}] nothing claims the plugin cannot set them ({name})",
                !(set + unset + warning).Contains("cannot") && warning.Contains("0.003"), set + unset + warning);
            check($"[{id}] the rangefinder row reads 15 ({name})",
                ParallaxDofGuidance.Recommended.Contains(("Rangefinder Focus", "15 (adjust per shot)")), null);
        }

        CultureInfo.CurrentCulture = culture;

        check("[AC-dof-starting-values-5] the numbers written are the numbers shown",
            ParallaxDofGuidance.BlurRadius.ToString(CultureInfo.InvariantCulture) == ParallaxDofGuidance.RecommendedBlurRadius
                && ParallaxDofGuidance.RangefinderFocus == 15f, null);
        check("[AC-dof-starting-values-4] when they were not set, the user is told to type them",
            ParallaxDofGuidance.DefaultsNote(false).Contains("Type these"), ParallaxDofGuidance.DefaultsNote(false));
    }

    /// <summary>
    /// A module in memory shaped like Parallax DoF: code, read-only data, data, and a section
    /// that grants no access at all. The real one has such a section, .retplne, and every
    /// check here depends on it being passed over.
    /// </summary>
    private sealed class FakeAddon : IDisposable
    {
        public const uint NoAccess = 0x01;
        public const uint ReadOnly = 0x02;
        private const uint ReadWrite = 0x04;

        public const int ImageSize = 0x204000;

        private const int Code = 0x1000;
        private const int Constants = 0x2000;
        public const int Data = 0x3000;
        private const int DataRawSize = 0x200;
        private const int Sealed = 0x4000;

        public const int VTableRva = Constants + 0x100;
        public const int BlurNameRva = Constants + 0x200;
        public const int FocusNameRva = Constants + 0x240;
        public const int BlurLabelRva = Constants + 0x280;
        public const int FocusLabelRva = Constants + 0x2C0;

        // All past the section's raw data, where the real add-on keeps them.
        public const int Blur = Data + 0x380;
        public const int Focus = Data + 0x3D0;
        public const int Spare = Data + 0x420;

        private const int SectionTable = 0x80 + 24 + 240;

        private readonly byte* image = (byte*)VirtualAlloc(0, ImageSize, 0x3000, ReadWrite);

        public FakeAddon()
        {
            this.WriteHeaders();

            // Three entries, so that the vtable eight bytes along is a valid one as well.
            for (var i = 0; i < 3; i++)
            {
                *(long*)this.At(VTableRva + (i * 8)) = this.Base + Code + (i * 0x10);
            }

            this.WriteText(BlurNameRva, BlurName);
            this.WriteText(FocusNameRva, FocusName);
            this.WriteText(BlurLabelRva, "Blur Radius");
            this.WriteText(FocusLabelRva, "Rangefinder Focus Delta");
            this.WriteFactorySettings();
            VirtualProtect((nint)this.At(Sealed), 0x1000, NoAccess, out _);
        }

        public nint Base => (nint)this.image;

        public byte* At(int rva) => this.image + rva;

        public ref long VTable(int setting) => ref *(long*)this.At(setting);

        public ref byte Flag(int setting) => ref *this.At(setting + 0x08);

        public ref float Value(int setting) => ref *(float*)this.At(setting + 0x10);

        public ref float Default(int setting) => ref *(float*)this.At(setting + 0x14);

        public ref long Name(int setting) => ref *(long*)this.At(setting + 0x18);

        public ref int SectionSize(int index) => ref *(int*)this.At(SectionTable + (index * 40) + 8);

        public (float Blur, float BlurDefault, float Focus, float FocusDefault) Values()
            => (this.Value(Blur), this.Default(Blur), this.Value(Focus), this.Default(Focus));

        public byte[] Snapshot()
        {
            this.ProtectData(ReadWrite);
            VirtualProtect((nint)this.At(Sealed), 0x1000, ReadOnly, out _);
            var bytes = new Span<byte>(this.image, ImageSize).ToArray();
            VirtualProtect((nint)this.At(Sealed), 0x1000, NoAccess, out _);
            return bytes;
        }

        public void ProtectData(uint protection) => VirtualProtect((nint)this.At(Data), 0x1000, protection, out _);

        public void WriteText(int rva, string text)
            => Encoding.ASCII.GetBytes(text + '\0').CopyTo(new Span<byte>(this.At(rva), 0x40));

        public void WriteFactorySettings()
        {
            this.WriteSetting(Blur, BlurNameRva, 1f);
            this.WriteSetting(Focus, FocusNameRva, 0f);
        }

        public void ClearNamesAndSettings()
        {
            new Span<byte>(this.At(Constants), 0x1000).Clear();
            new Span<byte>(this.At(Data), 0x1000).Clear();
        }

        public void Dispose() => VirtualFree((nint)this.image, 0, 0x8000);

        private void WriteSetting(int setting, int nameRva, float value)
        {
            this.VTable(setting) = this.Base + VTableRva;
            this.Flag(setting) = 1;
            this.Value(setting) = value;
            this.Default(setting) = value;
            this.Name(setting) = this.Base + nameRva;
            *(long*)this.At(setting + 0x20) = 1;
        }

        private void WriteHeaders()
        {
            *(ushort*)this.At(0) = 0x5A4D;          // MZ
            *(int*)this.At(0x3C) = 0x80;            // where the PE signature is
            *(int*)this.At(0x80) = 0x4550;          // PE
            *(ushort*)this.At(0x84) = 0x8664;       // x64
            *(ushort*)this.At(0x86) = 4;            // sections
            *(ushort*)this.At(0x94) = 240;          // optional header size
            *(ushort*)this.At(0x96) = 0x2022;       // a 64-bit DLL

            const int optional = 0x98;
            *(ushort*)this.At(optional) = 0x20B;    // PE32+
            *(int*)this.At(optional + 32) = 0x1000; // section alignment
            *(int*)this.At(optional + 36) = 0x200;  // file alignment
            *(int*)this.At(optional + 56) = ImageSize;
            *(int*)this.At(optional + 60) = 0x400;  // header size
            *(int*)this.At(optional + 108) = 16;    // data directories

            this.WriteSection(0, ".text", Code, 0x1000, 0x1000, 0x60000020);
            this.WriteSection(1, ".rdata", Constants, 0x1000, 0x1000, 0x40000040);
            this.WriteSection(2, ".data", Data, 0x1000, DataRawSize, 0xC0000040);
            this.WriteSection(3, ".retplne", Sealed, 0xC8, 0x200, 0);
        }

        private void WriteSection(int index, string name, int rva, int size, int rawSize, uint traits)
        {
            var header = SectionTable + (index * 40);
            Encoding.ASCII.GetBytes(name).CopyTo(new Span<byte>(this.At(header), 8));
            *(int*)this.At(header + 8) = size;
            *(int*)this.At(header + 12) = rva;
            *(int*)this.At(header + 16) = rawSize;
            *(int*)this.At(header + 20) = 0x400;
            *(uint*)this.At(header + 36) = traits;
        }

        [DllImport("kernel32.dll")]
        private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protection);

        [DllImport("kernel32.dll")]
        private static extern int VirtualProtect(nint address, nuint size, uint protection, out uint previous);

        [DllImport("kernel32.dll")]
        private static extern int VirtualFree(nint address, nuint size, uint type);
    }
}
