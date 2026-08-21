using System.Diagnostics.CodeAnalysis;
using Inostvor.Core.Model.Toolpath;

namespace Inostvor.Core.Abstractions;

/// <summary>
/// ADR-035 Inc 1 — Layer 1 cache SKUPOG koraka (<see cref="IToolpathGenerator"/>): ključ
/// <see cref="PartProcessingFingerprint"/> → base <see cref="ToolpathProgram"/>. Toolpath je izvedeni
/// artefakt (ADR-005/006); ovo je perzistabilni cache tog JEDNOG skupog izlaza (NE cijeli PartResult).
///
/// Ključ je <see cref="PartProcessingFingerprint"/> (ADR-014: geometrija + debljina + tehnologija-snapshot
/// + nul-točka + isključenja). Machine/Material/Placement NAMJERNO NISU u ključu (ADR-034 + ADR-014) —
/// ne invalidiraju base putanju. <see cref="Snapshot"/>/<see cref="Seed"/> premošćuju perzistenciju
/// (spremanje/učitavanje kroz ProjectStore); cache nikad nije izvor istine.
/// </summary>
public interface IBaseToolpathCache
{
    /// <summary>Vraća spremljeni base toolpath za ključ, ili <c>false</c> (miss → skupi izračun).</summary>
    bool TryGet(PartProcessingFingerprint key, [NotNullWhen(true)] out ToolpathProgram? program);

    /// <summary>Sprema base toolpath pod ključem (nakon skupe generacije).</summary>
    void Store(PartProcessingFingerprint key, ToolpathProgram program);

    /// <summary>Serijalizabilna slika cachea za perzistenciju (stamp PipelineVersion cijelog snapshota).</summary>
    BaseToolpathCacheSnapshot Snapshot();

    /// <summary>Učitava unose iz snapshota (merge). PipelineVersion valjanost gatea ProjectStore prije poziva.</summary>
    void Seed(BaseToolpathCacheSnapshot snapshot);
}

/// <summary>ADR-035 Inc 1 — jedan perzistirani unos Layer-1 cachea: PartProcessingFingerprint (string) → ToolpathProgram.</summary>
public sealed record BaseToolpathEntry(string Fingerprint, ToolpathProgram Program);

/// <summary>
/// ADR-035 Inc 1 — serijalizabilna slika Layer-1 cachea. <see cref="PipelineVersion"/> gatea CIJELI snapshot:
/// pri učitavanju, ako ne odgovara aktualnom (ADR-006), cijeli se odbacuje (PartProcessingFingerprint NE nosi
/// verziju cjevovoda, pa je verzija gate na razini snapshota). Sprema samo <see cref="ToolpathProgram"/>.
/// </summary>
public sealed record BaseToolpathCacheSnapshot(int PipelineVersion, IReadOnlyList<BaseToolpathEntry> Entries);
