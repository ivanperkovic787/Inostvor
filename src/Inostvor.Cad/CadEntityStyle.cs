namespace Inostvor.Cad;

/// <summary>Učinkovita (razriješena) svojstva entiteta: ByLayer se razrješava prema sloju entiteta.</summary>
public static class CadEntityStyle
{
    /// <summary>Podržani tipovi linije (biblioteka <see cref="CadLinetypeLibrary"/>; jedini koje model zna zapisati u DXF).</summary>
    public static IReadOnlyList<string> Linetypes { get; } = [.. CadLinetypeLibrary.All.Select(d => d.Name)];

    /// <summary>Ugrađeni i korisnički tipovi linije (korisnički dolaze iz .lin datoteke, vidi <see cref="CadLinetypeLibrary.SetUserDefined"/>).</summary>
    public static IReadOnlyList<string> AvailableLinetypes => [.. CadLinetypeLibrary.Available.Select(d => d.Name)];

    /// <summary>Podržane debljine linije (stotinke mm); zadnja je „Default”.</summary>
    public static IReadOnlyList<int> Lineweights { get; } = [0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211];

    /// <summary>Kanonski naziv podržanog tipa linije (neovisno o velikim/malim slovima) ili <c>null</c> kad tip nije podržan.</summary>
    public static string? CanonicalLinetype(string? name)
        => CadLinetypeLibrary.Find(name)?.Name;

    /// <summary>Kopija <paramref name="target"/> s bojom, tipom linije, mjerilom i debljinom izvora (sloj i geometrija se ne diraju).</summary>
    public static T CopyFrom<T>(T target, CadEntity source)
        where T : CadEntity
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        CadEntity copy = ((CadEntity)target) with
        {
            Color = source.Color,
            Linetype = source.Linetype,
            LinetypeScale = source.LinetypeScale,
            Lineweight = source.Lineweight,
        };
        return (T)copy;
    }

    /// <summary>ACI boja kojom se entitet crta (ByLayer → boja sloja; nepoznat sloj → 7).</summary>
    public static int EffectiveColor(CadEntity entity, CadLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity.Color is >= 1 and <= 255 ? entity.Color : layer?.ColorIndex ?? 7;
    }

    /// <summary>Tip linije kojim se entitet crta (ByLayer → tip sloja).</summary>
    public static string EffectiveLinetype(CadEntity entity, CadLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return CanonicalLinetype(entity.Linetype) ?? layer?.Linetype ?? CadLayer.ContinuousLinetype;
    }

    /// <summary>Debljina linije entiteta u stotinkama mm (ByLayer → debljina sloja).</summary>
    public static int EffectiveLineweight(CadEntity entity, CadLayer? layer)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return entity.Lineweight >= 0 ? entity.Lineweight : layer?.LineweightHundredths ?? CadLayer.DefaultLineweight;
    }
}
