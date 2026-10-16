using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;
using Microsoft.Extensions.Logging;

namespace Inostvor.Import.AcadSharp;

/// <summary>
/// R3-C: DWG importer kroz plugin kontrakt. Postoji, ali u R3-C NIJE registriran ni u DI ni u aplikaciji
/// (usmjeravanje <c>.dxf</c>/<c>.dwg</c> je R3-D; dok ga nema, drugi <c>IImportPlugin</c> u DI-ju bi zamijenio DXF importer).
/// </summary>
internal sealed class AcadSharpImportPlugin : IImportPlugin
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
}
