using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Objects;
using ACadSharp.Objects.Evaluations;
using ACadSharp.Tables;
using ACadSharp.Types.Units;
using CSMath;
using Inostvor.Core.Model.Import;
using Inostvor.Import.Common;
using Shouldly;
using Xunit;
using AcadDocument = ACadSharp.CadDocument;

namespace Inostvor.Import.AcadSharp.Tests;

/// <summary>
/// R3-C T-C1 (plan §13.4, §13.5): svaki redak tablice preslikavanja nad ACadSharp entitetima stvorenima u memoriji.
/// Provjerava se TOČAN neutralni zapis: tip, vrijednosti bez obrade, jedinica kuta, oblik, zatvorenost, porijeklo i razlog.
/// Izvan opsega NIKAD ne nastaje <see cref="CadSplineForm.PeriodicOnePeriod"/>.
/// </summary>
public sealed class R3cAdapterTests
{
    private static readonly XYZ Up = new(0, 0, 1);
    private static readonly double[] Weights6 = [1.0, 2.0, 1.0, 0.5, 1.0, 1.0];

    private static AcadDocument NewDoc(ACadVersion version = ACadVersion.AC1027, UnitsType units = UnitsType.Millimeters)
    {
        var doc = new AcadDocument(version);
        doc.Header.Version = version;
        doc.Header.InsUnits = units;
        return doc;
    }

    private static CadEntity ReadSingle(AcadDocument doc, Entity entity)
    {
        doc.Entities.Add(entity);
        return AcadSharpCadReader.Read(doc).Entities.ShouldHaveSingleItem();
    }

    private static Spline NewSpline(int degree, int points, int knots, SplineFlags flags)
    {
        var spline = new Spline { Degree = degree, Flags = flags };
        for (var i = 0; i < points; i++)
        {
            spline.ControlPoints.Add(new XYZ(i * 10.0, (i % 2) * 7.5, 0));
        }

        for (var k = 0; k < knots; k++)
        {
            spline.Knots.Add(k);
        }

        return spline;
    }

    // ------------------------------------------------------------------ osnovni entiteti

    [Fact]
    public void Line_KopiraTockeINormalu()
    {
        var e = ReadSingle(NewDoc(), new Line(new XYZ(1.25, -2.5, 0.5), new XYZ(10, 20, 0)) { Normal = Up });
        var line = e.ShouldBeOfType<CadLine>();
        line.Start.ShouldBe(new CadPoint3(1.25, -2.5, 0.5));
        line.End.ShouldBe(new CadPoint3(10, 20, 0));
        line.Normal.ShouldBe(new CadPoint3(0, 0, 1));
        line.Handle.ShouldNotBeNullOrWhiteSpace();
        line.LayerName.ShouldBe("0");
        line.LayerFrozen.ShouldBeFalse();
        line.LayerVisible.ShouldBeTrue();
    }

    [Fact]
    public void Circle_KopiraSrediste()
    {
        var e = ReadSingle(NewDoc(), new Circle { Center = new XYZ(5, 6, 0), Radius = 3.5 });
        var c = e.ShouldBeOfType<CadCircle>();
        c.Center.ShouldBe(new CadPoint3(5, 6, 0));
        c.Radius.ShouldBe(3.5);
    }

    [Theory]
    [InlineData(0.0, Math.PI / 2)]
    [InlineData(-0.75, 0.25)]          // negativan početni kut
    [InlineData(5.5, 0.5)]             // prelazi 0 (2π)
    [InlineData(1.0, 1.0)]             // jednaki kutovi
    public void Arc_KutoviURadijanimaBezPretvorbe(double start, double end)
    {
        var e = ReadSingle(NewDoc(), new Arc { Center = new XYZ(1, 2, 0), Radius = 4, StartAngle = start, EndAngle = end });
        var arc = e.ShouldBeOfType<CadArc>();
        arc.AngleUnit.ShouldBe(CadAngleUnit.Radians);
        arc.StartAngle.ShouldBe(start); // bit-jednako, bez obrade
        arc.EndAngle.ShouldBe(end);
        arc.Radius.ShouldBe(4);
    }

    [Fact]
    public void LwPolyline_VrhoviBulgeIZatvorenost()
    {
        var poly = new LwPolyline { IsClosed = true };
        poly.Vertices.Add(new LwPolyline.Vertex(new XY(0, 0)) { Bulge = 0.5 });
        poly.Vertices.Add(new LwPolyline.Vertex(new XY(10, 0)));
        poly.Vertices.Add(new LwPolyline.Vertex(new XY(10, 5)) { Bulge = -1 });
        var p = ReadSingle(NewDoc(), poly).ShouldBeOfType<CadPolyline2D>();
        p.IsClosed.ShouldBeTrue();
        p.Vertices.Count.ShouldBe(3);
        p.Vertices[0].ShouldBe(new CadPolylineVertex(0, 0, 0.5));
        p.Vertices[1].ShouldBe(new CadPolylineVertex(10, 0, 0));
        p.Vertices[2].ShouldBe(new CadPolylineVertex(10, 5, -1));
    }

    // ------------------------------------------------------------------ slojevi i jedinice

    [Fact]
    public void Sloj_IskljucenIZamrznut_KakoJeZapisano()
    {
        var doc = NewDoc();
        var off = new Layer("ISKLJUCEN") { IsOn = false };
        var frozen = new Layer("ZAMRZNUT") { Flags = LayerFlags.Frozen };
        doc.Layers.Add(off);
        doc.Layers.Add(frozen);
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(1, 0, 0)) { Layer = off });
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(1, 0, 0)) { Layer = frozen });

        var entities = AcadSharpCadReader.Read(doc).Entities;
        entities.Count.ShouldBe(2);
        entities[0].LayerName.ShouldBe("ISKLJUCEN");
        entities[0].LayerVisible.ShouldBeFalse();
        entities[0].LayerFrozen.ShouldBeFalse();
        entities[1].LayerName.ShouldBe("ZAMRZNUT");
        entities[1].LayerVisible.ShouldBeTrue();
        entities[1].LayerFrozen.ShouldBeTrue();
    }

    [Theory]
    [InlineData(UnitsType.Millimeters, "Millimeters")]
    [InlineData(UnitsType.Centimeters, "Centimeters")]
    [InlineData(UnitsType.Meters, "Meters")]
    [InlineData(UnitsType.Inches, "Inches")]
    [InlineData(UnitsType.Feet, "Feet")]
    [InlineData(UnitsType.Unitless, "Unitless")]
    [InlineData(UnitsType.Microns, "Other")]
    public void Jedinice_IzZaglavlja(UnitsType units, string expected)
    {
        // CadUnits je internal — javna testna metoda ga ne smije imati kao parametar (CS0051).
        var doc = AcadSharpCadReader.Read(NewDoc(units: units));
        doc.Units.ShouldBe(Enum.Parse<CadUnits>(expected));
        doc.UnitsName.ShouldBe(units.ToString());
    }

    // ------------------------------------------------------------------ INSERT

    [Fact]
    public void Insert_RadijaniSkalaIBlokLijeno()
    {
        var doc = NewDoc();
        var record = new BlockRecord("B1");
        doc.BlockRecords.Add(record);
        record.BlockEntity.BasePoint = new XYZ(2, 3, 0);
        record.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(5, 0, 0)));
        var insert = new Insert(record) { InsertPoint = new XYZ(100, 50, 0), XScale = 2, YScale = -1.5, Rotation = 0.3 };

        var ins = ReadSingle(doc, insert).ShouldBeOfType<CadInsert>();
        ins.RotationUnit.ShouldBe(CadAngleUnit.Radians);
        ins.Rotation.ShouldBe(0.3);
        ins.ScaleX.ShouldBe(2);
        ins.ScaleY.ShouldBe(-1.5);
        ins.Position.ShouldBe(new CadPoint3(100, 50, 0));
        ins.Block.IsValueCreated.ShouldBeFalse();
        ins.Block.Value.Name.ShouldBe("B1");
        ins.Block.Value.Origin.ShouldBe(new CadPoint3(2, 3, 0));
        ins.Block.Value.Entities.ShouldHaveSingleItem().ShouldBeOfType<CadLine>();
    }

    [Fact]
    public void Insert_MinsertIIzrezaniIDinamicki_NepodrzaniSRazlogom()
    {
        var doc = NewDoc();
        var plain = new BlockRecord("OBICAN");
        var dynamic = new BlockRecord("DINAMICKI");
        doc.BlockRecords.Add(plain);
        // DINAMICKI se NE dodaje unaprijed u tablicu: dokument tada preuzima upravo blok INSERT-a (s grafom).
        // Fiksura: graf dinamičkog bloka dodaje se NAKON stvaranja INSERT-a — konstruktor Inserta u 3.8.0 klonira
        // BlockRecord, a klon rječnika s grafom bez imena baca ArgumentNullException (samo konstrukcija u memoriji).
        var dynamicInsert = new Insert(dynamic);
        dynamicInsert.Block.CreateExtendedDictionary().Add("ACAD_ENHANCEDBLOCK", new EvaluationGraph());
        dynamicInsert.Block.IsDynamic.ShouldBeTrue();

        doc.Entities.Add(new Insert(plain) { RowCount = 2 });
        doc.Entities.Add(new Insert(plain) { SpatialFilter = new SpatialFilter() });
        doc.Entities.Add(dynamicInsert);
        doc.Entities.Add(new Insert(plain));
        dynamicInsert.Block.IsDynamic.ShouldBeTrue("fiksura: dokument je zamijenio blok dinamičkog INSERT-a");

        var entities = AcadSharpCadReader.Read(doc).Entities;
        entities[0].ShouldBeOfType<CadUnsupported>().Reason.ShouldBe("MINSERT s redovima ili stupcima, neprovjereno");
        entities[1].ShouldBeOfType<CadUnsupported>().Reason.ShouldBe("izrezani blok (XCLIP), neprovjereno");
        entities[2].ShouldBeOfType<CadUnsupported>().Reason.ShouldBe("dinamički blok, neprovjereno");

        // Insert.HasDynamicSubclass je u 3.8.0 uvijek true — obični INSERT ipak mora proći (plan §13.4 ispravljen).
        // R3-D16 kontrola: statički blok NIJE dinamički i preslikava se kao INSERT.
        var ordinary = new Insert(plain);
        ordinary.HasDynamicSubclass.ShouldBeTrue();
        ordinary.Block.IsDynamic.ShouldBeFalse();
        plain.IsDynamic.ShouldBeFalse();
        AcadSharpCadReader.InsertLimit(ordinary).ShouldBeNull();
        entities[3].ShouldBeOfType<CadInsert>();
    }

    // ------------------------------------------------------------------ SPLINE

    [Fact]
    public void Spline_StandardniBezZastavica_OtvorenIzZastavice()
    {
        var s = ReadSingle(NewDoc(ACadVersion.AC1018), NewSpline(3, 5, 9, SplineFlags.Planar)).ShouldBeOfType<CadSpline>();
        s.Form.ShouldBe(CadSplineForm.Standard);
        s.Closure.ShouldBe(CadClosure.Open);
        s.ClosureSource.ShouldBe(CadClosureSource.SourceFlag);
        s.Degree.ShouldBe(3);
        s.Knots.Count.ShouldBe(9);
        s.ControlPoints.Count.ShouldBe(5);
        s.Weights.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Spline_PeriodicniUOpsegu_JedanPeriod(int degree)
    {
        var spline = NewSpline(degree, 6, 7, SplineFlags.Closed | SplineFlags.Periodic | SplineFlags.Rational);
        spline.Weights.AddRange(Weights6);

        var s = ReadSingle(NewDoc(ACadVersion.AC1027), spline).ShouldBeOfType<CadSpline>();
        s.Form.ShouldBe(CadSplineForm.PeriodicOnePeriod);
        s.Closure.ShouldBe(CadClosure.Closed);
        s.ClosureSource.ShouldBe(CadClosureSource.SourceFlag);
        s.Knots.Count.ShouldBe(7);
        s.Weights.ToArray().ShouldBe(Weights6);
    }

    public static TheoryData<ACadVersion, int, string> PeriodicOutOfScope => new()
    {
        { ACadVersion.AC1027, 1, "periodični SPLINE izvan provjerenog opsega: stupanj 1, verzija AC1027" },
        { ACadVersion.AC1027, 4, "periodični SPLINE izvan provjerenog opsega: stupanj 4, verzija AC1027" },
        { ACadVersion.AC1027, 10, "periodični SPLINE izvan provjerenog opsega: stupanj 10, verzija AC1027" },
        { ACadVersion.AC1024, 3, "periodični SPLINE izvan provjerenog opsega: stupanj 3, verzija AC1024" },
        { ACadVersion.AC1032, 3, "periodični SPLINE izvan provjerenog opsega: stupanj 3, verzija AC1032" },
        { ACadVersion.AC1014, 2, "periodični SPLINE izvan provjerenog opsega: stupanj 2, verzija AC1014" },
    };

    /// <summary>
    /// T-C5 (adapter): izvan opsega → <see cref="CadUnsupported"/> s razlogom, nikad <see cref="CadSpline"/>. Jedini put do
    /// <c>NurbsCurve.TryCreatePeriodic</c> je <c>CadSpline</c> oblika <see cref="CadSplineForm.PeriodicOnePeriod"/> u
    /// pretvorbi, pa ovaj zapis evaluator ne može dosegnuti (dokaz bez brojača u produkcijskom kodu).
    /// </summary>
    [Theory]
    [MemberData(nameof(PeriodicOutOfScope))]
    public void Spline_PeriodicniIzvanOpsega_NepodrzanSRazlogom(ACadVersion version, int degree, string reason)
    {
        var spline = NewSpline(degree, 12, 13, SplineFlags.Closed | SplineFlags.Periodic);
        var e = ReadSingle(NewDoc(version), spline);
        e.ShouldNotBeOfType<CadSpline>();
        e.ShouldBeOfType<CadUnsupported>().Reason.ShouldBe(reason);

        var result = CadConversion.Convert(AcadSharpCadReader.Read(spline.Document), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.UnsupportedEntity);
        result.Warnings[0].Message.ShouldBe("Entitet tipa 'Spline' nije podržan (" + reason + ") i preskočen je.");
        result.Warnings.ShouldNotContain(w => w.Code == ImportWarningCodes.DegenerateEntity);
    }

    [Fact]
    public void Spline_ZatvorenNeperiodicni_NepodrzanSRazlogom()
        => ReadSingle(NewDoc(), NewSpline(3, 5, 9, SplineFlags.Closed)).ShouldBeOfType<CadUnsupported>()
            .Reason.ShouldBe("zatvoren neperiodični SPLINE, neprovjereno");

    [Fact]
    public void Spline_SamoFitTocke_NepodrzanSRazlogom()
    {
        var spline = new Spline { Degree = 3 };
        spline.FitPoints.Add(new XYZ(0, 0, 0));
        spline.FitPoints.Add(new XYZ(5, 5, 0));
        spline.FitPoints.Add(new XYZ(10, 0, 0));
        ReadSingle(NewDoc(), spline).ShouldBeOfType<CadUnsupported>().Reason.ShouldBe("SPLINE samo s fit točkama");
    }

    /// <summary>Periodična zastavica bez Closed u opsegu: adapter ne odlučuje — Common (V1) odbija s DEGENERATE_ENTITY.</summary>
    [Fact]
    public void Spline_PeriodicanBezZatvoren_PredanCommonuKojiGaOdbija()
    {
        var spline = NewSpline(3, 6, 7, SplineFlags.Periodic);
        var s = ReadSingle(NewDoc(), spline).ShouldBeOfType<CadSpline>();
        s.Form.ShouldBe(CadSplineForm.PeriodicOnePeriod);
        s.Closure.ShouldBe(CadClosure.Open);

        var result = CadConversion.Convert(AcadSharpCadReader.Read(spline.Document), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.DegenerateEntity);
    }

    /// <summary>Proturječan broj čvorova u opsegu: odbija Common (V4), ne adapter.</summary>
    [Fact]
    public void Spline_PeriodicniKrivBrojCvorova_CommonOdbija()
    {
        var spline = NewSpline(3, 6, 10, SplineFlags.Closed | SplineFlags.Periodic);
        ReadSingle(NewDoc(), spline).ShouldBeOfType<CadSpline>().Form.ShouldBe(CadSplineForm.PeriodicOnePeriod);
        var result = CadConversion.Convert(AcadSharpCadReader.Read(spline.Document), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Message.ShouldBe("Periodični SPLINE: broj čvorova nije n + 1 — preskočen.");
    }

    // ------------------------------------------------------------------ ostalo izvan opsega

    // ------------------------------------------------------------------ ELLIPSE (R3-D15)

    /// <summary>D15-a: adapter predaje IZVORNI zapis Common-ovoj pretvorbi — rezultat je isti kao izravni poziv Common-a.</summary>
    [Fact]
    public void Ellipse_IzvorniZapis_PretvaraCommon()
    {
        var ellipse = new Ellipse
        {
            Center = new XYZ(5, -3, 0), MajorAxisEndPoint = new XYZ(16, 12, 0), RadiusRatio = 0.4,
            StartParameter = 5.5, EndParameter = 0.5, Normal = Up,
        };

        var e = ReadSingle(NewDoc(), ellipse).ShouldBeOfType<CadEllipse>();
        e.ShouldBe((CadEllipse)CadEllipseAxisForm.Create(e.Handle, "0", false, true, new CadPoint3(0, 0, 1), "Ellipse",
            new CadPoint3(5, -3, 0), new CadPoint3(16, 12, 0), 0.4, 5.5, 0.5));
        e.MajorAxisFull.ShouldBe(40.0, 1e-12);
        e.MinorAxisFull.ShouldBe(16.0, 1e-12);
        e.Bounds.ShouldBe(CadEllipseBounds.ParameterRadians);
        e.Start.ShouldBe(5.5);
        e.End.ShouldBe(0.5);
        e.IsFull.ShouldBeFalse();
    }

    /// <summary>
    /// D15-b: neispravan zapis odbija Common (DEGENERATE_ENTITY), adapter ne ispravlja. (Omjer izvan (0, 1] ACadSharp
    /// odbija već pri postavljanju u memoriji; taj slučaj pokriva Common test — ovdje velika os duljine nula.)
    /// </summary>
    [Fact]
    public void Ellipse_VelikaOsNula_CommonOdbija()
    {
        var ellipse = new Ellipse { Center = new XYZ(0, 0, 0), MajorAxisEndPoint = new XYZ(0, 0, 0), RadiusRatio = 0.5, StartParameter = 0, EndParameter = Math.Tau };
        ReadSingle(NewDoc(), ellipse).ShouldBeOfType<CadRejected>().Message
            .ShouldBe("ELLIPSE: velika os duljine nula — preskočena.");

        var result = CadConversion.Convert(AcadSharpCadReader.Read(ellipse.Document), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.DegenerateEntity);
    }

    /// <summary>Normala −Z iz DWG-a ostaje nepodržana s postojećim razlogom (§10.3).</summary>
    [Fact]
    public void Ellipse_NormalaMinusZ_PostojeciRazlog()
        => ReadSingle(NewDoc(), new Ellipse
            {
                Center = new XYZ(0, 0, 0), MajorAxisEndPoint = new XYZ(10, 0, 0), RadiusRatio = 0.5,
                StartParameter = 0, EndParameter = Math.Tau, Normal = new XYZ(0, 0, -1),
            })
            .ShouldBeOfType<CadUnsupported>().Reason.ShouldBe("normala -Z iz DWG-a, neprovjereno");

    /// <summary>Elipsa u bloku pod INSERT-om: kroz adapter i Common, početak luka na transformiranoj točki parametra 0.</summary>
    [Fact]
    public void Ellipse_UBlokuPodInsertom_TransformiraCommon()
    {
        var doc = NewDoc();
        var record = new BlockRecord("EB");
        doc.BlockRecords.Add(record);
        record.BlockEntity.BasePoint = new XYZ(2, 3, 0);
        record.Entities.Add(new Ellipse
        {
            Center = new XYZ(5, -3, 0), MajorAxisEndPoint = new XYZ(16, 12, 0), RadiusRatio = 0.4,
            StartParameter = 0, EndParameter = Math.PI,
        });
        doc.Entities.Add(new Insert(record) { InsertPoint = new XYZ(100, 50, 0), XScale = 2, YScale = 2, Rotation = Math.PI / 2 });

        var result = CadConversion.Convert(AcadSharpCadReader.Read(doc), ImportSettings.Default);
        var entity = result.Entities.ShouldHaveSingleItem();

        // t = 0 → lokalno (5 + 16, −3 + 12) = (21, 9); p' = (100, 50) + Rot90·2·((21, 9) − (2, 3)) = (100 − 12, 50 + 38).
        var start = entity.Segments[0].StartPoint;
        start.X.ShouldBe(88.0, 1e-9);
        start.Y.ShouldBe(88.0, 1e-9);
        result.Warnings.ShouldAllBe(w => w.Code == ImportWarningCodes.EllipseTessellated);
    }

    /// <summary>R3-E (§16.5): REGION i 3DSOLID iz DWG-a ostaju nepodržani s konkretnim razlogom, bez geometrije.</summary>
    [Fact]
    public void RegionI3DSolid_NepodrzaniSRazlogom_BezGeometrije()
    {
        var doc = NewDoc();
        doc.Entities.Add(new Region());
        doc.Entities.Add(new Solid3D());
        var entities = AcadSharpCadReader.Read(doc).Entities;
        entities.Count.ShouldBe(2);
        entities.ShouldAllBe(e => e is CadUnsupported && ((CadUnsupported)e).Reason == "ACIS tijelo iz DWG-a se ne uvozi");

        var result = CadConversion.Convert(AcadSharpCadReader.Read(doc), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.Count.ShouldBe(2);
        result.Warnings.ShouldAllBe(w => w.Code == ImportWarningCodes.UnsupportedEntity && w.Message.Contains("(ACIS tijelo iz DWG-a se ne uvozi)"));
    }

    [Fact]
    public void NormalaMinusZ_NepodrzanaSRazlogom()
    {
        var e = ReadSingle(NewDoc(), new Circle { Center = new XYZ(1, 1, 0), Radius = 2, Normal = new XYZ(0, 0, -1) });
        var u = e.ShouldBeOfType<CadUnsupported>();
        u.Reason.ShouldBe("normala -Z iz DWG-a, neprovjereno");
        u.Normal.ShouldBe(new CadPoint3(0, 0, -1));
    }

    /// <summary>Kosa normala prolazi do pretvorbe i dobiva UNSUPPORTED_NORMAL kao u DXF-u.</summary>
    [Fact]
    public void KosaNormala_UnsupportedNormalIzPretvorbe()
    {
        var doc = NewDoc();
        var circle = new Circle { Center = new XYZ(1, 1, 0), Radius = 2, Normal = new XYZ(0, 0.6, 0.8) };
        ReadSingle(doc, circle).ShouldBeOfType<CadCircle>();
        var result = CadConversion.Convert(AcadSharpCadReader.Read(doc), ImportSettings.Default);
        result.Entities.ShouldBeEmpty();
        result.Warnings.ShouldHaveSingleItem().Code.ShouldBe(ImportWarningCodes.UnsupportedNormal);
    }

    [Fact]
    public void Tekst_NepodrzanBezRazloga_PorukaKaoUDxf()
    {
        var doc = NewDoc();
        doc.Entities.Add(new TextEntity { Value = "X" });
        var result = CadConversion.Convert(AcadSharpCadReader.Read(doc), ImportSettings.Default);
        result.Warnings.ShouldHaveSingleItem().Message.ShouldBe("Entitet tipa 'TextEntity' nije podržan i preskočen je.");
    }

    /// <summary>Kroz pretvorbu: luk iz radijana daje iste krajeve kao isti luk zadan u stupnjevima (Common, R3-D13).</summary>
    [Fact]
    public void Arc_KrozPretvorbu_KrajeviNaKrugu()
    {
        var doc = NewDoc();
        doc.Entities.Add(new Arc { Center = new XYZ(10, 20, 0), Radius = 5, StartAngle = Math.PI / 2, EndAngle = Math.PI });
        var result = CadConversion.Convert(AcadSharpCadReader.Read(doc), ImportSettings.Default);
        var seg = result.Entities.ShouldHaveSingleItem().Segments.ShouldHaveSingleItem();
        seg.StartPoint.X.ShouldBe(10, 1e-12);
        seg.StartPoint.Y.ShouldBe(25, 1e-12);
        seg.EndPoint.X.ShouldBe(5, 1e-12);
        seg.EndPoint.Y.ShouldBe(20, 1e-12);
    }
}
