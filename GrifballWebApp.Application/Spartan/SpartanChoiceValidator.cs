namespace GrifballWebApp.Application.Spartan;

/// <summary>Checks a player's Spartan against the render service's catalog: only what it can render passes.</summary>
public static class SpartanChoiceValidator
{
    /// <summary>The problems with the choice, each in a sentence for the player; empty when the render service can render it.</summary>
    public static IReadOnlyList<string> Validate(SpartanChoice choice, SpartanCatalog catalog)
    {
        var problems = new List<string>();
        var core = catalog.Cores.FirstOrDefault(c => string.Equals(c.Name, choice.Core, StringComparison.Ordinal));
        if (core is null)
        {
            problems.Add(catalog.PendingCores.Contains(choice.Core, StringComparer.Ordinal)
                ? $"The core '{choice.Core}' is still being prepared; try again in a few minutes"
                : $"There is no core '{choice.Core}'");
            return problems;
        }

        var named = core.Regions.Where(r => r.Kind == "REGION").ToDictionary(r => r.Key, StringComparer.Ordinal);
        foreach (var (key, name) in choice.Armor ?? new Dictionary<string, string>())
        {
            if (!named.TryGetValue(key, out var region))
                problems.Add($"The core '{core.Name}' has no region '{key}'");
            else if (string.IsNullOrEmpty(name) || !region.Pieces.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
                problems.Add($"The region '{key}' of '{core.Name}' has no piece '{name}'");
        }

        var seenRegions = new HashSet<int>();
        foreach (var part in choice.Parts ?? [])
        {
            if (!seenRegions.Add(part.Region))
                problems.Add($"The region {part.Region} is given more than once in the parts");
            else if (!core.Regions.Any(r => r.Region == part.Region && r.Pieces.Any(p => p.Permutation == part.Permutation)))
                problems.Add($"The core '{core.Name}' has no piece {part.Permutation} in the region {part.Region}");
        }

        if (choice.Coating is not null && !catalog.Coatings.Contains(choice.Coating, StringComparer.Ordinal))
            problems.Add($"There is no coating '{choice.Coating}'");
        if (choice.Visor is not null && !catalog.Visors.Contains(choice.Visor, StringComparer.Ordinal))
            problems.Add($"There is no visor '{choice.Visor}'");
        problems.AddRange(WeaponProblems(choice, catalog));
        problems.AddRange(BodyProblems(choice, core));
        return problems;
    }

    // Only the body options the core can show: the picker offers no others
    private static IEnumerable<string> BodyProblems(SpartanChoice choice, SpartanCatalogCore core)
    {
        var body = core.Body ?? SpartanCatalogBody.Default;
        var chosen = choice.WithChosenBody();
        (string What, string? Value, IReadOnlyList<string> Offered)[] options =
        [
            ("body type", chosen.BodyType, body.BodyTypes),
            ("left arm", chosen.LeftArm, body.LeftArm),
            ("right arm", chosen.RightArm, body.RightArm),
            ("left leg", chosen.LeftLeg, body.LeftLeg),
            ("right leg", chosen.RightLeg, body.RightLeg),
        ];
        foreach (var (what, value, offered) in options)
        {
            if (value is not null && !offered.Contains(value, StringComparer.Ordinal))
                yield return $"The core '{core.Name}' has no {what} '{value}'";
        }
    }

    private static IEnumerable<string> WeaponProblems(SpartanChoice choice, SpartanCatalog catalog)
    {
        foreach (var (name, coating) in (choice.WeaponCoatings ?? new Dictionary<string, string>()).OrderBy(w => w.Key, StringComparer.Ordinal))
        {
            var weapon = (catalog.Weapons ?? []).FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.Ordinal));
            if (weapon is null)
                yield return $"There is no weapon '{name}'";
            else if (!weapon.Coatings.Contains(coating, StringComparer.Ordinal))
                yield return $"The weapon '{name}' has no coating '{coating}'";
        }
    }
}
