using System.Text.Json;

namespace Inostvor.App.Services;

/// <summary>
/// Zadane vrijednosti nove pozicije (Opcije > JOB > „Nova pozicija"): zadani stroj i materijal. Prazno = nudi se zadnje korišteno.
/// Pamti i zadnje potvrđene vrijednosti (stroj, materijal, debljina, količina), pa vrijede i nakon ponovnog pokretanja.
/// Oštećena datoteka = bez zadanih (nikad ne baca pri čitanju).
/// </summary>
internal static class JobDefaults
{
    private static readonly string FilePath = Path.Combine(CadUserSettings.Directory, "job-defaults.json");

    private static Data? _data;

    /// <summary>Zadani stroj (Id iz biblioteke) ili null = zadnji korišten.</summary>
    public static Guid? DefaultMachineId => Load().DefaultMachineId;

    /// <summary>Zadani materijal ili prazno = zadnji korišten.</summary>
    public static string DefaultMaterial => Load().DefaultMaterial ?? "";

    public static Guid? LastMachineId => Load().LastMachineId;

    public static string LastMaterial => Load().LastMaterial ?? "";

    public static double LastThicknessMm => Load().LastThicknessMm is > 0 and var t && double.IsFinite(t) ? t : 2.0;

    public static int LastQuantity => Math.Max(1, Load().LastQuantity);

    /// <summary>Stroj koji se nudi: zadani, inače zadnji korišten.</summary>
    public static Guid? OfferedMachineId => DefaultMachineId ?? LastMachineId;

    /// <summary>Materijal koji se nudi: zadani, inače zadnji korišten.</summary>
    public static string OfferedMaterial => DefaultMaterial.Length > 0 ? DefaultMaterial : LastMaterial;

    public static void SetDefaults(Guid? machineId, string? material)
    {
        var d = Load();
        d.DefaultMachineId = machineId;
        d.DefaultMaterial = material?.Trim() ?? "";
        Save(d);
    }

    public static void RememberLast(Guid? machineId, string material, double thicknessMm, int quantity)
    {
        var d = Load();
        d.LastMachineId = machineId;
        d.LastMaterial = material;
        d.LastThicknessMm = thicknessMm;
        d.LastQuantity = quantity;
        Save(d);
    }

    private static Data Load()
    {
        if (_data is not null)
        {
            return _data;
        }

        try
        {
            _data = File.Exists(FilePath) ? JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _data = null;
        }

        _data ??= new Data();
        return _data;
    }

    private static void Save(Data d)
    {
        _data = d;
        try
        {
            Directory.CreateDirectory(CadUserSettings.Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(d));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Bez prava pisanja: vrijedi do kraja sesije.
        }
    }

    private sealed class Data
    {
        public Guid? DefaultMachineId { get; set; }

        public string? DefaultMaterial { get; set; }

        public Guid? LastMachineId { get; set; }

        public string? LastMaterial { get; set; }

        public double LastThicknessMm { get; set; } = 2.0;

        public int LastQuantity { get; set; } = 1;
    }
}
