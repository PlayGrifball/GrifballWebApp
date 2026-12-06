namespace GrifballWebApp.Application.Spartan;

/// <summary>A piece a core can wear in a region: <see cref="Name"/> is what a loadout's armor names it, null for the pieces (some kits) reached only by ids.</summary>
public sealed record SpartanCatalogPiece(int Permutation, string? Name);

/// <summary>A region of a core. <see cref="Kind"/> is REGION (named by <see cref="Key"/> in a loadout's armor) or KIT (a kit's own regions, reached by ids).</summary>
public sealed record SpartanCatalogRegion(string Kind, string Key, int Region, IReadOnlyList<SpartanCatalogPiece> Pieces);

/// <summary>A core: its regions, and the body types and prosthetics it can show (null: the default body only).</summary>
public sealed record SpartanCatalogCore(string Name, IReadOnlyList<SpartanCatalogRegion> Regions, SpartanCatalogBody? Body = null);

/// <summary>What a core's body can be: its body types and each limb's prosthetics, each list starting with the default (Medium, None) and holding only the options the core has pieces for.</summary>
public sealed record SpartanCatalogBody(IReadOnlyList<string> BodyTypes, IReadOnlyList<string> LeftArm, IReadOnlyList<string> RightArm,
    IReadOnlyList<string> LeftLeg, IReadOnlyList<string> RightLeg)
{
    /// <summary>The default body alone: what a core the render service gives no options for can show.</summary>
    public static readonly SpartanCatalogBody Default = new([SpartanBody.Medium], [SpartanBody.None], [SpartanBody.None], [SpartanBody.None], [SpartanBody.None]);
}

/// <summary>Halo's body options, by the names its customization gives a player's body (Small, Medium, Large; None, Extremity, Half, Full).</summary>
public static class SpartanBody
{
    public const string Medium = "Medium";
    public const string None = "None";

    /// <summary>The value to keep: null for the default (Medium, None) or nothing given, else the value as given.</summary>
    public static string? Chosen(string? value, string standard) => string.IsNullOrWhiteSpace(value) || value == standard ? null : value;
}

/// <summary>
/// A weapon a stance can hold: <see cref="Tags"/> are the action pose weaponTagIds that mean it, <see cref="CoreType"/> the Halo weapon
/// core (e.g. WeaponCommando) whose equipped theme gives its coating (null when it has none), <see cref="Coatings"/> its coating ids.
/// </summary>
public sealed record SpartanCatalogWeapon(string Name, string? CoreType, IReadOnlyList<int> Tags, IReadOnlyList<string> Coatings);

/// <summary>A pose the render service can add to a model as a clip named <see cref="Name"/>: its stance id, and the weapon it holds (null for none).</summary>
public sealed record SpartanCatalogPose(string Name, int Stance, string? Weapon);

/// <summary>What the render service says a loadout may name. <see cref="PendingCores"/> are still being prepared there.</summary>
public sealed record SpartanCatalog(
    IReadOnlyList<SpartanCatalogCore> Cores,
    IReadOnlyList<string> Coatings,
    IReadOnlyList<string> PendingCores,
    IReadOnlyList<string> Visors,
    IReadOnlyList<SpartanCatalogWeapon>? Weapons = null,
    IReadOnlyList<SpartanCatalogPose>? Poses = null)
{
    /// <summary>The weapon an action pose's weaponTagId means, or null (no tag, or one no weapon has).</summary>
    public SpartanCatalogWeapon? WeaponOf(int? weaponTagId)
        => weaponTagId is int tag ? (Weapons ?? []).FirstOrDefault(w => w.Tags.Contains(tag)) : null;
}

/// <summary>The render service's catalog, kept for a few minutes; null when the service cannot be reached.</summary>
public interface ISpartanCatalogSource
{
    Task<SpartanCatalog?> Get(CancellationToken ct = default);
}

/// <summary>A piece by the game's ids, for the pieces that have no name.</summary>
public sealed record SpartanPartChoice(int Region, int Permutation);

/// <summary>A Spartan as a player chose it: the core, pieces by region key, pieces by ids, the coating, the visor and whether the damage and grime layer is left off (it is, unless chosen otherwise), per weapon (by name) the coating it wears when a stance holds it, and the body (Halo's body type: Small, Medium or Large; each arm's prosthetic: None, Extremity, Half or Full; each leg's: None or Full). Anything left out is the core's default (a weapon's: the coating equipped in Halo; the body: Medium, no prosthetics).</summary>
public sealed record SpartanChoice(
    string Core,
    IReadOnlyDictionary<string, string>? Armor = null,
    IReadOnlyList<SpartanPartChoice>? Parts = null,
    string? Coating = null,
    string? Visor = null,
    bool DisableDamage = true,
    IReadOnlyDictionary<string, string>? WeaponCoatings = null,
    string? BodyType = null,
    string? LeftArm = null,
    string? RightArm = null,
    string? LeftLeg = null,
    string? RightLeg = null)
{
    /// <summary>The choice with each body option that is the default (Medium, None, or nothing) left out.</summary>
    public SpartanChoice WithChosenBody() => this with
    {
        BodyType = SpartanBody.Chosen(BodyType, SpartanBody.Medium),
        LeftArm = SpartanBody.Chosen(LeftArm, SpartanBody.None),
        RightArm = SpartanBody.Chosen(RightArm, SpartanBody.None),
        LeftLeg = SpartanBody.Chosen(LeftLeg, SpartanBody.None),
        RightLeg = SpartanBody.Chosen(RightLeg, SpartanBody.None),
    };

    /// <summary>The choice with only the body options <paramref name="body"/> offers, and none that is the default: Halo gives a player one
    /// body for every core, and a core without (say) body types shows the default.</summary>
    public SpartanChoice WithBodyOf(SpartanCatalogBody body)
    {
        static string? Kept(string? value, IReadOnlyList<string> offered) => value is not null && offered.Contains(value, StringComparer.Ordinal) ? value : null;
        var chosen = WithChosenBody();
        return chosen with
        {
            BodyType = Kept(chosen.BodyType, body.BodyTypes),
            LeftArm = Kept(chosen.LeftArm, body.LeftArm),
            RightArm = Kept(chosen.RightArm, body.RightArm),
            LeftLeg = Kept(chosen.LeftLeg, body.LeftLeg),
            RightLeg = Kept(chosen.RightLeg, body.RightLeg),
        };
    }

    /// <summary>Whether a body option other than the default is chosen (a method: it is no part of the choice as kept or sent).</summary>
    public bool HasChosenBody() => WithChosenBody() is not { BodyType: null, LeftArm: null, RightArm: null, LeftLeg: null, RightLeg: null };
}
