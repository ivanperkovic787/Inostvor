using Inostvor.Core.Model.Project;

namespace Inostvor.Core.Services;

/// <summary>
/// ADR-033 §9: migracija starih projekata na Part-level stroj. Dio BEZ stroja naslijedi legacy
/// <see cref="ProjectDocument.Machine"/> (jedina proizvodna uloga tog polja + import seed). Idempotentno:
/// dio koji VEĆ ima stroj se NE dira — JOB s više strojeva preživljava bez implicitne normalizacije.
/// Nakon migracije <c>Document.Machine</c> nije proizvodni autoritet; svi servisi čitaju <c>Part.Machine</c>.
/// </summary>
public static class PartMachineMigration
{
    public static ProjectDocument Apply(ProjectDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Parts.Count == 0)
        {
            return document;
        }

        var anyMissing = false;
        var migrated = new List<Part>(document.Parts.Count);
        foreach (var part in document.Parts)
        {
            if (part.Machine is null)
            {
                anyMissing = true;
                migrated.Add(part with { Machine = document.Machine });
            }
            else
            {
                migrated.Add(part); // već klasificiran — bez prepisivanja (multi-machine ostaje netaknut)
            }
        }

        return anyMissing ? document with { Parts = migrated } : document;
    }
}
