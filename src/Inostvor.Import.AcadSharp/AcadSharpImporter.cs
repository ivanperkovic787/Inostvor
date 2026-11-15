// ============================================================================
// ACadSharp ADAPTER (izolacija biblioteke). R3-C (docs/design/R3-DWG-PLAN.md §13.3): ovdje su SAMO otvaranje datoteke,
// provjera verzije (R3-D11), notifikacije razine Error (R3-D12), vremenski limit i pretvaranje grešaka čitača u
// ImportResult.Fail. Preslikavanje je u AcadSharpCadReader, a SVA pravila rezne geometrije u Inostvor.Import.Common.
// Uz čitač, ovo su jedine datoteke koje dodiruju ACadSharp API.
// ============================================================================
using ACadSharp;
using ACadSharp.IO;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common;
using AcadDocument = ACadSharp.CadDocument;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// <see cref="IDxfImporter"/> nad ACadSharpom za DWG (AC1014–AC1032). Nikad ne vraća djelomičan rezultat kao uspjeh:
/// iznimka, nepodržana verzija ili ijedna notifikacija razine <c>Error</c> → <see cref="ImportResult.Fail"/> bez entiteta.
/// </summary>
internal sealed class AcadSharpImporter : IDxfImporter
{
    /// <summary>
    /// F0 (ADR-047 §5.4): verzija NAŠIH pravila za DWG put = verzija zajedničke pretvorbe (D-R1-3). Zaštitni test fiksira
    /// par. Promjena preslikavanja u ovom adapteru mijenja reviziju u <see cref="AcadSharpImportIdentityProvider.ImporterId"/>.
    /// </summary>
    // v6: Common v5.1 — usklađeno s CadConversionRules.Version 6 (docs/design/R3-DWG-PLAN.md §16.19).
    // v7: B1 — usklađeno s CadConversionRules.Version 7 (SPLINE po ogradi zakrivljenosti; §16.20).
    internal const int ConversionRulesVersion = 7;

    /// <summary>R3-D11: verzije DWG-a u opsegu (izmjereno C0.2; dokazuje se testovima produkcijskog adaptera).</summary>
    internal static readonly IReadOnlySet<ACadVersion> SupportedVersions = new HashSet<ACadVersion>
    {
        ACadVersion.AC1014, ACadVersion.AC1015, ACadVersion.AC1018, ACadVersion.AC1021,
        ACadVersion.AC1024, ACadVersion.AC1027, ACadVersion.AC1032,
    };

    private readonly ImportSettings _settings;

    public AcadSharpImporter(ImportSettings? settings = null)
    {
        _settings = settings ?? ImportSettings.Default;
        CadConversionRules.RequireRuleTolerance(_settings); // I-5: fail-fast, ne tek pri uvozu
    }

    public string Name => "ACadSharp";

    public ImportResult Import(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return ImportResult.Fail("Putanja datoteke nije zadana.");
        }

        if (!File.Exists(filePath))
        {
            return ImportResult.Fail(FormattableString.Invariant($"Datoteka ne postoji: {filePath}"));
        }

        try
        {
            var (doc, errors) = ReadWithTimeout(filePath);

            // R3-D12: ijedna notifikacija razine Error → cijeli uvoz pada, bez djelomičnog rezultata.
            if (errors.Count > 0)
            {
                return ImportResult.Fail(FormattableString.Invariant(
                    $"DWG nije pouzdano pročitan ({errors.Count} grešaka čitača; prva: {errors[0]}) — uvoz odbijen."));
            }

            // R3-D11: verzija mora biti pouzdano određena i u opsegu; inače se ništa ne pretpostavlja.
            var version = doc.Header.Version;
            if (!SupportedVersions.Contains(version))
            {
                return ImportResult.Fail(FormattableString.Invariant(
                    $"DWG verzija '{version}' nije podržana (podržano: AC1014 do AC1032)."));
            }

            return CadConversion.Convert(AcadSharpCadReader.Read(doc), _settings);
        }
        catch (TimeoutException ex)
        {
            return ImportResult.Fail(ex.Message);
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            // Iznimka čitača iz dretve s vremenskim limitom — poruka izvorne iznimke.
            return ImportResult.Fail(FormattableString.Invariant($"Greška pri čitanju DWG-a: {ex.InnerExceptions[0].Message}"));
        }
        catch (Exception ex)
        {
            // Import je granica sustava: iznimke čitača i preslikavanja postaju Fail rezultat (Baseline v1.1).
            return ImportResult.Fail(FormattableString.Invariant($"Greška pri čitanju DWG-a: {ex.Message}"));
        }
    }

    /// <summary>
    /// Čitanje s konfiguracijom iz plana §13.3: <c>CrcCheck = false</c> (R3-A: bez učinka), proxy grafika se ne koristi,
    /// nepoznati entiteti se ZADRŽAVAJU (da dobiju UNSUPPORTED_ENTITY umjesto da tiho nestanu).
    /// </summary>
    internal static (AcadDocument Doc, IReadOnlyList<string> Errors) Read(string filePath)
    {
        var errors = new List<string>();
        var configuration = new DwgReaderConfiguration
        {
            CrcCheck = false,
            IgnoreProxyGraphics = true,
            KeepUnknownEntities = true,
        };

        // Notifikacije stižu sinkrono, unutar Read.
        void Notify(object? sender, NotificationEventArgs e)
        {
            if (e.NotificationType == NotificationType.Error)
            {
                errors.Add(e.Message);
            }
        }

        try
        {
            return (DwgReader.Read(filePath, configuration, Notify), errors);
        }
        catch (EndOfStreamException)
        {
            // Pojedini DWG-ovi (npr. zapisani u CAD modu) s ovom konfiguracijom bacaju „read past the end of the stream", a s
            // zadanom se čitaju bez greške (isto čitanje kojim ih Save As provjerava). Ponovi sa zadanom konfiguracijom;
            // doista oštećena datoteka baca i ovdje, pa greška ostaje.
            errors.Clear();
            return (DwgReader.Read(filePath, new DwgReaderConfiguration(), Notify), errors);
        }
    }

    /// <summary>Tvrdi vremenski limit (isti obrazac kao netDxf adapter): aplikacija se nikad ne zamrzava.</summary>
    private (AcadDocument Doc, IReadOnlyList<string> Errors) ReadWithTimeout(string filePath)
    {
        if (_settings.TimeoutSeconds <= 0)
        {
            return Read(filePath);
        }

        var task = Task.Run(() => Read(filePath));
        if (task.Wait(TimeSpan.FromSeconds(_settings.TimeoutSeconds)))
        {
            return task.Result;
        }

        throw new TimeoutException(FormattableString.Invariant(
            $"Uvoz DWG-a prekinut nakon {_settings.TimeoutSeconds} s — datoteka je prevelika ili oštećena."));
    }
}
