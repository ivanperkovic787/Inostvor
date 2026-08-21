using System.Diagnostics.CodeAnalysis;
using Inostvor.Core.Abstractions;
using Inostvor.Core.Model.Project;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-035 Inc 1 — in-memory Layer-1 base-toolpath cache. Ključ je <see cref="PartProcessingFingerprint"/>
/// (value-equality readonly record struct). <see cref="PartProcessor"/> ga konzultira oko skupog
/// <see cref="IToolpathGenerator"/>; <see cref="Snapshot"/>/<see cref="Seed"/> premošćuju perzistenciju
/// (ProjectStore). Nije izvor istine — brisanje ne mijenja Part.
/// </summary>
public sealed class InMemoryBaseToolpathCache : IBaseToolpathCache
{
    private readonly Dictionary<PartProcessingFingerprint, ToolpathProgram> _cache = new();

    public bool TryGet(PartProcessingFingerprint key, [NotNullWhen(true)] out ToolpathProgram? program)
        => _cache.TryGetValue(key, out program);

    public void Store(PartProcessingFingerprint key, ToolpathProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        _cache[key] = program;
    }

    public BaseToolpathCacheSnapshot Snapshot()
        => new(CacheKey.PipelineVersion, [.. _cache.Select(kv => new BaseToolpathEntry(kv.Key.Value, kv.Value))]);

    public void Seed(BaseToolpathCacheSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        foreach (var entry in snapshot.Entries)
        {
            _cache[new PartProcessingFingerprint(entry.Fingerprint)] = entry.Program;
        }
    }
}
