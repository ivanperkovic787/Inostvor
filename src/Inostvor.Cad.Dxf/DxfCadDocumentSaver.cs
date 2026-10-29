namespace Inostvor.Cad.Dxf;

/// <summary>DXF implementacija <see cref="ICadDocumentSaver"/> (zapis kroz <see cref="CadDxfWriter"/>, R2004).</summary>
public sealed class DxfCadDocumentSaver : ICadDocumentSaver
{
    public CadExportAssessment Assess(CadDocument document, string destinationPath)
        => CadExportPolicy.Assess(document, destinationPath);

    public CadBoundFileState CheckBoundFile(CadDocument document) => CadBoundFile.Check(document);

    public CadSaveResult Save(CadDocument document, string destinationPath, CadSaveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var w = CadDxfWriter.Write(
            document, destinationPath, request.AcknowledgeLoss, CadDxfVersion.R2004, request.Mode, request.AcknowledgeExternalChange,
            request.AcknowledgeOverwriteSource);
        return new CadSaveResult(w.Success, w.Error, w.Warnings, w.Sha256, w.PostSaveNotice);
    }
}
