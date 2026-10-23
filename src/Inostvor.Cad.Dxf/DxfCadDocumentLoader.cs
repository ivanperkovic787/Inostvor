namespace Inostvor.Cad.Dxf;

/// <summary>DXF implementacija <see cref="ICadDocumentLoader"/> (samo citanje).</summary>
public sealed class DxfCadDocumentLoader : ICadDocumentLoader
{
    public CadLoadResult Load(string path)
    {
        var result = CadDxfReader.Read(path);
        return new CadLoadResult(result.Document, result.Error);
    }
}
