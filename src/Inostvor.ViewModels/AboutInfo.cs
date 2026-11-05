using System.Reflection;

namespace Inostvor.ViewModels;

/// <summary>
/// Podaci za About dijalog — MODEL je spreman, UI dijalog dolazi kasnije
/// (planirano; ADR-003). Ime autora nije dio naziva programa.
/// </summary>
public sealed record OpenSourceLicense(string Component, string License);

/// <summary>Statični podaci o aplikaciji (naziv, autor, verzija, licence) za budući About dijalog.</summary>
public static class AboutInfo
{
    public const string ApplicationName = "Inostvor";

    public const string Author = "Ivan";

    public const string Greeting =
        "Hvala što koristite Inostvor. Neka rezovi budu čisti, a razmaci točni.";

    public const string Description =
        "Profesionalna CAM aplikacija za CNC rezanje: uvoz DXF-a, detekcija i validacija kontura, " +
        "kerf kompenzacija, leadovi, simulacija i generiranje G-koda kroz plugin postprocesore.";

    public static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static int Year => DateTime.Now.Year;

    public static string Copyright => FormattableString.Invariant($"© {Year} {Author}");

    /// <summary>
    /// Licence komponenti trećih strana koje se DISTRIBUIRAJU s aplikacijom (R3-D19 b). Svaki zapis odgovara jednom
    /// zapisu kazala u THIRD-PARTY-NOTICES.txt (isti naziv i licenca); puni tekstovi su u toj datoteci i mapi licenses\.
    /// Razvojne komponente koje se ne distribuiraju (xUnit, Shouldly, BenchmarkDotNet) ovdje se ne navode.
    /// </summary>
    public static IReadOnlyList<OpenSourceLicense> Licenses { get; } =
    [
        new(".NET runtime", "MIT"),
        new("Microsoft.Extensions i System.Diagnostics.EventLog", "MIT"),
        new("Microsoft.Data.Sqlite", "MIT"),
        new("Microsoft.Win32.SystemEvents", "MIT"),
        new("System.Drawing.Common", "MIT"),
        new("netDxf", "MIT"),
        new("ACadSharp", "MIT"),
        new("CSUtilities (ugrađen u ACadSharp)", "MIT"),
        new("Clipper2", "BSL-1.0"),
        new("CommunityToolkit.Mvvm", "MIT"),
        new("Dapper", "Apache-2.0"),
        new("Serilog", "Apache-2.0"),
        new("Serilog.Extensions.Hosting", "Apache-2.0"),
        new("Serilog.Extensions.Logging", "Apache-2.0"),
        new("Serilog.Sinks.File", "Apache-2.0"),
        new("SQLitePCLRaw", "Apache-2.0"),
        new("SQLite (e_sqlite3.dll)", "Public domain"),
        new("SkiaSharp", "MIT"),
        new("Microsoft Edge WebView2 SDK", "BSD-3-Clause"),
        new("Windows App SDK", "Microsoft Software License Terms"),
        new("Windows SDK .NET projekcija", "Microsoft Software License Terms"),
        new("C#/WinRT (podrijetlo WinRT.Runtime.dll)", "MIT"),
    ];
}
