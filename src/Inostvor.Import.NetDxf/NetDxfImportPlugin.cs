using Microsoft.Extensions.Logging;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Import;
using Inostvor.Sdk;
using Inostvor.Sdk.Import;

namespace Inostvor.Import.NetDxf;

/// <summary>
/// Registracija netDxf importera kroz plugin kontrakt (isti put kao budući vanjski plugini). R3-E: daje i identitet
/// uvoza (<see cref="IImportIdentitySource"/>) — isti <see cref="NetDxfImportIdentityProvider"/> kao prije usmjerivača.
/// </summary>
internal sealed class NetDxfImportPlugin : IImportPlugin, IImportIdentitySource
{
    private ILogger? _logger;

    public string Id => "inostvor.import.netdxf";

    public string Name => "DXF import (netDxf)";

    public Version Version => new(1, 0, 0);

    public IReadOnlyList<string> FileExtensions { get; } = [".dxf"];

    public void Initialize(IPluginHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _logger = host.Logger;
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Import plugin registriran: {Name} ({Id})", Name, Id);
        }
    }

    public IDxfImporter CreateImporter() => new NetDxfImporter(ImportSettings.Default);

    public IImportIdentityProvider CreateIdentityProvider() => new NetDxfImportIdentityProvider();
}
