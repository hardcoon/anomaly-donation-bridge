using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnomalyDonationBridge.Persistence;

public sealed record PriceSortRateCache(DateOnly EffectiveDate, IReadOnlyDictionary<string, decimal> RublesPerUnit);

// Presentation preferences are deliberately separate from editable donation rules.
public sealed record UiPreferences
{
    public string ThemeColor { get; init; } = "yellow";
    public int InterfaceScalePercent { get; init; } = 100;
    // null preserves the existing settings.json light/dark choice until the
    // user explicitly chooses a background in the new presentation picker.
    public bool? UseLightTheme { get; init; }
    public bool UseTransparencyEffects { get; init; } = true;
    // null keeps every supported currency enabled for existing installations.
    // An explicit empty list disables automatic calculation, not manual prices.
    public List<string>? AutomaticPriceCurrencies { get; init; }
    public PriceSortRateCache? LastPriceSortRates { get; init; }
    public bool ShowTemplateDescriptions { get; init; }
    public bool ShowTemplateTags { get; init; } = true;
    public bool ShowTemplateTagPanel { get; init; } = true;
    [JsonPropertyName("templateTags"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TemplateTagCatalog? LegacyTemplateTags { get; init; }
    public Dictionary<string, TemplateTagCatalog> TemplateTagsByProfile { get; init; } = new(StringComparer.Ordinal);
    public bool GroupActiveByTag { get; init; } = true;
    public bool GroupUserPresetsByTag { get; init; } = true;
    public TemplatePriceOrder ActiveTemplatePriceOrder { get; init; }
    public TemplatePriceOrder UserTemplatePriceOrder { get; init; }
    // Keep an old build from rejecting all UI preferences on an unrecognized enum value.
    public bool ActiveTemplateSortByTag { get; init; }
    public bool UserTemplateSortByTag { get; init; }
    public bool ActiveExportAmountFirst { get; init; }
    public bool ActiveExportNumberRows { get; init; } = true;
    public bool ActiveExportShowTagHeadings { get; init; } = true;
    public bool VotingSettingsPanelCollapsed { get; init; }
    public bool VotingGenerationPanelCollapsed { get; init; }
    public bool ViewerChatShowTimestamps { get; init; }
    public string ActiveCategory { get; init; } = "all";
    public string ActivePlayerSubcategory { get; init; } = "all";
    public string PresetCategory { get; init; } = "all";
    public string PresetPlayerSubcategory { get; init; } = "all";
    public int ActiveColumns { get; init; } = 2;
    public bool AutomaticActiveColumns { get; init; }
    public bool CompactActiveActions { get; init; }
    public Dictionary<string, Dictionary<string, string>> ActivePriceGroupNamesByProfile { get; init; } =
        new(StringComparer.Ordinal);
    public int PresetColumns { get; init; } = 2;
    public bool AutomaticPresetColumns { get; init; }
    public bool CompactPresets { get; init; }
    public string UserPresetCategory { get; init; } = "all";
    public string UserPresetPlayerSubcategory { get; init; } = "all";
    public int UserPresetColumns { get; init; } = 2;
    public bool AutomaticUserPresetColumns { get; init; }
    public bool CompactUserPresets { get; init; }

    public TemplateTagCatalog TemplateTagsFor(string profileId) =>
        TemplateTagsByProfile.GetValueOrDefault(profileId) ?? new();

    public UiPreferences WithTemplateTagsFor(string profileId, TemplateTagCatalog catalog)
    {
        var previous = TemplateTagsByProfile.GetValueOrDefault(profileId);
        if (ReferenceEquals(previous, catalog) || previous is null && catalog.Tags.Count == 0) return this;
        var profiles = new Dictionary<string, TemplateTagCatalog>(TemplateTagsByProfile, StringComparer.Ordinal);
        if (catalog.Tags.Count == 0) profiles.Remove(profileId);
        else profiles[profileId] = catalog;
        return this with { TemplateTagsByProfile = profiles };
    }

    public UiPreferences MigrateTemplateTags(AppSettings settings)
    {
        if (LegacyTemplateTags is not { } legacy) return this;
        var active = settings.ActiveProfileId;
        var scopes = settings.Profiles.Where(profile => profile.Id != active)
            .Select(profile => (Id: profile.Id, Actions: profile.Actions, UserPresets: profile.UserPresets))
            .Append((Id: active, Actions: settings.Actions, UserPresets: settings.UserPresets));
        var assignments = scopes.ToDictionary(scope => scope.Id, scope => scope.Actions
            .Select(card => TemplateTagCatalog.CardKey(scope.Id, false, card.Id))
            .Concat(scope.UserPresets.Select(card => TemplateTagCatalog.CardKey(scope.Id, true, card.Id)))
            .Distinct(StringComparer.Ordinal)
            .Where(legacy.Cards.ContainsKey)
            .ToDictionary(key => key, key => legacy.Cards[key].ToList(), StringComparer.Ordinal), StringComparer.Ordinal);
        var assignedInAnyProfile = assignments.Values.SelectMany(cards => cards.Values).SelectMany(ids => ids).ToHashSet(StringComparer.Ordinal);
        var migrated = this with { LegacyTemplateTags = null };
        foreach (var (profileId, cards) in assignments)
        {
            if (migrated.TemplateTagsByProfile.ContainsKey(profileId)) continue;
            var local = cards.Values.SelectMany(ids => ids).ToHashSet(StringComparer.Ordinal);
            // Legacy tags without a card have no recorded owner. Keep them in the profile being opened.
            var tags = legacy.Tags.Where(tag => local.Contains(tag.Id) || profileId == active && !assignedInAnyProfile.Contains(tag.Id)).ToList();
            migrated = migrated.WithTemplateTagsFor(profileId, new() { Tags = tags, Cards = cards });
        }
        return migrated;
    }
}

public sealed class JsonUiPreferencesStore(AppPaths paths)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public const string FileName = "ui-preferences.v2.json";
    private string FilePath => Path.Combine(paths.RootDirectory, FileName);
    private string LegacyFilePath => Path.Combine(paths.RootDirectory, "ui-preferences.json");

    public async Task<UiPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Older local builds can still open their original preferences without rewriting profile-scoped tags.
            var path = File.Exists(FilePath) ? FilePath : LegacyFilePath;
            if (!File.Exists(path)) return new();
            await using var stream = File.OpenRead(path);
            var preferences = await JsonSerializer.DeserializeAsync<UiPreferences>(stream, JsonDefaults.Options, cancellationToken).ConfigureAwait(false) ?? new();
            return preferences with
            {
                LegacyTemplateTags = preferences.LegacyTemplateTags is { } legacy ? TemplateTagCatalog.Normalize(legacy) : null,
                TemplateTagsByProfile = (preferences.TemplateTagsByProfile ?? []).ToDictionary(pair => pair.Key,
                    pair => TemplateTagCatalog.Normalize(pair.Value), StringComparer.Ordinal)
            };
        }
        catch (JsonException) { return new(); } // A broken view preference must not block donation rules.
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(UiPreferences preferences, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            paths.EnsureExists();
            var temporary = FilePath + ".tmp";
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, preferences, JsonDefaults.Options, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, FilePath, true);
        }
        finally { _gate.Release(); }
    }
}
