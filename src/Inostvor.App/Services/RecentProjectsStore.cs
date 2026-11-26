using System.Text.Json;

namespace Inostvor.App.Services;

/// <summary>
/// Popis zadnje otvorenih/spremljenih .ino projekata (JOB &gt; Nedavno). Čuva se kao mala JSON datoteka u lokalnim
/// podacima aplikacije. Sve operacije su otporne na pogreške (oštećena datoteka, nedostupan disk): nikad ne bacaju
/// iznimku i nikad ne diraju datotečni sustav projekata s popisa — postojanje projekta provjerava tek klik.
/// </summary>
internal sealed class RecentProjectsStore
{
    public const int MaxItems = 5;

    private readonly string _filePath;
    private List<string> _items = [];

    public RecentProjectsStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Inostvor", "recent-projects.json");
        Load();
    }

    /// <summary>Najnoviji prvi; najviše <see cref="MaxItems"/>.</summary>
    public IReadOnlyList<string> Items => _items;

    /// <summary>Stavlja putanju na vrh (duplikati se spajaju bez obzira na velika/mala slova) i sprema popis.</summary>
    public void Touch(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        _items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _items.Insert(0, path);
        if (_items.Count > MaxItems)
        {
            _items.RemoveRange(MaxItems, _items.Count - MaxItems);
        }

        Save();
    }

    /// <summary>Izbacuje putanju (npr. projekt na izvađenom sticku koji više ne postoji).</summary>
    public void Remove(string path)
    {
        if (_items.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            Save();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Oštećen ili nedostupan zapis popisa Nedavno daje prazan popis; aplikacija ne smije pasti zbog njega.")]
    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var loaded = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_filePath));
            if (loaded is not null)
            {
                _items = [.. loaded.Where(p => !string.IsNullOrWhiteSpace(p)).Take(MaxItems)];
            }
        }
        catch (Exception)
        {
            _items = [];
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design", "CA1031:Do not catch general exception types",
        Justification = "Neuspjelo spremanje popisa Nedavno nije kritično; popis ostaje u memoriji.")]
    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_filePath, JsonSerializer.Serialize(_items));
        }
        catch (Exception)
        {
            // ignorirano: popis je samo pogodnost
        }
    }
}
