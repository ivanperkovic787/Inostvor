using Inostvor.Core.Model.Project;
using Inostvor.Data.Project;
using Shouldly;
using Xunit;

namespace Inostvor.Data.Tests;

/// <summary>
/// N5.4 4.4e: izbor raspoređivača živi u <c>NestingProfile.Settings</c> i MORA preživjeti spremanje u
/// datoteku i ponovno učitavanje. Dosad ništa nije provjeravalo da <c>Settings</c> prolazi kroz
/// <c>ProjectStore</c> (System.Text.Json).
/// </summary>
public sealed class NestingProfileRoundTripTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inostvor_np_").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task IzborRasporedivaca_PrezivljavaSpremanjeIUcitavanje()
    {
        var profil = NestingProfile.Default with
        {
            SpacingBetweenParts = 7.0,
            Settings = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [NestingProfile.ArrangeStrategySettingKey] = "inostvor.arrange.nfp",
            },
        };
        var doc = new ProjectDocument { Name = "Profil", NestingProfile = profil };

        var path = Path.Combine(_dir, "profil.ino");
        var store = new ProjectStore([]);
        await store.SaveAsync(doc, path);
        var loaded = await store.LoadAsync(path);

        var ucitan = loaded.Document.NestingProfile;
        ucitan.Settings[NestingProfile.ArrangeStrategySettingKey].ShouldBe("inostvor.arrange.nfp");
        ucitan.SpacingBetweenParts.ShouldBe(7.0);
        ucitan.Id.ShouldBe(profil.Id);
    }
}
