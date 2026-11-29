namespace TemplateApp.Core.Widgets;

public static class WidgetProfileMigration {
    public const int CurrentSchemaVersion = 1;

    public static WidgetProfileDocument Normalize(
        WidgetProfileDocument? document,
        IReadOnlyList<WidgetProfile> defaults) {
        ArgumentNullException.ThrowIfNull(defaults);
        if (defaults.Count == 0) throw new ArgumentException("At least one default widget profile is required.", nameof(defaults));

        var profiles = (document?.Profiles ?? [])
            .Where(profile => profile is not null && !string.IsNullOrWhiteSpace(profile.Id))
            .GroupBy(profile => profile.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
        if (profiles.Count == 0) profiles.AddRange(defaults);

        var profileIds = profiles.Select(profile => profile.Id).ToHashSet(StringComparer.Ordinal);
        var fallbackProfileId = profiles[0].Id;
        var assignments = (document?.Assignments ?? [])
            .Where(assignment => assignment is not null && !string.IsNullOrWhiteSpace(assignment.InstanceId))
            .GroupBy(assignment => assignment.InstanceId, StringComparer.Ordinal)
            .Select(group => group.First() with {
                ProfileId = profileIds.Contains(group.First().ProfileId) ? group.First().ProfileId : fallbackProfileId
            })
            .ToList();

        return new WidgetProfileDocument(CurrentSchemaVersion, profiles, assignments);
    }
}
