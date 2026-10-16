using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.Logging;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C/R3-E: DWG importer kroz plugin kontrakt; daje i identitet uvoza (<see cref="IImportIdentitySource"/>).
/// Registrira ga <see cref="ServiceCollectionExtensions.AddInostvorDwgImport"/>; izbor po ekstenziji radi
/// <see cref="ImportRouter"/> (nikad „zadnji registrirani plugin").
/// </summary>
internal sealed class AcadSharpImportPlugin : IImportPlugin, IImportIdentitySource
{
    private ILogger? _logger;

    public string Id => "inostvor.import.acadsharp";

    public string Name => "DWG import (ACadSharp)";

    public Version Version => new(1, 0, 0);

    public IReadOnlyList<string> FileExtensions { get; } = [".dwg"];

    public void Initialize(IPluginHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _logger = host.Logger;
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Import plugin registriran: {Name} ({Id})", Name, Id);
        }
    }

    public IDxfImporter CreateImporter() => new AcadSharpImporter(ImportSettings.Default);

    public IImportIdentityProvider CreateIdentityProvider() => new AcadSharpImportIdentityProvider();
}
