namespace Inostvor.Cad.Dxf;

/// <summary>
/// Implementacija <see cref="ICadDocumentLoader"/> (samo čitanje): DXF izravno; DWG preko zadanog pretvarača u DXF
/// (<paramref name="dwgToDxf"/>(dwgPath, dxfPath) vraća null ili tekst greške). Pretvarač daje kompozicijski korijen
/// (DWG adapter je odvojen modul; ovaj projekt ne ovisi o ACadSharpu).
/// </summary>
public sealed class DxfCadDocumentLoader(Func<string, string, string?>? dwgToDxf = null) : ICadDocumentLoader
{
    public CadLoadResult Load(string path)
    {
        var result = string.Equals(Path.GetExtension(path), ".dwg", StringComparison.OrdinalIgnoreCase)
            ? DwgCadReader.Read(path, dwgToDxf)
            : CadDxfReader.Read(path);
        return new CadLoadResult(result.Document, result.Error);
    }
}
