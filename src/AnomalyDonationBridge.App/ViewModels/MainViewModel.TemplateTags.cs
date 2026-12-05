using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App.ViewModels;

public sealed record TemplateTagUsage(TemplateTag Tag, int Count);

public sealed partial class MainViewModel
{
    public const int TemplateTagsSectionIndex = 8;

    private bool _showTemplateTags = true;
    private bool _showTemplateTagPanel = true;
    private string? _tagRowsProfileId;
    private IReadOnlyList<TemplateTagUsage> _templateTagRows = Array.Empty<TemplateTagUsage>();
    internal Task PendingTemplateTagWrites { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<TemplateTagUsage> TemplateTagRows => _templateTagRows;
    public bool HasSelectedTemplateTagFilters => SelectedTemplateBrowser?.HasTagFilters == true;
    public bool ShowTemplateTags
    {
        get => _showTemplateTags;
        set
        {
            if (SetProperty(ref _showTemplateTags, value)) SaveViewPreferences();
        }
    }

    public bool ShowTemplateTagPanel
    {
        get => _showTemplateTagPanel;
        set
        {
            if (SetProperty(ref _showTemplateTagPanel, value)) SaveViewPreferences();
        }
    }

    internal string TemplateTagProfileId => _runtime.Settings.ActiveProfileId;
    internal string TagKeyFor(ActionViewModel card) => TagKeyFor(TemplateTagProfileId, card);
    internal static string TagKeyFor(string profileId, ActionViewModel card) => TemplateTagCatalog.CardKey(profileId, card.IsUserPreset, card.Id);

    internal IReadOnlyList<string> TagsForCard(string profileId, string key) => _runtime.UiPreferences.TemplateTagsFor(profileId).ForCard(key);

    internal Task UpdateTemplateTagsAsync(Func<TemplateTagCatalog, TemplateTagCatalog> change) =>
        UpdateTemplateTagsAsync(TemplateTagProfileId, change);

    internal Task UpdateTemplateTagsAsync(string profileId, Func<TemplateTagCatalog, TemplateTagCatalog> change)
    {
        var operation = ApplyTemplateTagsAsync(profileId, change);
        PendingTemplateTagWrites = Task.WhenAll(PendingTemplateTagWrites, ObserveWriteAsync(operation));
        return operation;
    }

    private static async Task ObserveWriteAsync(Task operation)
    {
        try { await operation; }
        catch { /* The action that requested the write owns presentation of its error. */ }
    }

    private async Task ApplyTemplateTagsAsync(string profileId, Func<TemplateTagCatalog, TemplateTagCatalog> change)
    {
        await _runtime.UpdateUiPreferencesAsync(current => _runtime.Profiles.Any(profile => profile.Id == profileId)
            ? current.WithTemplateTagsFor(profileId, change(current.TemplateTagsFor(profileId)))
            : current);
        RefreshTemplateTags();
    }

    private async Task CopyTemplateTagsAsync(string profileId, string sourceKey, string targetKey)
    {
        if (TagsForCard(profileId, sourceKey).Count == 0) return;
        try { await UpdateTemplateTagsAsync(profileId, tags => tags.CopyCard(sourceKey, targetKey)); }
        catch (Exception exception) { Notice = "Карточка сохранена. Не удалось перенести теги. " + exception.Message; }
    }

    private async Task ForgetTemplateTagsAsync(string profileId, string key)
    {
        if (TagsForCard(profileId, key).Count == 0) return;
        try { await UpdateTemplateTagsAsync(profileId, tags => tags.RemoveCard(key)); }
        catch (Exception exception) { Notice = "Карточка удалена. Не удалось обновить сохранённые теги. " + exception.Message; }
    }

    private void RefreshTemplateTags()
    {
        var settings = _runtime.Settings;
        var activeProfileId = settings.ActiveProfileId;
        if (_tagRowsProfileId != activeProfileId)
        {
            _tagRowsProfileId = activeProfileId;
            ActiveBrowser.SetTagFilter([]);
            UserPresetBrowser.SetTagFilter([]);
        }
        var state = _runtime.UiPreferences.TemplateTagsFor(activeProfileId);
        var tags = state.Tags.ToArray();
        var definitions = tags.Select((tag, index) => (Tag: tag, Index: index))
            .ToDictionary(item => item.Tag.Id, StringComparer.Ordinal);
        var keys = settings.Actions.Select(card => TemplateTagCatalog.CardKey(activeProfileId, false, card.Id))
            .Concat(settings.UserPresets.Select(card => TemplateTagCatalog.CardKey(activeProfileId, true, card.Id)))
            .Distinct(StringComparer.Ordinal);
        var counts = keys.SelectMany(state.ForCard).GroupBy(id => id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        IReadOnlyList<TemplateTagUsage> rows = tags.Select(tag => new TemplateTagUsage(tag, counts.GetValueOrDefault(tag.Id))).ToArray();
        if (!_templateTagRows.SequenceEqual(rows)) SetProperty(ref _templateTagRows, rows, nameof(TemplateTagRows));

        RefreshCards(ActiveActions, ActiveBrowser);
        RefreshCards(UserPresets, UserPresetBrowser);
        return;

        void RefreshCards(IEnumerable<ActionViewModel> cards, ActionBrowserViewModel browser)
        {
            var changed = false;
            foreach (var card in cards)
            {
                var ids = state.ForCard(TagKeyFor(activeProfileId, card));
                changed |= card.SetTemplateTags(ids.Where(definitions.ContainsKey).Select(id => definitions[id])
                    .OrderBy(item => item.Index).Select(item => item.Tag).ToArray());
            }
            if (!browser.SetKnownTags(tags) && changed) browser.InvalidateSource();
        }
    }
}
