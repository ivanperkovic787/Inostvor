using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// KORAK 0a (karakterizacija): fiksira STVARNO današnje ponašanje spremanja (<see cref="CadDxfWriter"/> i <see cref="DxfCadDocumentSaver"/>)
/// prije izdvajanja <c>CadSavePipeline</c> (0b): točne poruke, upozorenja, rezultat, stanje dokumenta, događaje, privremene datoteke i
/// redoslijed provjera. Testovi opisuju ono što kod RADI, ne ono što bi trebao.
/// IZVAN OPSEGA (poznate sigurnosne rupe, popravak je korak 0c): neuspjelo vraćanje iz sigurnosne kopije, provjera hasha NAKON zamjene i
/// zaostala <c>.bak</c> datoteka. Ovdje se namjerno NE učvršćuju kao prihvatljivo ponašanje.
/// </summary>
public sealed class CadSaveCharacterizationTests : IDisposable
{
    private const string Prefix = "Izvoz nije uspio: ";
    private const string UnsupportedWarning = "REGION × 1: neće postojati u izvezenoj datoteci.";
    private const string SourceRefusal = "Odredište je izvorna datoteka. Izvorni crtež se ne prepisuje; odaberi novu datoteku.";
    private const string SplineRefusal =
        "Crtež sadrži SPLINE × 1. CAD ih za sada samo prikazuje; izvoz SPLINE-a nije podržan i odbijen je u cijelosti (ništa se ne izostavlja ni pretvara u polilinije).";
    private const string UnsupportedAckError = "Crtež sadrži entitete koje CAD ne modelira; izvoz zahtijeva izričitu potvrdu gubitka.";
    private const string AttributeAckError = "Izvoz ne prenosi atribute koje CAD ne čuva (boja, tip linije, debljina ...); zahtijeva izričitu potvrdu gubitka.";
    private const string NotBoundError = "Dokument nije vezan uz datoteku; koristi Spremi kao.";
    private const string OtherPathError = "Spremi piše samo u vezanu datoteku; za drugu putanju koristi Spremi kao.";
    private const string ExternalChangeError = "Vezana datoteka je izmijenjena izvana ili više ne postoji; prepisivanje zahtijeva izričitu potvrdu.";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-char-" + Guid.NewGuid().ToString("N"));

    public CadSaveCharacterizationTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private sealed record State(string? Path, string? Sha, long Saved, long Revision, bool Dirty);

    private static State Of(CadDocument d) => new(d.FilePath, d.FileSha256, d.SavedRevision, d.Revision, d.IsDirty);

    private static CadLine L(double y) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    private static CadDocument Doc()
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("0"));
        d.Add(L(0));
        d.Add(L(1));
        return d;
    }

    private static CadDocument WithUnsupported()
    {
        var d = Doc();
        d.RegisterUnsupported(new UnsupportedEntity("REGION", "0", "A", "x"));
        return d;
    }

    private static CadDocument WithSpline()
    {
        var d = Doc();
        d.Add(new CadSpline(0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false, [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001));
        return d;
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private string[] Entries() => Directory.GetFileSystemEntries(_dir).Select(p => Path.GetFileName(p)!).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private sealed class ThrowingCommitter(Exception error) : ICadFileCommitter
    {
        public int Calls { get; private set; }

        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            Calls++;
            throw error;
        }
    }

    private sealed class RecordingCommitter : ICadFileCommitter
    {
        public int Calls { get; private set; }

        public string? Temp { get; private set; }

        public string? Destination { get; private set; }

        public bool TempExisted { get; private set; }

        public string? TempHash { get; private set; }

        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            Calls++;
            Temp = tempPath;
            Destination = destinationPath;
            TempExisted = File.Exists(tempPath);
            TempHash = TempExisted ? Sha(tempPath) : null;
            return new AtomicFileCommitter().Commit(tempPath, destinationPath);
        }
    }

    private sealed class MutatingCommitter(CadDocument document) : ICadFileCommitter
    {
        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            document.Add(new CadLine(0, "0", new CadPoint(99, 99), new CadPoint(100, 100)));
            return new AtomicFileCommitter().Commit(tempPath, destinationPath);
        }
    }

    private static CadWriteResult Core(CadDocument d, string dest, ICadFileCommitter c, CadSaveMode mode = CadSaveMode.SaveAs, bool ack = false, bool ext = false)
        => CadDxfWriter.WriteCore(d, dest, ack, CadDxfVersion.R2004, mode, ext, c);

    // ---- uspjeh -------------------------------------------------------------------------------------------------

    [Fact]
    public void SpremiKao_Uspjeh_RezultatStanjeDogadajIMapa()
    {
        var doc = Doc();
        var dest = P("novo.dxf");
        var events = 0;
        doc.StateChanged += (_, _) => events++;

        var r = CadDxfWriter.Write(doc, dest);

        r.Success.ShouldBeTrue();
        r.Error.ShouldBeNull();
        r.Warnings.ShouldBeEmpty();
        var sha = r.Sha256!;
        sha.Length.ShouldBe(64);
        sha.All(char.IsAsciiHexDigitLower).ShouldBeTrue();
        sha.ShouldBe(Sha(dest));
        doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        doc.FileSha256.ShouldBe(sha);
        doc.SavedRevision.ShouldBe(doc.Revision);
        doc.IsDirty.ShouldBeFalse();
        events.ShouldBe(1, "dirty -> cist i vezanje putanje su JEDAN dogadaj");
        Entries().ShouldBe(["novo.dxf"]);
    }

    [Fact]
    public void IzvozKopije_Uspjeh_NeMijenjaDokumentINePodizeDogadaj()
    {
        var doc = Doc();
        var dest = P("kopija.dxf");
        var before = Of(doc);
        var events = 0;
        doc.StateChanged += (_, _) => events++;

        var r = CadDxfWriter.Write(doc, dest, mode: CadSaveMode.ExportCopy);

        r.Success.ShouldBeTrue();
        r.Error.ShouldBeNull();
        r.Warnings.ShouldBeEmpty();
        r.Sha256.ShouldBe(Sha(dest));
        Of(doc).ShouldBe(before);
        events.ShouldBe(0);
        Entries().ShouldBe(["kopija.dxf"]);
    }

    [Fact]
    public void Spremi_Uspjeh_UVezanuDatoteku_MijenjaSadrzajHashIStanje()
    {
        var doc = Doc();
        var dest = P("radna.dxf");
        CadDxfWriter.Write(doc, dest).Success.ShouldBeTrue();
        var firstHash = Sha(dest);
        doc.Add(L(7));
        var events = 0;
        doc.StateChanged += (_, _) => events++;

        var r = CadDxfWriter.Write(doc, dest, mode: CadSaveMode.Save);

        r.Success.ShouldBeTrue();
        r.Error.ShouldBeNull();
        r.Warnings.ShouldBeEmpty();
        Sha(dest).ShouldNotBe(firstHash);
        r.Sha256.ShouldBe(Sha(dest));
        doc.FileSha256.ShouldBe(r.Sha256);
        doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        doc.SavedRevision.ShouldBe(doc.Revision);
        doc.IsDirty.ShouldBeFalse();
        events.ShouldBe(1);
        Entries().ShouldBe(["radna.dxf"]);
    }

    [Fact]
    public void ZadanaVerzijaZapisa_JeR2004_Ac1018()
    {
        var dest = P("verzija.dxf");

        CadDxfWriter.Write(Doc(), dest).Success.ShouldBeTrue();

        File.ReadAllText(dest).ShouldContain("AC1018");
    }

    [Fact]
    public void Uspjeh_UzPotvrduGubitka_VracaTocnaUpozorenjaIstimRedom()
    {
        var doc = WithUnsupported();
        doc.RegisterEntityAttributeLoss(["boja"]);
        var expected = new[]
        {
            UnsupportedWarning,
            "Atributi entiteta koji se NE prenose u izvoz: boja × 1 (zahvaćeno entiteta: 1 od 2).",
        };
        CadExportPolicy.Assess(doc, P("a.dxf")).Warnings.ShouldBe(expected);

        var r = CadDxfWriter.Write(doc, P("a.dxf"), acknowledgeUnsupported: true);

        r.Success.ShouldBeTrue();
        r.Error.ShouldBeNull();
        r.Warnings.ShouldBe(expected);
        File.Exists(P("a.dxf")).ShouldBeTrue();
    }

    // ---- odbijanje prije bilo kakvog zapisa -----------------------------------------------------------------------

    [Fact]
    public void Odbijanje_OdredisteJeIzvor_TocnaPorukaBezUpozorenja_IzvorINetaknut()
    {
        var source = P("izvor.dxf");
        CadDxfWriter.Write(Doc(), source, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var sourceHash = Sha(source);
        var doc = CadDxfReader.Read(source).Document!;
        var before = Of(doc);
        var events = 0;
        doc.StateChanged += (_, _) => events++;

        var r = CadDxfWriter.Write(doc, source, acknowledgeUnsupported: true, mode: CadSaveMode.SaveAs, acknowledgeExternalChange: true);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(SourceRefusal);
        r.Warnings.ShouldBeEmpty();
        r.Sha256.ShouldBeNull();
        Sha(source).ShouldBe(sourceHash);
        Of(doc).ShouldBe(before);
        events.ShouldBe(0);
        Entries().ShouldBe(["izvor.dxf"]);
    }

    [Theory]
    [InlineData(CadSaveMode.SaveAs)]
    [InlineData(CadSaveMode.Save)]
    [InlineData(CadSaveMode.ExportCopy)]
    public void Odbijanje_Spline_TocnaPoruka_BezCommittera_BezDatoteka_ZaSveNacine(CadSaveMode mode)
    {
        var doc = WithSpline();
        var before = Of(doc);
        var committer = new ThrowingCommitter(new IOException("ne smije se pozvati"));

        var r = Core(doc, P("s.dxf"), committer, mode, ack: true, ext: true);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(SplineRefusal);
        r.Warnings.ShouldBeEmpty();
        r.Sha256.ShouldBeNull();
        committer.Calls.ShouldBe(0);
        Of(doc).ShouldBe(before);
        Entries().ShouldBeEmpty();
    }

    [Fact]
    public void NepotvrdjenGubitak_NepodrzaniEntiteti_TocnaPorukaIUpozorenje_BezDatoteke()
    {
        var doc = WithUnsupported();
        var before = Of(doc);
        var committer = new ThrowingCommitter(new IOException("ne smije se pozvati"));

        var r = Core(doc, P("a.dxf"), committer);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(UnsupportedAckError);
        r.Warnings.ShouldBe([UnsupportedWarning]);
        r.Sha256.ShouldBeNull();
        committer.Calls.ShouldBe(0);
        Of(doc).ShouldBe(before);
        Entries().ShouldBeEmpty();
    }

    [Fact]
    public void NepotvrdjenGubitak_SamoAtributi_TocnaPorukaIUpozorenje_BezDatoteke()
    {
        var doc = Doc();
        doc.RegisterEntityAttributeLoss(["boja"]);
        var before = Of(doc);
        var committer = new ThrowingCommitter(new IOException("ne smije se pozvati"));

        var r = Core(doc, P("a.dxf"), committer);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(AttributeAckError);
        r.Warnings.ShouldBe(["Atributi entiteta koji se NE prenose u izvoz: boja × 1 (zahvaćeno entiteta: 1 od 2)."]);
        committer.Calls.ShouldBe(0);
        Of(doc).ShouldBe(before);
        Entries().ShouldBeEmpty();
    }

    [Fact]
    public void NepotvrdjenGubitak_NepodrzaniIAtributi_PorukaJeOnaONepodrzanimaIUpozorenjaSuObaPoRedu()
    {
        var doc = WithUnsupported();
        doc.RegisterEntityAttributeLoss(["boja"]);

        var r = Core(doc, P("a.dxf"), new ThrowingCommitter(new IOException("ne smije se pozvati")));

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(UnsupportedAckError);
        r.Warnings.ShouldBe([UnsupportedWarning, "Atributi entiteta koji se NE prenose u izvoz: boja × 1 (zahvaćeno entiteta: 1 od 2)."]);
    }

    // ---- Spremi: provjere vezane datoteke ------------------------------------------------------------------------

    [Fact]
    public void Spremi_BezVeze_TocnaPoruka_UpozorenjaProcjeneSePrenose_BezDatoteke()
    {
        var plain = Doc();
        var r1 = CadDxfWriter.Write(plain, P("x.dxf"), mode: CadSaveMode.Save);
        r1.Success.ShouldBeFalse();
        r1.Error.ShouldBe(NotBoundError);
        r1.Warnings.ShouldBeEmpty();

        var lossy = WithUnsupported();
        var r2 = CadDxfWriter.Write(lossy, P("x.dxf"), mode: CadSaveMode.Save);
        r2.Success.ShouldBeFalse();
        r2.Error.ShouldBe(NotBoundError);
        r2.Warnings.ShouldBe([UnsupportedWarning]);

        Entries().ShouldBeEmpty();
        plain.FilePath.ShouldBeNull();
        lossy.FilePath.ShouldBeNull();
    }

    [Fact]
    public void Spremi_NaDrugaPutanjaOdVezane_TocnaPoruka_NitiJednaDatotekaSeNeMijenja()
    {
        var doc = Doc();
        var bound = P("a.dxf");
        CadDxfWriter.Write(doc, bound).Success.ShouldBeTrue();
        var boundHash = Sha(bound);
        doc.Add(L(7));
        var before = Of(doc);

        var r = CadDxfWriter.Write(doc, P("b.dxf"), mode: CadSaveMode.Save);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(OtherPathError);
        r.Warnings.ShouldBeEmpty();
        Sha(bound).ShouldBe(boundHash);
        Of(doc).ShouldBe(before);
        Entries().ShouldBe(["a.dxf"]);
    }

    [Fact]
    public void Spremi_VezanaDatotekaIzmijenjenaIzvana_TocnaPoruka_DatotekaIHashNetaknuti_ZatimPotvrdaPrepisuje()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        var rememberedHash = doc.FileSha256;
        File.AppendAllText(path, "\n0\nCOMMENT\n");
        var externalHash = Sha(path);
        doc.Add(L(7));
        var before = Of(doc);

        var refused = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);

        refused.Success.ShouldBeFalse();
        refused.Error.ShouldBe(ExternalChangeError);
        refused.Warnings.ShouldBeEmpty();
        Sha(path).ShouldBe(externalHash);
        doc.FileSha256.ShouldBe(rememberedHash);
        Of(doc).ShouldBe(before);

        var ok = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save, acknowledgeExternalChange: true);

        ok.Success.ShouldBeTrue();
        Sha(path).ShouldNotBe(externalHash);
        doc.FileSha256.ShouldBe(Sha(path));
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Spremi_VezanaDatotekaNestala_IstaPoruka_DatotekaSeNeStvaraBezPotvrde()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        File.Delete(path);
        doc.Add(L(7));
        var before = Of(doc);

        var r = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(ExternalChangeError);
        File.Exists(path).ShouldBeFalse();
        Of(doc).ShouldBe(before);
    }

    // ---- redoslijed provjera (opisuje danasnji poredak) ----------------------------------------------------------------

    [Fact]
    public void Redoslijed_ProcjenaPrijeProvjeraNacina_SplineBezVezePrijavljujeSpline()
    {
        var r = CadDxfWriter.Write(WithSpline(), P("x.dxf"), mode: CadSaveMode.Save);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(SplineRefusal);
        r.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Redoslijed_VezaPrijePotvrdeGubitka_SpremiBezVezeNeTrazi_PotvrduGubitka()
    {
        var doc = Doc();
        doc.RegisterEntityAttributeLoss(["boja"]);

        var r = CadDxfWriter.Write(doc, P("x.dxf"), mode: CadSaveMode.Save);

        r.Error.ShouldBe(NotBoundError);
        r.Warnings.ShouldBe(["Atributi entiteta koji se NE prenose u izvoz: boja × 1 (zahvaćeno entiteta: 1 od 2)."]);
    }

    [Fact]
    public void Redoslijed_VanjskaIzmjenaPrijePotvrdeGubitka_ZatimGubitak()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        doc.RegisterEntityAttributeLoss(["boja"]);
        File.AppendAllText(path, "\n0\nCOMMENT\n");

        var first = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);
        first.Error.ShouldBe(ExternalChangeError);

        var second = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save, acknowledgeExternalChange: true);
        second.Success.ShouldBeFalse();
        second.Error.ShouldBe(AttributeAckError);

        var third = CadDxfWriter.Write(doc, path, acknowledgeUnsupported: true, mode: CadSaveMode.Save, acknowledgeExternalChange: true);
        third.Success.ShouldBeTrue();
    }

    // ---- neuspjeh pri zapisu -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("io")]
    [InlineData("opce")]
    public void Neuspjeh_Commit_NaPostojecemOdredistu_TocnaPoruka_OdredisteNetaknuto_BezPrivremenih_StanjeBezPromjene(string vrsta)
    {
        var dest = P("postoji.dxf");
        CadDxfWriter.Write(Doc(), dest, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var destHash = Sha(dest);
        var doc = Doc();
        var before = Of(doc);
        var events = 0;
        doc.StateChanged += (_, _) => events++;
        Exception error = vrsta == "io" ? new IOException("disk pun") : new InvalidOperationException("opca greska");
        var committer = new ThrowingCommitter(error);

        var r = Core(doc, dest, committer);

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(Prefix + error.Message);
        r.Warnings.ShouldBeEmpty();
        r.Sha256.ShouldBeNull();
        committer.Calls.ShouldBe(1);
        Sha(dest).ShouldBe(destHash);
        Entries().ShouldBe(["postoji.dxf"]);
        Of(doc).ShouldBe(before);
        events.ShouldBe(0);
    }

    [Fact]
    public void Neuspjeh_Commit_NaNovomOdredistu_NemaDatoteke_NemaPrivremenih()
    {
        var doc = Doc();
        var before = Of(doc);

        var r = Core(doc, P("novo.dxf"), new ThrowingCommitter(new IOException("disk pun")));

        r.Success.ShouldBeFalse();
        r.Error.ShouldBe(Prefix + "disk pun");
        Entries().ShouldBeEmpty();
        Of(doc).ShouldBe(before);
    }

    [Fact]
    public void Neuspjeh_Zamjena_ZakljucanogOdredista_NaWindowsima_TocanPrefiks_StaroNetaknuto_BezOstataka()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dest = P("zakljucano.dxf");
        CadDxfWriter.Write(Doc(), dest, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var destHash = Sha(dest);
        var doc = Doc();
        var before = Of(doc);

        CadWriteResult r;
        using (new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            r = CadDxfWriter.Write(doc, dest);
        }

        r.Success.ShouldBeFalse();
        r.Error.ShouldNotBeNull().ShouldStartWith(Prefix);
        r.Warnings.ShouldBeEmpty();
        r.Sha256.ShouldBeNull();
        Sha(dest).ShouldBe(destHash);
        Entries().ShouldBe(["zakljucano.dxf"]);
        Of(doc).ShouldBe(before);
    }

    [Fact]
    public void Commit_PoziveSeTekPoslijeSvihProvjera_ISPrivremenomDatotekomUIstojMapi()
    {
        var doc = Doc();
        var dest = P("novo.dxf");
        var committer = new RecordingCommitter();

        var r = Core(doc, dest, committer);

        r.Success.ShouldBeTrue();
        committer.Calls.ShouldBe(1);
        committer.Destination.ShouldBe(dest);
        Path.GetDirectoryName(committer.Temp).ShouldBe(Path.GetDirectoryName(Path.GetFullPath(dest)));
        Path.GetFileName(committer.Temp)!.StartsWith('.').ShouldBeTrue();
        Path.GetFileName(committer.Temp)!.EndsWith(".tmp", StringComparison.Ordinal).ShouldBeTrue();
        committer.TempExisted.ShouldBeTrue();
        committer.TempHash.ShouldBe(r.Sha256, "hash se racuna nad privremenom datotekom prije zamjene");
        File.Exists(committer.Temp).ShouldBeFalse();
        Entries().ShouldBe(["novo.dxf"]);
    }

    [Fact]
    public void Revizija_SnimljenaPrijeZapisa_IzmjenaTijekomZapisaOstavljaDokumentDirty()
    {
        var doc = Doc();
        var revisionAtStart = doc.Revision;

        var r = Core(doc, P("a.dxf"), new MutatingCommitter(doc));

        r.Success.ShouldBeTrue();
        doc.FilePath.ShouldBe(Path.GetFullPath(P("a.dxf")));
        doc.SavedRevision.ShouldBe(revisionAtStart);
        doc.Revision.ShouldBe(revisionAtStart + 1);
        doc.IsDirty.ShouldBeTrue();
    }

    // ---- DxfCadDocumentSaver (omot nad writerom) -----------------------------------------------------------------------

    [Fact]
    public void Saver_Save_PreslikavaRezultatIPotvrdeJedanNaJedan()
    {
        var saver = new DxfCadDocumentSaver();
        var doc = WithUnsupported();

        var refused = saver.Save(doc, P("a.dxf"), new CadSaveRequest(CadSaveMode.SaveAs));
        refused.Success.ShouldBeFalse();
        refused.Error.ShouldBe(UnsupportedAckError);
        refused.Warnings.ShouldBe([UnsupportedWarning]);
        refused.Sha256.ShouldBeNull();
        File.Exists(P("a.dxf")).ShouldBeFalse();

        var ok = saver.Save(doc, P("a.dxf"), new CadSaveRequest(CadSaveMode.SaveAs, AcknowledgeLoss: true));
        ok.Success.ShouldBeTrue();
        ok.Error.ShouldBeNull();
        ok.Warnings.ShouldBe([UnsupportedWarning]);
        ok.Sha256.ShouldBe(Sha(P("a.dxf")));
        doc.FilePath.ShouldBe(Path.GetFullPath(P("a.dxf")));

        doc.Add(L(7));
        File.AppendAllText(P("a.dxf"), "\n0\nCOMMENT\n");
        var external = saver.Save(doc, P("a.dxf"), new CadSaveRequest(CadSaveMode.Save, AcknowledgeLoss: true));
        external.Success.ShouldBeFalse();
        external.Error.ShouldBe(ExternalChangeError);

        var confirmed = saver.Save(doc, P("a.dxf"), new CadSaveRequest(CadSaveMode.Save, AcknowledgeLoss: true, AcknowledgeExternalChange: true));
        confirmed.Success.ShouldBeTrue();
    }

    [Fact]
    public void Saver_Assess_JeIstaKaoPolitika()
    {
        var saver = new DxfCadDocumentSaver();
        var doc = WithUnsupported();
        doc.RegisterEntityAttributeLoss(["boja"]);

        var viaSaver = saver.Assess(doc, P("a.dxf"));
        var viaPolicy = CadExportPolicy.Assess(doc, P("a.dxf"));

        viaSaver.Allowed.ShouldBe(viaPolicy.Allowed);
        viaSaver.RequiresAcknowledgement.ShouldBe(viaPolicy.RequiresAcknowledgement);
        viaSaver.RefusalReason.ShouldBe(viaPolicy.RefusalReason);
        viaSaver.Warnings.ShouldBe(viaPolicy.Warnings);
        viaSaver.Allowed.ShouldBeTrue();
        viaSaver.RequiresAcknowledgement.ShouldBeTrue();
    }

    [Fact]
    public void Saver_CheckBoundFile_NotBound_Unchanged_Changed_Missing()
    {
        var saver = new DxfCadDocumentSaver();
        var doc = Doc();
        saver.CheckBoundFile(doc).ShouldBe(CadBoundFileState.NotBound);

        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        saver.CheckBoundFile(doc).ShouldBe(CadBoundFileState.Unchanged);

        File.AppendAllText(path, "\n0\nCOMMENT\n");
        saver.CheckBoundFile(doc).ShouldBe(CadBoundFileState.Changed);

        File.Delete(path);
        saver.CheckBoundFile(doc).ShouldBe(CadBoundFileState.Missing);
    }
}
