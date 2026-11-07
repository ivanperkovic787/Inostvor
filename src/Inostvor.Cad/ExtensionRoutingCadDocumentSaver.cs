namespace Inostvor.Cad;

/// <summary>
/// Bira saver prema ekstenziji odredišta (.dwg → DWG saver, sve ostalo → zadani DXF saver). Procjena i zapis uvijek idu istom saveru,
/// pa pravila DWG izvoza nikad ne vrijede za DXF i obrnuto. Izvorni crtež se ne dira ni ovdje ni u saverima.
/// </summary>
public sealed class ExtensionRoutingCadDocumentSaver : ICadDocumentSaver, ICadSaveFormats
{
    private readonly ICadDocumentSaver _default;
    private readonly Dictionary<string, ICadDocumentSaver> _byExtension;

    public ExtensionRoutingCadDocumentSaver(ICadDocumentSaver defaultSaver, IReadOnlyDictionary<string, ICadDocumentSaver> byExtension)
    {
        ArgumentNullException.ThrowIfNull(defaultSaver);
        ArgumentNullException.ThrowIfNull(byExtension);
        _default = defaultSaver;
        _byExtension = new Dictionary<string, ICadDocumentSaver>(byExtension, StringComparer.OrdinalIgnoreCase);
        // Prva ekstenzija je zadana u dijalogu Spremi kao (i pri izlasku iz aplikacije): DWG ako postoji, zatim DXF i ostalo.
        SaveExtensions =
        [
            .. _byExtension.ContainsKey(".dwg") ? [".dwg"] : Array.Empty<string>(),
            ".dxf",
            .. _byExtension.Keys.Where(k => !string.Equals(k, ".dxf", StringComparison.OrdinalIgnoreCase) && !string.Equals(k, ".dwg", StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase),
        ];
    }

    public IReadOnlyList<string> SaveExtensions { get; }

    public CadExportAssessment Assess(CadDocument document, string destinationPath) => For(destinationPath).Assess(document, destinationPath);

    public CadBoundFileState CheckBoundFile(CadDocument document) => _default.CheckBoundFile(document);

    public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request) => For(destinationPath).Save(document, destinationPath, request);

    private ICadDocumentSaver For(string path)
        => _byExtension.TryGetValue(Path.GetExtension(path), out var saver) ? saver : _default;
}
