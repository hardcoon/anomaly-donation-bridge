using System.Windows.Threading;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

internal static class TemplatePriceSearchTests
{
    public static async Task RunAsync()
    {
        using var temporary = new Program.TemporaryDirectory();
        await using var runtime = new BridgeRuntime(new AppPaths(temporary.Path));
        var profile = new DonationProfile { Name = "Поиск по суммам" };
        runtime.Settings.Profiles.Add(profile);
        runtime.Settings.ActiveProfileId = profile.Id;
        var model = new MainViewModel(runtime);
        var active = model.ActiveBrowser;
        var user = model.UserPresetBrowser;
        active.GroupByTags = false;
        user.GroupByTags = false;

        var tagged = new TemplateTag("tag-price-search", "Спавны", "teal");
        active.SetKnownTags([tagged]);
        var first = Action("Сыграть на гитаре", "world", 9, "RUB", TriggerComparator.GreaterOrEqual,
            extra: [Price(35, "RUB"), Price(64, "BYN"), Price(0.1m, "EUR")]);
        first.SetTemplateTags([tagged]);
        var second = Action("Превратиться в полтергейста", "world", 9, "RUB", TriggerComparator.GreaterOrEqual,
            extra: [Price(35, "RUB"), Price(64, "BYN"), Price(0.1m, "EUR")]);
        var ninety = Action("Подарок 90", "inventory", 90, "RUB");
        var euros = Action("Припасы", "inventory", 9, "EUR");
        var small = Action("Малый порог", "world", 3, "RUB", TriggerComparator.GreaterOrEqual);
        foreach (var item in new[] { first, second, ninety, euros, small }) model.ActiveActions.Add(item);

        var userRubles = Action("Изменить здоровье", "world", 9, "RUB", user: true);
        var userEuros = Action("Дождь из объектов", "world", 9, "EUR", user: true, extra: [Price(0.1m, "EUR")]);
        model.UserPresets.Add(userRubles);
        model.UserPresets.Add(userEuros);
        var libraryName = Action("Предмет 9", "inventory", 2, "RUB");
        var libraryWithPriceOnly = Action("Без числа в заголовке", "inventory", 9, "RUB");
        model.Presets.Add(libraryName);
        model.Presets.Add(libraryWithPriceOnly);

        var dispatcher = Dispatcher.CurrentDispatcher;
        void Wait() => TemplateSearchUiChecks.WaitForSearch(model, dispatcher);
        void Search(int section, string query, params ActionViewModel[] expected)
        {
            model.SelectedSectionIndex = section;
            model.TemplateSearchText = query;
            Wait();
            var browser = section switch { 0 => active, 1 => user, _ => model.PresetBrowser };
            AssertResults(browser, query, expected);
        }

        Search(0, "9", first, second, euros);
        Search(0, "9 руб", first, second);
        var group = active.VisibleEntries.Single(entry => entry.IsGroup).Group!;
        Check(group.Actions.Count == 2, "Searching by amount split a price group.");
        active.RenamePriceGroup(group, "Стартовые эффекты");
        group.IsExpanded = true;
        Search(0, "9 RUB", first, second);
        Check(ReferenceEquals(active.VisibleEntries.Single().Group, group) && group.IsExpanded,
            "Changing price notation rebuilt or collapsed the group.");

        Search(0, "0,1 EUR", first, second);
        Search(0, "0.10 eur", first, second);
        Search(0, "0,1 €", first, second);
        Search(0, "9 EUR", euros);
        Search(0, "90", ninety);
        Search(0, "подарок 90", ninety);
        Search(0, "9 USD");
        Search(0, "19 RUB"); // A donation might satisfy a >= 9 condition, but 19 is not the stored amount.
        Search(0, "9", first, second, euros);
        active.ToggleTagFilter(tagged.Id, true);
        Wait();
        AssertResults(active, "9 with tag filter", first, second);
        active.SetTagFilter([]);
        active.SelectCategory("inventory");
        Wait();
        AssertResults(active, "9 in inventory", euros);
        active.SelectCategory("all");
        Wait();

        var export = active.BuildExportRows("9 RUB").Single();
        Check(export.Action is { DisplayName: "Стартовые эффекты" } entry && entry.Triggers.Count == 4,
            "The live price query did not export the original group as one row.");
        Check(active.BuildExportRows("9 EUR").Single().Action?.Id == euros.Model.Id,
            "TXT export did not use the exact currency filter.");

        Search(1, "9", userRubles, userEuros);
        Search(1, "0,1 EUR", userEuros);
        Search(1, "9₽", userRubles);
        userRubles.Triggers[0].Model.Amount = 19;
        userRubles.Triggers[0].Refresh();
        Wait();
        AssertResults(user, "9 after changing the price");
        Search(1, "19 RUB", userRubles);
        Search(2, "9", libraryName);
        Search(2, "9 RUB");
    }

    private static TriggerRule Price(decimal amount, string currency, TriggerComparator comparator = TriggerComparator.Exact) =>
        new() { Amount = amount, Currency = currency, Comparator = comparator };

    private static ActionViewModel Action(string name, string category, decimal amount, string currency,
        TriggerComparator comparator = TriggerComparator.Exact, bool user = false, IEnumerable<TriggerRule>? extra = null) =>
        new(new ActionDefinition
        {
            DisplayName = name,
            CategoryId = category,
            HandlerId = "change_money",
            IsActive = !user,
            Triggers = [Price(amount, currency, comparator), ..(extra ?? [])]
        }, isPreset: user, isUserPreset: user);

    private static void AssertResults(ActionBrowserViewModel browser, string query, params ActionViewModel[] expected)
    {
        var visible = browser.VisibleActions.Cast<ActionViewModel>().ToArray();
        Check(visible.Length == expected.Length && visible.ToHashSet().SetEquals(expected),
            $"Unexpected results for '{query}': {string.Join(", ", visible.Select(item => item.DisplayName))}");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
