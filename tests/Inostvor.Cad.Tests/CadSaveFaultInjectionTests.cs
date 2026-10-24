using System.Security.Cryptography;
using System.Text;
using Shouldly;
using Xunit;

namespace Inostvor.Cad.Tests;

/// <summary>
/// KORAK 0c: ubrizgavanje kvarova u TOČNO ODREĐENU operaciju i fazu spremanja (zamjena, provjera, vraćanje, čišćenje). Svaki test dokazuje:
/// (1) da se ubrizgani kvar stvarno pokrenuo, točno jednom, na predviđenoj operaciji (<c>Fired</c>);
/// (2) da je nastao u pravoj fazi (redoslijed imenovanih prekretnica u dnevniku operacija, ne cijeli slijed);
/// (3) stvarni sadržaj i SHA-256 datoteka na disku te točan skup pomoćnih datoteka (poruka imenuje SAMO one koje postoje);
/// (4) stanje dokumenta i broj događaja <c>StateChanged</c>. Broj poziva <c>MarkSavedTo</c> nije izravno mjerljiv (zapečaćeni
/// <see cref="CadDocument"/>), zato svaki test prvo dokazuje da bi poziv bio VIDLJIV (dokument prljav i nevezan).
/// </summary>
public sealed class CadSaveFaultInjectionTests : IDisposable
{
    private const string Prefix = "Izvoz nije uspio: ";
    private const string MismatchText = "Zapisana datoteka ne odgovara privremenoj (provjera SHA-256 nije prošla).";
    private const string RestoredTail = " Prethodno stanje odredišta vraćeno je i provjereno.";
    private const string PriorText = "PRETHODNI-SADRZAJ-ODREDISTA";
    private const string NewText = "NOVI-SADRZAJ-ZAPISA";
    private const string GarbageText = "OSTECENI-SADRZAJ";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "inostvor-cad-fault-" + Guid.NewGuid().ToString("N"));

    public CadSaveFaultInjectionTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    private static string ShaOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    // ---- ubrizgavanje kvarova ------------------------------------------------------------------------------------

    private enum RuleKind
    {
        Fail,
        FailAfter,
        Skip,
        HashNull,
        After,
    }

    private sealed class Rule
    {
        public required string Op { get; init; }

        public required string Role { get; init; }

        public required int Occurrence { get; init; }

        public required RuleKind Kind { get; init; }

        public Exception? Error { get; init; }

        public Action<string[]>? Hook { get; init; }
    }

    /// <summary>
    /// Fizičke operacije uz dnevnik i pravila kvara po (operacija, uloga, redni broj). Uloge: <c>Dest</c>, <c>Backup</c> (.bak),
    /// <c>RestoreTmp</c> (.restore), <c>Temp</c> (.tmp); za dvije putanje „izvor&gt;odredište". Redni broj se broji po (operacija, uloga).
    /// </summary>
    private sealed class FaultOps : ICadFileOps
    {
        private readonly PhysicalCadFileOps _inner = PhysicalCadFileOps.Instance;
        private readonly List<Rule> _rules = [];
        private readonly Dictionary<string, int> _counts = [];

        public List<string> Log { get; } = [];

        /// <summary>Samo stvarni KVAROVI (ne i pomoćni zahvati koji oštećuju sadržaj).</summary>
        public List<string> Fired { get; } = [];

        /// <summary>Sve pomoćne datoteke koje je committer ikad dotaknuo (za provjeru da poruka NE imenuje nepostojeće).</summary>
        public HashSet<string> SeenAux { get; } = new(StringComparer.Ordinal);

        public FaultOps Fail(string op, string role, Exception? error = null, int occurrence = 1, Action<string[]>? before = null)
        {
            _rules.Add(new Rule { Op = op, Role = role, Occurrence = occurrence, Kind = RuleKind.Fail, Error = error, Hook = before });
            return this;
        }

        public FaultOps FailAfter(string op, string role, Exception? error = null, int occurrence = 1, Action<string[]>? after = null)
        {
            _rules.Add(new Rule { Op = op, Role = role, Occurrence = occurrence, Kind = RuleKind.FailAfter, Error = error, Hook = after });
            return this;
        }

        public FaultOps Skip(string op, string role, int occurrence = 1)
        {
            _rules.Add(new Rule { Op = op, Role = role, Occurrence = occurrence, Kind = RuleKind.Skip });
            return this;
        }

        public FaultOps HashNull(string role, int occurrence = 1, Action<string[]>? before = null)
        {
            _rules.Add(new Rule { Op = "Hash", Role = role, Occurrence = occurrence, Kind = RuleKind.HashNull, Hook = before });
            return this;
        }

        public FaultOps After(string op, string role, Action<string[]> hook, int occurrence = 1)
        {
            _rules.Add(new Rule { Op = op, Role = role, Occurrence = occurrence, Kind = RuleKind.After, Hook = hook });
            return this;
        }

        public bool Exists(string path) => Do("Exists", Role(path), [path], () => _inner.Exists(path));

        public long Length(string path) => Do("Length", Role(path), [path], () => _inner.Length(path));

        public string? Hash(string path) => Do("Hash", Role(path), [path], () => _inner.Hash(path));

        public void Copy(string source, string destination)
            => Void("Copy", Role(source) + ">" + Role(destination), [source, destination], () => _inner.Copy(source, destination));

        public void ReplaceFile(string source, string destination)
            => Void("ReplaceFile", Role(source) + ">" + Role(destination), [source, destination], () => _inner.ReplaceFile(source, destination));

        public void Move(string source, string destination)
            => Void("Move", Role(source) + ">" + Role(destination), [source, destination], () => _inner.Move(source, destination));

        public void Delete(string path) => Void("Delete", Role(path), [path], () => _inner.Delete(path));

        public void Truncate(string path) => Void("Truncate", Role(path), [path], () => _inner.Truncate(path));

        private string Role(string path)
        {
            var name = Path.GetFileName(path);
            string role;
            if (name.EndsWith(".bak", StringComparison.Ordinal))
            {
                role = "Backup";
            }
            else if (name.EndsWith(".restore", StringComparison.Ordinal))
            {
                role = "RestoreTmp";
            }
            else if (name.EndsWith(".tmp", StringComparison.Ordinal))
            {
                role = "Temp";
            }
            else
            {
                role = "Dest";
            }

            if (role != "Dest")
            {
                SeenAux.Add(path);
            }

            return role;
        }

        private void Void(string op, string role, string[] paths, Action real) => Do(op, role, paths, () =>
        {
            real();
            return true;
        });

        private T Do<T>(string op, string role, string[] paths, Func<T> real)
        {
            var key = op + ":" + role;
            var n = _counts.GetValueOrDefault(key) + 1;
            _counts[key] = n;
            var id = key + "#" + n;
            Log.Add(id);
            var rule = _rules.Find(r => r.Op == op && r.Role == role && r.Occurrence == n);
            if (rule is null)
            {
                var value = real();
                Log.Add(id + "=ok");
                return value;
            }

            switch (rule.Kind)
            {
                case RuleKind.Fail:
                    rule.Hook?.Invoke(paths);
                    Fired.Add(id);
                    Log.Add(id + "=FAIL");
                    throw rule.Error ?? new IOException("ubrizgana greska: " + id);
                case RuleKind.FailAfter:
                    real();
                    rule.Hook?.Invoke(paths);
                    Fired.Add(id);
                    Log.Add(id + "=FAIL-AFTER");
                    throw rule.Error ?? new IOException("ubrizgana greska: " + id);
                case RuleKind.Skip:
                case RuleKind.HashNull:
                    rule.Hook?.Invoke(paths);
                    Fired.Add(id);
                    Log.Add(id + "=SKIPPED");
                    return default!;
                default:
                    var result = real();
                    rule.Hook?.Invoke(paths);
                    Log.Add(id + "=ok+HOOK");
                    return result;
            }
        }
    }

    // ---- priprema i pomoćne provjere ---------------------------------------------------------------------------

    private sealed record State(string? Path, string? Sha, long Saved, long Revision, bool Dirty);

    private static State Of(CadDocument d) => new(d.FilePath, d.FileSha256, d.SavedRevision, d.Revision, d.IsDirty);

    private sealed record Outcome(CadSaveResult Result, CadDocument Doc, State Before, int Events);

    private static CadDocument Doc()
    {
        var d = new CadDocument();
        d.AddLayer(new CadLayer("0"));
        d.Add(new CadLine(0, "0", new CadPoint(0, 0), new CadPoint(10, 0)));
        return d;
    }

    private static string? WriteNew(CadDocument document, string temp)
    {
        File.WriteAllText(temp, NewText);
        return null;
    }

    /// <summary>Prethodno stanje odredišta: <c>sadrzaj</c> (ne-prazna datoteka), <c>prazno</c> (placeholder) ili <c>novo</c> (ne postoji).</summary>
    private string Prepare(string kind, string name)
    {
        var path = P(name);
        if (kind == "sadrzaj")
        {
            File.WriteAllText(path, PriorText);
        }
        else if (kind == "prazno")
        {
            File.WriteAllBytes(path, []);
        }

        return path;
    }

    private static Outcome Run(
        string dest,
        ICadFileOps ops,
        CadSaveMode mode = CadSaveMode.SaveAs,
        Action<CadDocument, string, long, string>? markSaved = null,
        Func<CadDocument, string, string?>? serialize = null,
        ICadFileCommitter? committer = null,
        Action<CadDocument>? arrange = null)
    {
        var doc = Doc();
        var events = 0;
        doc.StateChanged += (_, _) => events++; // PRVI pretplatnik: broji i kad kasniji obrađivač baci iznimku
        arrange?.Invoke(doc);
        var before = Of(doc);

        // preduvjet: da je MarkSavedTo pozvan, promjena bi bila VIDLJIVA (nevezan i prljav dokument)
        before.Path.ShouldBeNull();
        before.Dirty.ShouldBeTrue();

        var result = CadSavePipeline.Execute(
            doc, dest, new CadSaveRequest(mode, AcknowledgeLoss: true), serialize ?? WriteNew, committer ?? new AtomicFileCommitter(ops), markSaved);
        return new Outcome(result, doc, before, events);
    }

    private static void AssertFailed(Outcome o)
    {
        o.Result.Success.ShouldBeFalse();
        o.Result.Sha256.ShouldBeNull();
        o.Result.PostSaveNotice.ShouldBeNull();
        Of(o.Doc).ShouldBe(o.Before);
        o.Events.ShouldBe(0);
    }

    private static void AssertState(string dest, string kind)
    {
        if (kind == "sadrzaj")
        {
            Sha(dest).ShouldBe(ShaOf(PriorText));
        }
        else if (kind == "prazno")
        {
            File.Exists(dest).ShouldBeTrue();
            new FileInfo(dest).Length.ShouldBe(0);
        }
        else
        {
            File.Exists(dest).ShouldBeFalse();
        }
    }

    private string[] Aux(string dest)
        => Directory.GetFileSystemEntries(_dir).Where(p => !string.Equals(p, dest, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).ToArray();

    private static string Bak(string[] aux) => aux.Single(p => p.EndsWith(".bak", StringComparison.Ordinal));

    private static void Order(List<string> log, params string[] milestones)
    {
        var previous = -1;
        foreach (var milestone in milestones)
        {
            var index = log.IndexOf(milestone);
            index.ShouldBeGreaterThan(-1, "prekretnica nije u dnevniku: " + milestone);
            index.ShouldBeGreaterThan(previous, "pogrešan redoslijed na: " + milestone);
            previous = index;
        }
    }

    /// <summary>Poruka imenuje SVE pomoćne datoteke koje postoje i NIJEDNU koju je committer dirao, a više ne postoji.</summary>
    private static void AssertNamesExactly(string message, FaultOps ops, string[] existingAux)
    {
        foreach (var path in existingAux)
        {
            message.ShouldContain(path);
        }

        foreach (var gone in ops.SeenAux.Except(existingAux, StringComparer.Ordinal))
        {
            message.ShouldNotContain(gone);
        }
    }

    private static void Garble(string path) => File.WriteAllText(path, GarbageText);

    private static string DirOf(string path) => Path.GetDirectoryName(path)!;

    // =====================================================================================================
    // A: serijalizacija i privremena datoteka
    // =====================================================================================================

    [Fact]
    public void A1_SerijalizacijaVratiGresku_PorukaIzvorna_BezDatotecnihOperacija()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps();

        var o = Run(dest, ops, serialize: (_, _) => "serijalizacija nije uspjela");

        AssertFailed(o);
        o.Result.Error.ShouldBe("serijalizacija nije uspjela");
        ops.Log.ShouldBeEmpty();
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void A2_SerijalizacijaBaca_PorukaSPrefiksom_BezDatotecnihOperacija()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps();

        var o = Run(dest, ops, serialize: (_, _) => throw new InvalidOperationException("pad serijalizacije"));

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "pad serijalizacije");
        ops.Log.ShouldBeEmpty();
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void A3_PrivremenaDatotekaSeNeMozeObrisati_ImenovanaUPoruci()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps();
        string? temp = null;
        Outcome o;
        var stream = (FileStream?)null;
        try
        {
            o = Run(dest, ops, serialize: (_, t) =>
            {
                temp = t;
                stream = new FileStream(t, FileMode.CreateNew, FileAccess.Write, FileShare.None); // drži datoteku zaključanom
                return "serijalizacija nije uspjela";
            });
        }
        finally
        {
            stream?.Dispose();
        }

        AssertFailed(o);
        var tempPath = temp.ShouldNotBeNull();
        o.Result.Error.ShouldBe("serijalizacija nije uspjela. Privremena datoteka nije obrisana: " + tempPath + ".");
        Aux(dest).ShouldBe([tempPath]);
        AssertState(dest, "sadrzaj");
    }

    // =====================================================================================================
    // B: zamjena ne uspije (priprema kopije, zamjena, oporavak)
    // =====================================================================================================

    [Fact]
    public void B1_ZamjenaBaca_OdredisteNepromijenjeno_PorukaIdenticnaDanasnjoj()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "ubrizgana zamjena");
        ops.Fired.ShouldBe(["ReplaceFile:Temp>Dest#1"]);
        Order(ops.Log, "Copy:Dest>Backup#1=ok", "Hash:Backup#1=ok", "ReplaceFile:Temp>Dest#1=FAIL");
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B2_ZamjenaPromijeniPaBaca_VracanjeUspije_ProvjerenoVraceno()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().FailAfter("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "ubrizgana zamjena." + RestoredTail);
        ops.Fired.ShouldBe(["ReplaceFile:Temp>Dest#1"]);
        Order(
            ops.Log,
            "ReplaceFile:Temp>Dest#1=FAIL-AFTER",
            "Copy:Backup>RestoreTmp#1=ok",
            "ReplaceFile:RestoreTmp>Dest#1=ok",
            "Delete:Backup#1=ok");
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B3_ZamjenaPromijeniPaBaca_PripremaVracanjaPadne_Neizvjesno_KopijaNetaknuta()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps()
            .FailAfter("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"))
            .Fail("Copy", "Backup>RestoreTmp", new IOException("ubrizgana kopija"));

        var o = Run(dest, ops);

        AssertFailed(o);
        ops.Fired.ShouldBe(["ReplaceFile:Temp>Dest#1", "Copy:Backup>RestoreTmp#1"]);
        Order(ops.Log, "ReplaceFile:Temp>Dest#1=FAIL-AFTER", "Copy:Backup>RestoreTmp#1=FAIL");
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        Sha(bak).ShouldBe(ShaOf(PriorText)); // jedina ispravna kopija je netaknuta
        Sha(dest).ShouldBe(ShaOf(NewText)); // odredište je stvarno promijenjeno
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldStartWith(Prefix + "ubrizgana zamjena. Vraćanje nije uspjelo:");
        error.ShouldContain("ubrizgana kopija");
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain(dest);
        error.ShouldContain(bak + " sadrži prethodni sadržaj odredišta");
        error.ShouldNotContain("vraćeno je i provjereno");
        AssertNamesExactly(error, ops, aux);
    }

    [Fact]
    public void B4_ZamjenaPromijeniPaBaca_ZamjenaPriVracanjuPadne_Neizvjesno_KopijaNetaknuta()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps()
            .FailAfter("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"))
            .Fail("ReplaceFile", "RestoreTmp>Dest", new IOException("ubrizgano vracanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        ops.Fired.ShouldBe(["ReplaceFile:Temp>Dest#1", "ReplaceFile:RestoreTmp>Dest#1"]);
        Order(ops.Log, "Copy:Backup>RestoreTmp#1=ok", "ReplaceFile:RestoreTmp>Dest#1=FAIL", "Delete:RestoreTmp#1=ok");
        var aux = Aux(dest);
        aux.Length.ShouldBe(1);
        Sha(Bak(aux)).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(NewText));
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain("ubrizgano vracanje");
        AssertNamesExactly(error, ops, aux);
    }

    [Fact]
    public void B4b_ZamjenaPriVracanjuPadne_ICiscenjeVracanjaPadne_ObjeDatotekeImenovane()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps()
            .FailAfter("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"))
            .Fail("ReplaceFile", "RestoreTmp>Dest", new IOException("ubrizgano vracanje"))
            .Fail("Delete", "RestoreTmp", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        ops.Fired.ShouldBe(["ReplaceFile:Temp>Dest#1", "ReplaceFile:RestoreTmp>Dest#1", "Delete:RestoreTmp#1"]);
        var aux = Aux(dest);
        aux.Length.ShouldBe(2);
        aux.ShouldContain(p => p.EndsWith(".bak", StringComparison.Ordinal));
        aux.ShouldContain(p => p.EndsWith(".restore", StringComparison.Ordinal));
        Sha(aux.Single(p => p.EndsWith(".restore", StringComparison.Ordinal))).ShouldBe(ShaOf(PriorText));
        AssertNamesExactly(o.Result.Error.ShouldNotBeNull(), ops, aux);
    }

    [Fact]
    public void B5a_KopijaSeNeMozePripremiti_ZamjenaSeNePokusava_OdredisteNetaknuto()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Copy", "Dest>Backup", new IOException("ubrizgana kopija"));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "ubrizgana kopija");
        ops.Fired.ShouldBe(["Copy:Dest>Backup#1"]);
        ops.Log.ShouldNotContain(l => l.StartsWith("ReplaceFile", StringComparison.Ordinal) || l.StartsWith("Move", StringComparison.Ordinal));
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B5a2_KopijaNeOdgovaraIzvorniku_ZamjenaSeNePokusava_DjelomicnaKopijaObrisana()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().After("Copy", "Dest>Backup", p => Garble(p[1]));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "Sigurnosna kopija prethodnog sadržaja ne odgovara izvorniku; zamjena nije pokušana.");
        ops.Fired.ShouldBeEmpty();
        ops.Log.ShouldContain("Copy:Dest>Backup#1=ok+HOOK");
        ops.Log.ShouldNotContain(l => l.StartsWith("ReplaceFile", StringComparison.Ordinal));
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B5a3_NeispravnaKopijaSeNeMozeObrisati_ImenovanaUPoruci()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps()
            .After("Copy", "Dest>Backup", p => Garble(p[1]))
            .Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        ops.Fired.ShouldBe(["Delete:Backup#1"]);
        ops.Log.ShouldNotContain(l => l.StartsWith("ReplaceFile", StringComparison.Ordinal));
        var aux = Aux(dest);
        aux.Length.ShouldBe(1);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldStartWith(Prefix + "Sigurnosna kopija prethodnog sadržaja ne odgovara izvorniku");
        AssertNamesExactly(error, ops, aux);
        AssertState(dest, "sadrzaj");
    }

    [Fact]
    public void B5b_KopijaNestajeNakonZamjeneZbogVanjskeIntervencije_NeizvjesnoBezKopije()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps();
        ops.FailAfter("ReplaceFile", "Temp>Dest", new IOException("ubrizgana zamjena"), after: _ =>
        {
            // VANJSKA intervencija (drugi proces briše kopiju), ne radnja vlastitog tijeka
            File.Delete(Directory.GetFileSystemEntries(DirOf(dest)).Single(p => p.EndsWith(".bak", StringComparison.Ordinal)));
            ops.Log.Add("EXTERNAL:DeleteBackup");
        });

        var o = Run(dest, ops);

        AssertFailed(o);
        Order(ops.Log, "ReplaceFile:Temp>Dest#1", "EXTERNAL:DeleteBackup", "Exists:Backup#1=ok");
        ops.Log.ShouldNotContain(l => l.StartsWith("Delete:Backup", StringComparison.Ordinal)); // kopiju NIJE obrisao vlastiti tijek
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("sigurnosna kopija prethodnog sadržaja ne postoji");
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain("Nema preostalih pomoćnih datoteka.");
        Sha(dest).ShouldBe(ShaOf(NewText));
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B6_NovoOdredisteMoveBaca_OdredisteNePostoji_PorukaIzvorna()
    {
        var dest = Prepare("novo", "a.dxf");
        var ops = new FaultOps().Fail("Move", "Temp>Dest", new IOException("ubrizgan move"));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "ubrizgan move");
        ops.Fired.ShouldBe(["Move:Temp>Dest#1"]);
        AssertState(dest, "novo");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B7a_PraznoOdredisteMovePromijeniPaBaca_SkracivanjeUspije_ProvjerenoVraceno()
    {
        var dest = Prepare("prazno", "a.dxf");
        var ops = new FaultOps().FailAfter("Move", "Temp>Dest", new IOException("ubrizgan move"));

        var o = Run(dest, ops);

        AssertFailed(o);
        o.Result.Error.ShouldBe(Prefix + "ubrizgan move." + RestoredTail);
        Order(ops.Log, "Move:Temp>Dest#1=FAIL-AFTER", "Truncate:Dest#1=ok");
        AssertState(dest, "prazno");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void B7b_PraznoOdredisteMovePromijeniPaBaca_SkracivanjePadne_Neizvjesno()
    {
        var dest = Prepare("prazno", "a.dxf");
        var ops = new FaultOps()
            .FailAfter("Move", "Temp>Dest", new IOException("ubrizgan move"))
            .Fail("Truncate", "Dest", new IOException("ubrizgano skracivanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        ops.Fired.ShouldBe(["Move:Temp>Dest#1", "Truncate:Dest#1"]);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain("ubrizgano skracivanje");
        error.ShouldContain(dest);
        error.ShouldNotContain("vraćeno je i provjereno");
        Sha(dest).ShouldBe(ShaOf(NewText));
        Aux(dest).ShouldBeEmpty();
    }

    // =====================================================================================================
    // C: provjera odredišta ne prođe i vraćanje (postojeći sadržaj)
    // =====================================================================================================

    /// <summary>Zamjena prođe i daje ISPRAVAN sadržaj; zatim ga „vanjski" oštećujemo. <c>capture</c> bilježi hash sadržaja PRIJE oštećenja.</summary>
    private static FaultOps CorruptAfterCommit(string op, string role, Action<string> capture, bool alsoBackup = false)
    {
        FaultOps ops = new();
        ops.After(op, role, p =>
        {
            capture(Sha(p[1]));
            Garble(p[1]);
            ops.Log.Add("CORRUPT:Dest");
            if (alsoBackup)
            {
                Garble(Directory.GetFileSystemEntries(Path.GetDirectoryName(p[1])!).Single(f => f.EndsWith(".bak", StringComparison.Ordinal)));
                ops.Log.Add("CORRUPT:Backup");
            }
        });
        return ops;
    }

    [Fact]
    public void C1_HashNeOdgovara_VracanjeUspije_ProvjerenoVraceno()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h);

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText), "sama zamjena je dala ispravan sadržaj; kvar je tek u provjeri");
        o.Result.Error.ShouldBe(Prefix + MismatchText + RestoredTail);
        ops.Fired.ShouldBeEmpty();
        Order(
            ops.Log,
            "CORRUPT:Dest",
            "Hash:Dest#2=ok",
            "Copy:Backup>RestoreTmp#1=ok",
            "ReplaceFile:RestoreTmp>Dest#1=ok",
            "Hash:Dest#3=ok",
            "Delete:Backup#1=ok");
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void C2_HashNeOdgovara_KopijaNevaljana_NistaSeNeDira_NeTvrdiSeDaKopijaSadrziPrethodno()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h, alsoBackup: true);

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        Order(ops.Log, "CORRUPT:Backup", "Hash:Dest#2=ok", "Hash:Backup#2=ok");
        ops.Log.ShouldNotContain(l => l.StartsWith("Copy:Backup>RestoreTmp", StringComparison.Ordinal));
        var aux = Aux(dest);
        aux.Length.ShouldBe(1);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("sigurnosna kopija ne odgovara prethodnom sadržaju");
        error.ShouldContain("NEIZVJESNO");
        error.ShouldNotContain("sadrži prethodni sadržaj");
        AssertNamesExactly(error, ops, aux);
        Sha(dest).ShouldBe(ShaOf(GarbageText));
    }

    [Fact]
    public void C3_HashNeOdgovara_KopiranjeZaVracanjePadne_KopijaNetaknutaINavedena()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .Fail("Copy", "Backup>RestoreTmp", new IOException("ubrizgana kopija"));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["Copy:Backup>RestoreTmp#1"]);
        Order(ops.Log, "CORRUPT:Dest", "Hash:Dest#2=ok", "Copy:Backup>RestoreTmp#1=FAIL");
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        Sha(bak).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(GarbageText));
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldStartWith(Prefix + MismatchText + " Vraćanje nije uspjelo:");
        error.ShouldContain(bak + " sadrži prethodni sadržaj odredišta");
        AssertNamesExactly(error, ops, aux);
    }

    [Fact]
    public void C4_KopijaZaVracanjeImaKrivSadrzaj_OtkrivaProvjera_ZamjenaSeNePokusava()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .After("Copy", "Backup>RestoreTmp", p => Garble(p[1]));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Log.ShouldContain("Copy:Backup>RestoreTmp#1=ok+HOOK");
        ops.Log.ShouldNotContain(l => l.StartsWith("ReplaceFile:RestoreTmp>Dest", StringComparison.Ordinal));
        var aux = Aux(dest);
        aux.Length.ShouldBe(1);
        Sha(Bak(aux)).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(GarbageText));
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("kopija za vraćanje ne odgovara prethodnom sadržaju");
        AssertNamesExactly(error, ops, aux);
    }

    [Fact]
    public void C5_ZamjenaPriVracanjuPadne_KopijaNetaknuta_RestoreTmpPocisten()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .Fail("ReplaceFile", "RestoreTmp>Dest", new IOException("ubrizgano vracanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["ReplaceFile:RestoreTmp>Dest#1"]);
        Order(ops.Log, "Hash:Dest#2=ok", "Copy:Backup>RestoreTmp#1=ok", "ReplaceFile:RestoreTmp>Dest#1=FAIL", "Delete:RestoreTmp#1=ok");
        var aux = Aux(dest);
        aux.Length.ShouldBe(1);
        Sha(Bak(aux)).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(GarbageText));
        AssertNamesExactly(o.Result.Error.ShouldNotBeNull(), ops, aux);
    }

    [Fact]
    public void C5b_ZamjenaPriVracanjuPadne_ICiscenjeRestoreTmpPadne_ObjeDatotekeImenovane()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .Fail("ReplaceFile", "RestoreTmp>Dest", new IOException("ubrizgano vracanje"))
            .Fail("Delete", "RestoreTmp", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["ReplaceFile:RestoreTmp>Dest#1", "Delete:RestoreTmp#1"]);
        var aux = Aux(dest);
        aux.Length.ShouldBe(2);
        Sha(aux.Single(p => p.EndsWith(".bak", StringComparison.Ordinal))).ShouldBe(ShaOf(PriorText));
        Sha(aux.Single(p => p.EndsWith(".restore", StringComparison.Ordinal))).ShouldBe(ShaOf(PriorText));
        AssertNamesExactly(o.Result.Error.ShouldNotBeNull(), ops, aux);
    }

    [Fact]
    public void C6_VraceniSadrzajNeOdgovara_Neizvjesno_KopijaNetaknutaINavedena()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .After("ReplaceFile", "RestoreTmp>Dest", p => Garble(p[1]));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        Order(ops.Log, "ReplaceFile:RestoreTmp>Dest#1=ok+HOOK", "Hash:Dest#3=ok");
        ops.Log.ShouldNotContain(l => l.StartsWith("Delete:Backup", StringComparison.Ordinal)); // kopija se ne troši prije potvrde
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        Sha(bak).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(GarbageText));
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("vraćeni sadržaj ne odgovara prethodnom");
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain(bak + " sadrži prethodni sadržaj odredišta");
        AssertNamesExactly(error, ops, aux);
    }

    [Fact]
    public void C7_VracanjeUspije_BrisanjeKopijePadne_VracenoAliZaostalaDatotekaImenovana()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterCommit("ReplaceFile", "Temp>Dest", h => afterCommit = h)
            .Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["Delete:Backup#1"]);
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        o.Result.Error.ShouldBe(Prefix + MismatchText + RestoredTail + " Pomoćna datoteka nije obrisana: " + bak + ".");
        AssertState(dest, "sadrzaj");
    }

    [Fact]
    public void C8b_ProvjeraBacaIznimku_NijeIstoStoINeOdgovara_SadrzajBioIspravan_PokrenutoVracanje()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? seen = null;
        var ops = new FaultOps().Fail("Hash", "Dest", new IOException("citanje odbijeno"), occurrence: 2, before: p => seen = Sha(p[0]));

        var o = Run(dest, ops);

        AssertFailed(o);
        seen.ShouldBe(ShaOf(NewText), "u trenutku kvara provjere sadržaj odredišta je bio ISPRAVAN");
        ops.Fired.ShouldBe(["Hash:Dest#2"]);
        Order(ops.Log, "ReplaceFile:Temp>Dest#1=ok", "Hash:Dest#2=FAIL", "Copy:Backup>RestoreTmp#1=ok", "ReplaceFile:RestoreTmp>Dest#1=ok");
        o.Result.Error.ShouldBe(Prefix + "Zapisanu datoteku nije moguće provjeriti (citanje odbijeno); izvoz nije potvrđen." + RestoredTail);
        o.Result.Error.ShouldNotBeNull().ShouldNotContain("SHA-256");
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void C8c_ProvjeraVratiNull_NijeIstoStoINeOdgovara_PokrenutoVracanje()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? seen = null;
        var ops = new FaultOps().HashNull("Dest", occurrence: 2, before: p => seen = Sha(p[0]));

        var o = Run(dest, ops);

        AssertFailed(o);
        seen.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["Hash:Dest#2"]);
        Order(ops.Log, "ReplaceFile:Temp>Dest#1=ok", "Hash:Dest#2=SKIPPED", "ReplaceFile:RestoreTmp>Dest#1=ok");
        o.Result.Error.ShouldBe(Prefix + "Zapisanu datoteku nije moguće provjeriti (hash odredišta nije dostupan); izvoz nije potvrđen." + RestoredTail);
        AssertState(dest, "sadrzaj");
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void C8d_ProvjeraNijeMoguca_VracanjePadne_Neizvjesno_NoviSadrzajJosUvijekIspravan_KopijaNetaknuta()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        string? seen = null;
        var ops = new FaultOps()
            .Fail("Hash", "Dest", new IOException("citanje odbijeno"), occurrence: 2, before: p => seen = Sha(p[0]))
            .Fail("Copy", "Backup>RestoreTmp", new IOException("ubrizgana kopija"));

        var o = Run(dest, ops);

        AssertFailed(o);
        seen.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe(["Hash:Dest#2", "Copy:Backup>RestoreTmp#1"]);
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        Sha(bak).ShouldBe(ShaOf(PriorText));
        Sha(dest).ShouldBe(ShaOf(NewText));
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldStartWith(Prefix + "Zapisanu datoteku nije moguće provjeriti");
        error.ShouldContain("Vraćanje nije uspjelo");
        error.ShouldContain("NEIZVJESNO");
        AssertNamesExactly(error, ops, aux);
    }

    // =====================================================================================================
    // D / E: provjera ne prođe na NOVOM (ne postoji) i PRAZNOM odredištu; vraćanje se provjerava
    // =====================================================================================================

    private static FaultOps CorruptAfterMove(Action<string> capture)
    {
        FaultOps ops = new();
        ops.After("Move", "Temp>Dest", p =>
        {
            capture(Sha(p[1]));
            Garble(p[1]);
            ops.Log.Add("CORRUPT:Dest");
        });
        return ops;
    }

    [Theory]
    [InlineData("novo")]
    [InlineData("prazno")]
    public void D1E1_HashNeOdgovara_VracanjeUspije_ProvjerenoPrethodnoStanje(string kind)
    {
        var dest = Prepare(kind, "a.dxf");
        string? afterCommit = null;
        var ops = CorruptAfterMove(h => afterCommit = h);

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        o.Result.Error.ShouldBe(Prefix + MismatchText + RestoredTail);
        Order(ops.Log, "CORRUPT:Dest", "Hash:Dest#1=ok");
        Order(ops.Log, "CORRUPT:Dest", kind == "novo" ? "Delete:Dest#1=ok" : "Truncate:Dest#1=ok");
        AssertState(dest, kind);
        Aux(dest).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("novo")]
    [InlineData("prazno")]
    public void D2E2_HashNeOdgovara_VracanjeBaca_Neizvjesno_OdredisteImenovano(string kind)
    {
        var dest = Prepare(kind, "a.dxf");
        string? afterCommit = null;
        var op = kind == "novo" ? "Delete" : "Truncate";
        var ops = CorruptAfterMove(h => afterCommit = h).Fail(op, "Dest", new IOException("ubrizgano vracanje"));

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe([op + ":Dest#1"]);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("NEIZVJESNO");
        error.ShouldContain(dest);
        error.ShouldContain("ubrizgano vracanje");
        error.ShouldNotContain("vraćeno je i provjereno");
        Sha(dest).ShouldBe(ShaOf(GarbageText));
        Aux(dest).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("novo")]
    [InlineData("prazno")]
    public void D3E3_VracanjeSeTihoNeIzvrsi_ProvjeraOtkriva_NeSmijeSePrijavitiUspjesnoVracanje(string kind)
    {
        var dest = Prepare(kind, "a.dxf");
        string? afterCommit = null;
        var op = kind == "novo" ? "Delete" : "Truncate";
        var ops = CorruptAfterMove(h => afterCommit = h).Skip(op, "Dest");

        var o = Run(dest, ops);

        AssertFailed(o);
        afterCommit.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBe([op + ":Dest#1"]);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("NEIZVJESNO");
        error.ShouldNotContain("vraćeno je i provjereno");
        Sha(dest).ShouldBe(ShaOf(GarbageText));
    }

    // =====================================================================================================
    // F: uspjeh, čišćenje i ažuriranje stanja dokumenta
    // =====================================================================================================

    [Theory]
    [InlineData("sadrzaj")]
    [InlineData("prazno")]
    [InlineData("novo")]
    public void F1_Uspjeh_BezOstataka_StanjeAzurirano_BezObavijesti(string kind)
    {
        var dest = Prepare(kind, "a.dxf");
        var ops = new FaultOps();

        var o = Run(dest, ops);

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        o.Result.Error.ShouldBeNull();
        o.Result.PostSaveNotice.ShouldBeNull();
        o.Result.Sha256.ShouldBe(ShaOf(NewText));
        ops.Fired.ShouldBeEmpty();
        Sha(dest).ShouldBe(ShaOf(NewText));
        Aux(dest).ShouldBeEmpty();
        o.Doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        o.Doc.FileSha256.ShouldBe(ShaOf(NewText));
        o.Doc.SavedRevision.ShouldBe(o.Before.Revision);
        o.Doc.IsDirty.ShouldBeFalse();
        o.Events.ShouldBe(1);
        if (kind == "sadrzaj")
        {
            Order(ops.Log, "Copy:Dest>Backup#1=ok", "ReplaceFile:Temp>Dest#1=ok", "Hash:Dest#2=ok", "Delete:Backup#1=ok");
        }
    }

    [Fact]
    public void F2_BrisanjeKopijePadne_Uspjeh_AliObavijestSTocnomPutanjom_StanjeAzurirano()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops);

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        ops.Fired.ShouldBe(["Delete:Backup#1"]);
        var aux = Aux(dest);
        var bak = Bak(aux);
        aux.ShouldBe([bak]);
        o.Result.PostSaveNotice.ShouldBe("Datoteka je spremljena i provjerena, ali pomoćna datoteka nije obrisana: " + bak + ". Možete je obrisati ručno.");
        Sha(dest).ShouldBe(ShaOf(NewText));
        o.Doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        o.Doc.FileSha256.ShouldBe(ShaOf(NewText));
        o.Doc.IsDirty.ShouldBeFalse();
        o.Events.ShouldBe(1);
    }

    [Fact]
    public void F3_IzvozKopije_BrisanjeKopijePadne_ObavijestDa_StanjeDokumentaNepromijenjeno()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops, mode: CadSaveMode.ExportCopy);

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        o.Result.PostSaveNotice.ShouldNotBeNull().ShouldContain(Bak(Aux(dest)));
        Sha(dest).ShouldBe(ShaOf(NewText));
        Of(o.Doc).ShouldBe(o.Before);
        o.Events.ShouldBe(0);
    }

    [Fact]
    public void F4_BrisanjeKopijeBacaNeIOIznimku_NeRusiSpremanje_ObavijestPostoji()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Delete", "Backup", new InvalidOperationException("neocekivano"));

        var o = Run(dest, ops);

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        ops.Fired.ShouldBe(["Delete:Backup#1"]);
        o.Result.PostSaveNotice.ShouldNotBeNull().ShouldContain(Bak(Aux(dest)));
        o.Doc.FilePath.ShouldBe(Path.GetFullPath(dest));
    }

    /// <summary>Committer čiji tiket krši ugovor („Release ne baca"): pipeline mora preživjeti i prijaviti.</summary>
    private sealed class ReleaseThrowsCommitter : ICadFileCommitter
    {
        public ICadCommit Commit(string tempPath, string destinationPath)
        {
            File.Move(tempPath, destinationPath, overwrite: true);
            return new Ticket(destinationPath);
        }

        private sealed class Ticket(string destination) : ICadCommit
        {
            public CadVerification VerifyDestination(string expectedSha256) => AtomicCommit.Verify(PhysicalCadFileOps.Instance, destination, expectedSha256);

            public CadRecoveryReport Rollback() => CadRecoveryReport.Failure("nije podržano", [], null);

            public CadReleaseReport Release() => throw new InvalidOperationException("release pao");
        }
    }

    [Fact]
    public void F4b_ReleaseBacaIznimku_PipelinePreživi_ObavijestSRazlogom_StanjeAzurirano()
    {
        var dest = Prepare("novo", "a.dxf");

        var o = Run(dest, new FaultOps(), committer: new ReleaseThrowsCommitter());

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        o.Result.PostSaveNotice.ShouldNotBeNull().ShouldContain("release pao");
        o.Doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        o.Doc.IsDirty.ShouldBeFalse();
    }

    [Fact]
    public void F5a_ObradivacDogadajaBacaNakonDosljednePromjene_UspjehSObavijesti_StanjeProvjerenoSvojstvima()
    {
        var dest = Prepare("novo", "a.dxf");

        var o = Run(dest, new FaultOps(), arrange: d => d.StateChanged += (_, _) => throw new InvalidOperationException("obradivac pao"));

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        o.Result.PostSaveNotice.ShouldBe("Stanje dokumenta je ažurirano, ali je obrađivač događaja prijavio grešku: obradivac pao");
        o.Doc.FilePath.ShouldBe(Path.GetFullPath(dest));
        o.Doc.FileSha256.ShouldBe(ShaOf(NewText));
        o.Doc.SavedRevision.ShouldBe(o.Before.Revision);
        Sha(dest).ShouldBe(ShaOf(NewText));
    }

    [Fact]
    public void F5b_AzuriranjeStanjaNeUspije_NeprimijenjenoStanje_UspjehSeNePrijavljuje_DatotekaZapisana()
    {
        var dest = Prepare("novo", "a.dxf");

        var o = Run(dest, new FaultOps(), markSaved: (_, _, _, _) => throw new InvalidOperationException("stanje odbijeno"));

        AssertFailed(o);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain(dest);
        error.ShouldContain(ShaOf(NewText));
        error.ShouldContain("zapisana i provjerena");
        error.ShouldContain("nije bilo moguće ažurirati");
        error.ShouldContain("stanje odbijeno");
        Sha(dest).ShouldBe(ShaOf(NewText)); // datoteka JE zapisana i provjerena
        Aux(dest).ShouldBeEmpty();
    }

    [Fact]
    public void F5c_BrisanjeKopijePadne_IObradivacBaca_ObjeObavijestiUJednomPolju()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops, arrange: d => d.StateChanged += (_, _) => throw new InvalidOperationException("obradivac pao"));

        o.Result.Success.ShouldBeTrue(o.Result.Error);
        var notice = o.Result.PostSaveNotice.ShouldNotBeNull();
        notice.Split(Environment.NewLine).Length.ShouldBe(2);
        notice.ShouldContain(Bak(Aux(dest)));
        notice.ShouldContain("obradivac pao");
    }

    [Fact]
    public void F5d_BrisanjeKopijePadne_IAzuriranjeStanjaNeUspije_PorukaNavodiObje()
    {
        var dest = Prepare("sadrzaj", "a.dxf");
        var ops = new FaultOps().Fail("Delete", "Backup", new IOException("ubrizgano brisanje"));

        var o = Run(dest, ops, markSaved: (_, _, _, _) => throw new InvalidOperationException("stanje odbijeno"));

        AssertFailed(o);
        var error = o.Result.Error.ShouldNotBeNull();
        error.ShouldContain("stanje odbijeno");
        error.ShouldContain(Bak(Aux(dest)));
        Sha(dest).ShouldBe(ShaOf(NewText));
    }
}
