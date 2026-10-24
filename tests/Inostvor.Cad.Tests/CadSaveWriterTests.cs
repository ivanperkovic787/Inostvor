using System.Diagnostics;
using System.Security.Cryptography;
using Inostvor.Cad.Dxf;
using Shouldly;
using Xunit;
using Xunit.Abstractions;

namespace Inostvor.Cad.Tests;

/// <summary>
/// Spremi / Spremi kao / izvoz kopije kroz <see cref="CadDxfWriter"/>: stanje se mijenja samo na uspjeh, zaštita izvora (i nakon vezanja),
/// SHA-256 vezane datoteke, determinističko ubrizgavanje neuspjeha zamjene.
/// </summary>
public sealed class CadSaveWriterTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-save-" + Guid.NewGuid().ToString("N"));

    public CadSaveWriterTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        // Junction se brise zasebno (nerekurzivno): rekurzivno brisanje pada na reparse-point direktorijima.
        foreach (var d in Directory.EnumerateDirectories(_dir))
        {
            if (new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(d, recursive: false);
            }
        }

        Directory.Delete(_dir, recursive: true);
    }

    private string P(params string[] parts) => Path.Combine([_dir, .. parts]);

    private static CadLine L(double y = 0) => new(0, "0", new CadPoint(0, y), new CadPoint(10, y));

    private static CadDocument Doc(int lines = 2)
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("0"));
        for (var i = 0; i < lines; i++)
        {
            d.Add(L(i));
        }

        return d;
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static CadSpline OneSpline() => new(
        0, "0", 1, [0, 0, 1, 1], [new CadPoint(0, 0), new CadPoint(10, 0)], null, false,
        [new CadPoint(0, 0), new CadPoint(10, 0)], 0.001);

    /// <summary>Stvara izvorni crtez na disku i vraca ucitani dokument (SourcePath = ta datoteka, dokument cist).</summary>
    private CadDocument LoadedSource(out string sourcePath, string name = "izvor.dxf")
    {
        sourcePath = P(name);
        CadDxfWriter.Write(Doc(), sourcePath, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var read = CadDxfReader.Read(sourcePath);
        read.Success.ShouldBeTrue(read.Error);
        return read.Document!;
    }

    private static bool Mklink(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c mklink " + arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            p!.WaitForExit();
            return p.ExitCode == 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private sealed class ThrowingCommitter : ICadFileCommitter
    {
        public ICadCommit Commit(string tempPath, string destinationPath) => throw new IOException("ubrizgana greska zamjene");
    }

    private sealed class CorruptingCommitter : ICadFileCommitter
    {
        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            File.WriteAllText(destinationPath, "pokvareni sadrzaj");
            File.Delete(tempPath);
            return new UnmanagedCommit(destinationPath);
        }
    }

    private sealed class MutatingCommitter(CadDocument document) : ICadFileCommitter
    {
        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            document.Add(new CadLine(0, "0", new CadPoint(99, 99), new CadPoint(100, 100))); // izmjena TIJEKOM zapisa
            return new AtomicFileCommitter().Commit(tempPath, destinationPath);
        }
    }

    private static CadWriteResult Core(CadDocument d, string dest, ICadFileCommitter c, CadSaveMode mode = CadSaveMode.SaveAs, bool ack = true, bool ext = false)
        => CadDxfWriter.WriteCore(d, dest, ack, CadDxfVersion.R2004, mode, ext, c);

    // ---- Spremi kao / Spremi / izvoz kopije ---------------------------------------------------------------------

    [Fact]
    public void SpremiKao_Uspjeh_VezeDokument_Hash_ICisti()
    {
        var doc = Doc();
        var dest = P("novo.dxf");

        var r = CadDxfWriter.Write(doc, dest, mode: CadSaveMode.SaveAs);

        r.Success.ShouldBeTrue(r.Error);
        doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        doc.FileSha256.ShouldBe(Sha(dest));
        r.Sha256.ShouldBe(Sha(dest));
        doc.IsDirty.ShouldBeFalse();
        Directory.GetFiles(_dir).Length.ShouldBe(1, "nema privremenih ni sigurnosnih datoteka");
    }

    [Fact]
    public void Spremi_BezVeze_Greska_BezZapisa()
    {
        var doc = Doc();

        var r = CadDxfWriter.Write(doc, P("x.dxf"), mode: CadSaveMode.Save);

        r.Success.ShouldBeFalse();
        File.Exists(P("x.dxf")).ShouldBeFalse();
        doc.FilePath.ShouldBeNull();
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Spremi_NaDrugaPutanjaOdVezane_Greska()
    {
        var doc = Doc();
        CadDxfWriter.Write(doc, P("a.dxf")).Success.ShouldBeTrue();
        doc.Add(L(7));

        var r = CadDxfWriter.Write(doc, P("b.dxf"), mode: CadSaveMode.Save);

        r.Success.ShouldBeFalse();
        File.Exists(P("b.dxf")).ShouldBeFalse();
        doc.FilePath.ShouldBe(Path.GetFullPath(P("a.dxf")));
        doc.IsDirty.ShouldBeTrue();
    }

    [Fact]
    public void Spremi_NepromijenjenaVezanaDatoteka_Prepisuje_IAzuriraHash()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        var firstHash = doc.FileSha256;
        doc.Add(L(9));

        var r = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);

        r.Success.ShouldBeTrue(r.Error);
        doc.IsDirty.ShouldBeFalse();
        doc.FileSha256.ShouldNotBe(firstHash);
        doc.FileSha256.ShouldBe(Sha(path));
        Directory.GetFiles(_dir).Length.ShouldBe(1, "sigurnosna kopija se brise nakon uspjeha");
    }

    [Fact]
    public void Spremi_VezanaDatotekaIzmijenjenaIzvana_TrziPotvrdu_BezNjeNeDira_SNjomPrepisuje()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        var hashBefore = doc.FileSha256;
        File.AppendAllText(path, "\n0\nCOMMENT\n"); // izmjena izvana
        var externalHash = Sha(path);
        doc.Add(L(9));

        var refused = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);

        refused.Success.ShouldBeFalse();
        Sha(path).ShouldBe(externalHash, "bez potvrde datoteka ostaje netaknuta");
        doc.FileSha256.ShouldBe(hashBefore, "zapamceni hash se ne mijenja pri neuspjehu");
        doc.IsDirty.ShouldBeTrue();

        var ok = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save, acknowledgeExternalChange: true);

        ok.Success.ShouldBeTrue(ok.Error);
        Sha(path).ShouldNotBe(externalHash);
        doc.FileSha256.ShouldBe(Sha(path));
        doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void Spremi_VezanaDatotekaNestala_TrziPotvrdu()
    {
        var doc = Doc();
        var path = P("radna.dxf");
        CadDxfWriter.Write(doc, path).Success.ShouldBeTrue();
        File.Delete(path);
        doc.Add(L(9));

        var refused = CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save);

        refused.Success.ShouldBeFalse();
        File.Exists(path).ShouldBeFalse();
        CadDxfWriter.Write(doc, path, mode: CadSaveMode.Save, acknowledgeExternalChange: true).Success.ShouldBeTrue();
    }

    [Fact]
    public void IzvozKopije_NeVezePutanju_NeMijenjaDirty_AliVracaHash()
    {
        var doc = Doc();
        var dest = P("kopija.dxf");

        var r = CadDxfWriter.Write(doc, dest, mode: CadSaveMode.ExportCopy);

        r.Success.ShouldBeTrue(r.Error);
        r.Sha256.ShouldBe(Sha(dest));
        doc.FilePath.ShouldBeNull();
        doc.FileSha256.ShouldBeNull();
        doc.IsDirty.ShouldBeTrue("kopija ne cisti dirty");
    }

    // ---- neuspjeh ne mijenja nista -------------------------------------------------------------------------------

    private static void AssertUnchanged(CadDocument doc, string? path, string? hash, long saved, bool dirty)
    {
        doc.FilePath.ShouldBe(path);
        doc.FileSha256.ShouldBe(hash);
        doc.SavedRevision.ShouldBe(saved);
        doc.IsDirty.ShouldBe(dirty);
    }

    [Fact]
    public void Neuspjeh_Spline_NeMijenjaNista()
    {
        var doc = Doc();
        CadDxfWriter.Write(doc, P("radna.dxf")).Success.ShouldBeTrue();
        doc.Add(OneSpline());
        var (path, hash, saved) = (doc.FilePath, doc.FileSha256, doc.SavedRevision);

        foreach (var mode in new[] { CadSaveMode.SaveAs, CadSaveMode.Save, CadSaveMode.ExportCopy })
        {
            var r = CadDxfWriter.Write(doc, mode == CadSaveMode.SaveAs ? P("druga.dxf") : P("radna.dxf"), acknowledgeUnsupported: true, mode: mode, acknowledgeExternalChange: true);
            r.Success.ShouldBeFalse();
            r.Error.ShouldNotBeNull().ShouldContain("SPLINE");
        }

        AssertUnchanged(doc, path, hash, saved, dirty: true);
        File.Exists(P("druga.dxf")).ShouldBeFalse();
    }

    [Fact]
    public void Neuspjeh_NepotvrdjenGubitakAtributa_NeMijenjaNista_IBezDatoteke()
    {
        var doc = Doc();
        doc.RegisterEntityAttributeLoss(["boja"]);
        var saved0 = doc.SavedRevision;

        var r = CadDxfWriter.Write(doc, P("a.dxf"));

        r.Success.ShouldBeFalse();
        r.Warnings.ShouldNotBeEmpty();
        File.Exists(P("a.dxf")).ShouldBeFalse();
        AssertUnchanged(doc, null, null, saved0, dirty: true);
    }

    [Fact]
    public void Neuspjeh_UbrizganaGreskaZamjene_PostojeceOdredisteNetaknuto_BezPrivremenih_StanjeNeMijenjano()
    {
        var doc = Doc();
        var saved0 = doc.SavedRevision;
        var dest = P("postojece.dxf");
        CadDxfWriter.Write(Doc(5), dest, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var before = Sha(dest);

        var r = Core(doc, dest, new ThrowingCommitter());

        r.Success.ShouldBeFalse();
        r.Error.ShouldNotBeNull().ShouldContain("ubrizgana");
        Sha(dest).ShouldBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1, "privremena datoteka mora biti obrisana");
        AssertUnchanged(doc, null, null, saved0, dirty: true);
    }

    [Fact]
    public void Neuspjeh_ZapisanaDatotekaNeOdgovaraPrivremenoj_PrijavljujeSe_IStanjeSeNeMijenja()
    {
        var doc = Doc();
        var saved0 = doc.SavedRevision;
        var dest = P("a.dxf");

        var r = Core(doc, dest, new CorruptingCommitter());

        r.Success.ShouldBeFalse();
        r.Error.ShouldNotBeNull().ShouldContain("SHA-256");
        AssertUnchanged(doc, null, null, saved0, dirty: true);
    }

    [Fact]
    public void Neuspjeh_ZakljucanoPostojeceOdredisteNaWindowsima_OstavljaStaroIStanje()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var doc = Doc();
        var saved0 = doc.SavedRevision;
        var dest = P("zakljucano.dxf");
        CadDxfWriter.Write(Doc(5), dest, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var before = Sha(dest);

        CadWriteResult r;
        using (new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            r = CadDxfWriter.Write(doc, dest);
        }

        r.Success.ShouldBeFalse();
        Sha(dest).ShouldBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1);
        AssertUnchanged(doc, null, null, saved0, dirty: true);
    }

    [Fact]
    public void IzmjenaTijekomZapisa_VezePutanju_ArevizijaJeSamoZapisana_DokumentOstajeDirty()
    {
        var doc = Doc();
        var revisionBefore = doc.Revision;
        var dest = P("a.dxf");

        var r = Core(doc, dest, new MutatingCommitter(doc));

        r.Success.ShouldBeTrue(r.Error);
        doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        doc.SavedRevision.ShouldBe(revisionBefore);
        doc.Revision.ShouldBe(revisionBefore + 1);
        doc.IsDirty.ShouldBeTrue();
    }

    // ---- stvarna zamjena ------------------------------------------------------------------------------------------

    [Fact]
    public void Zamjena_PostojecegNepraznog_Uspijeva_BezOstataka()
    {
        var dest = P("a.dxf");
        CadDxfWriter.Write(Doc(5), dest, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var before = Sha(dest);

        var r = CadDxfWriter.Write(Doc(1), dest);

        r.Success.ShouldBeTrue(r.Error);
        Sha(dest).ShouldNotBe(before);
        Directory.GetFiles(_dir).Length.ShouldBe(1);
    }

    [Fact]
    public void Zamjena_PraznogOdredista_KaoSavePicker_Uspijeva()
    {
        var dest = P("prazno.dxf");
        File.WriteAllBytes(dest, []);

        var r = CadDxfWriter.Write(Doc(), dest);

        r.Success.ShouldBeTrue(r.Error);
        new FileInfo(dest).Length.ShouldBeGreaterThan(0);
        Directory.GetFiles(_dir).Length.ShouldBe(1);
    }

    // ---- zastita izvornika ----------------------------------------------------------------------------------------

    private static void AssertSourceProtected(CadDocument doc, string sourcePath, string alias, CadSaveMode mode = CadSaveMode.SaveAs)
    {
        var before = Sha(sourcePath);
        var assess = CadExportPolicy.Assess(doc, alias);
        assess.Allowed.ShouldBeFalse(alias);

        var r = CadDxfWriter.Write(doc, alias, acknowledgeUnsupported: true, mode: mode, acknowledgeExternalChange: true);

        r.Success.ShouldBeFalse(alias);
        Sha(sourcePath).ShouldBe(before, "izvorni crtez mora ostati bitovno isti");
    }

    [Fact]
    public void Izvor_ZapisanDrugacije_RelativniSegmenti_Odbijeno()
    {
        var doc = LoadedSource(out var source);
        Directory.CreateDirectory(P("pod"));

        AssertSourceProtected(doc, source, Path.Combine(_dir, "pod", "..", "izvor.dxf"));
    }

    [Fact]
    public void Izvor_VelikaMalaSlova_OdbijenoNaWindowsima()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var doc = LoadedSource(out var source);

        AssertSourceProtected(doc, source, P("IZVOR.DXF"));
    }

    [Fact]
    public void Izvor_PrekoJunctiona_Odbijeno()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(P("stvarna"));
        var doc = LoadedSource(out var source, Path.Combine("stvarna", "izvor.dxf"));
        if (!Mklink($"/J \"{P("veza")}\" \"{P("stvarna")}\""))
        {
            _out.WriteLine("junction se ne moze stvoriti u ovom okruzenju - test preskocen");
            return;
        }

        AssertSourceProtected(doc, source, P("veza", "izvor.dxf"));
    }

    [Fact]
    public void Izvor_PrekoTvrdePoveznice_Odbijeno()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var doc = LoadedSource(out var source);
        if (!Mklink($"/H \"{P("tvrda.dxf")}\" \"{source}\""))
        {
            _out.WriteLine("tvrda poveznica se ne moze stvoriti - test preskocen");
            return;
        }

        AssertSourceProtected(doc, source, P("tvrda.dxf"));
    }

    [Fact]
    public void Izvor_PrekoSimbolickePoveznice_Odbijeno()
    {
        var doc = LoadedSource(out var source);
        try
        {
            File.CreateSymbolicLink(P("simbolicka.dxf"), source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            _out.WriteLine("simbolicka poveznica se ne moze stvoriti (privilegije) - test preskocen");
            return;
        }

        AssertSourceProtected(doc, source, P("simbolicka.dxf"));
    }

    [Fact]
    public void Izvor_NijeMoguceUtvrditiIdentitet_ZapisSeOdbija_NaWindowsima()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var doc = LoadedSource(out var source);
        var other = P("drugo.dxf");
        CadDxfWriter.Write(Doc(4), other, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var otherBefore = Sha(other);

        CadExportAssessment assess;
        using (new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.None)) // izvor zakljucan: identitet se ne moze provjeriti
        {
            assess = CadExportPolicy.Assess(doc, other);
        }

        assess.Allowed.ShouldBeFalse();
        assess.RefusalReason.ShouldNotBeNull().ShouldContain("pouzdano");
        Sha(other).ShouldBe(otherBefore);
    }

    [Fact]
    public void Izvor_DrugaPostojecaDatoteka_JeDopustenaIZamjenjuje()
    {
        var doc = LoadedSource(out var source);
        var other = P("drugo.dxf");
        CadDxfWriter.Write(Doc(4), other, mode: CadSaveMode.ExportCopy).Success.ShouldBeTrue();
        var sourceBefore = Sha(source);

        var assess = CadExportPolicy.Assess(doc, other);
        var r = CadDxfWriter.Write(doc, other);

        assess.Allowed.ShouldBeTrue(assess.RefusalReason);
        r.Success.ShouldBeTrue(r.Error);
        Sha(source).ShouldBe(sourceBefore);
    }

    [Fact]
    public void Izvor_ZastitaVrijediINakonVezanja_VezanaDatotekaZamijenjenaTvrdomPoveznicomNaIzvor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var doc = LoadedSource(out var source);
        var bound = P("radna.dxf");
        CadDxfWriter.Write(doc, bound).Success.ShouldBeTrue();
        File.Delete(bound);
        if (!Mklink($"/H \"{bound}\" \"{source}\""))
        {
            _out.WriteLine("tvrda poveznica se ne moze stvoriti - test preskocen");
            return;
        }

        doc.Add(L(50));
        AssertSourceProtected(doc, source, bound, CadSaveMode.Save);
    }

    // ---- mjerenje trajanja (bez pragova) ---------------------------------------------------------------------------

    [Theory]
    [InlineData(2000)]
    [InlineData(50000)]
    public void Mjerenje_TrajanjaZapisa_SinkronoNaCallerNiti(int lines)
    {
        var doc = Doc(lines);
        var dest = P("veliko.dxf");

        var sw = Stopwatch.StartNew();
        var r = CadDxfWriter.Write(doc, dest);
        sw.Stop();

        r.Success.ShouldBeTrue(r.Error);
        _out.WriteLine($"{lines} entiteta: zapis (netDxf + SHA-256 + zamjena + provjera) {sw.ElapsedMilliseconds} ms, {new FileInfo(dest).Length} B");
    }
}
