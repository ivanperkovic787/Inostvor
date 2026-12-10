using System.Runtime.InteropServices;

namespace Inostvor.App.Controls;

/// <summary>
/// Sakriva strelicu miša iznad CAD crteža (zamjenjuje je križ). ShowCursor ni presretanje poruka ne djeluju na ovom Windowsu (WinUI postavlja pokazivač
/// mimo WM_SETCURSOR), pa se dok je pokazivač iznad crteža sistemska strelica (OCR_NORMAL) zamjenjuje prozirnim pokazivačem, a pri izlasku,
/// gubitku aktivnosti i zatvaranju vraća iz postavki (SPI_SETCURSORS). <see cref="Heal"/> se zove pri pokretanju: ako je prošli proces pao dok je strelica
/// bila skrivena, sljedeće pokretanje je vraća.
/// </summary>
internal static class CursorBlanker
{
    private const uint OcrNormal = 32512;
    private const uint SpiSetCursors = 0x0057;

    private static bool _swapped;
    private static bool _exitHooked;

    /// <summary>Skriva strelicu (poziva se pri pomaku miša iznad crteža; ponavljani pozivi su jeftini).</summary>
    public static void Engage()
    {
        if (_swapped)
        {
            return;
        }

        const int Size = 32;
        var and = new byte[Size * Size / 8];
        Array.Fill(and, (byte)0xFF); // AND=1, XOR=0: pozadina ostaje nepromijenjena (prozirno)
        var blank = CreateCursor(IntPtr.Zero, 0, 0, Size, Size, and, new byte[Size * Size / 8]);
        if (blank != IntPtr.Zero && SetSystemCursor(blank, OcrNormal)) // SetSystemCursor preuzima i briše predani pokazivač
        {
            _swapped = true;
            if (!_exitHooked)
            {
                _exitHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (_, _) => Release();
            }
        }
    }

    /// <summary>Vraća korisnikove sistemske pokazivače (pokazivač je izašao s crteža, prozor je izgubio aktivnost ili se zatvara).</summary>
    public static void Release()
    {
        if (_swapped)
        {
            _swapped = false;
            SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0);
        }
    }

    /// <summary>
    /// Bezuvjetno vraća strelicu prije dijaloga/pickera: uz zamijenjeni pokazivač (<see cref="Release"/>) i brojač <c>ShowCursor</c> te niti
    /// dovodi na ≥ 0. Brojač je po niti, a CAD crtež ga spušta na −1; ako se prijelaz u JOB/Nesting dogodi bez događaja „pokazivač je izašao",
    /// picker (otvoren na istoj niti) ostaje bez strelice čak i kad je sistemski pokazivač već vraćen.
    /// </summary>
    public static void EnsureVisible()
    {
        Release();
        var count = ShowCursor(true);
        while (count < 0)
        {
            count = ShowCursor(true);
        }
    }

    /// <summary>Pri pokretanju: vraća sistemske pokazivače za slučaj da je prethodni proces pao dok je strelica bila skrivena.</summary>
    public static void Heal() => SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0);

#pragma warning disable SYSLIB1054 // LibraryImport traži unsafe blokove u projektu
    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CreateCursor(IntPtr hInst, int xHot, int yHot, int width, int height, byte[] andPlane, byte[] xorPlane);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool show);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSystemCursor(IntPtr cursor, uint id);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint winIni);
#pragma warning restore SYSLIB1054
}
