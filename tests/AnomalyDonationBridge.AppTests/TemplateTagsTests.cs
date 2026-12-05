using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

internal static class TemplateTagsTests
{
    internal static async Task RunAsync()
    {
        var active = TemplateTagCatalog.CardKey("profile", false, "same-id");
        var custom = TemplateTagCatalog.CardKey("profile", true, "same-id");
        var other = TemplateTagCatalog.CardKey("other", false, "same-id");
        var tags = new TemplateTagCatalog().CreateForCard(active, "  Помощь   герою ", "pine")
            .CreateForCard(custom, "помощь герою", "wine").CreateForCard(other, "Помощь герою", "clay");
        var tag = tags.Tags.Single();
        Check(tag is { Name: "Помощь герою", ColorId: "pine" } && tags.Cards.Count == 3 && tags.ForCard(custom).Single() == tag.Id,
            "Case-insensitive reuse or profile/card scoping failed.");
        var edited = tags.Edit(tag.Id, "Дать снаряжение", "sand");
        Check(edited.Tags.Single() == tag with { Name = "Дать снаряжение", ColorId = "sand" } &&
            edited.ForCard(active).Single() == tag.Id, "Editing a tag detached it.");
        var removedAssociation = edited.SetMembership(active, tag.Id, false);
        Check(removedAssociation.ForCard(active).Count == 0 && removedAssociation.ForCard(custom).Count == 1,
            "Unchecking a card removed a tag globally.");
        var deleted = edited.Delete(tag.Id);
        Check(deleted.Tags.Count == 0 && deleted.Cards.Count == 0 && edited.Cards.Count == 3,
            "Global deletion left references or mutated the saved snapshot.");
        Check(TemplateTagPalette.Colors.Count == 12 && TemplateTagPalette.Pick(tags.Tags) != "pine",
            "The default palette did not choose another muted color.");
        var catalog = tags.CreateForCard(active, "Мутант", "clay").CreateForCard(active, "Напарник", "slate");
        var companion = catalog.Tags[2];
        var mutant = catalog.Tags[1];
        var reordered = catalog.MoveTag(companion.Id, mutant.Id, after: false);
        Check(reordered.Tags.SequenceEqual([tag, companion, mutant]) && ReferenceEquals(reordered.Cards, catalog.Cards) &&
            ReferenceEquals(reordered.MoveTag(companion.Id, mutant.Id, after: false), reordered) &&
            reordered.MoveTag(companion.Id, mutant.Id, after: true).Tags.SequenceEqual(catalog.Tags),
            "Priority changes copied, lost or reassigned tags instead of reordering their definitions.");

        using var directory = new Program.TemporaryDirectory();
        var paths = new AppPaths(directory.Path);
        var store = new JsonUiPreferencesStore(paths);
        Check(await store.LoadAsync() is { ShowTemplateTags: true, ShowTemplateTagPanel: true, ShowTemplateDescriptions: false,
                GroupActiveByTag: true, GroupUserPresetsByTag: true },
            "Fresh preferences did not enable tag display and grouping.");
        await File.WriteAllTextAsync(Path.Combine(paths.RootDirectory, "ui-preferences.json"), "{}");
        Check(await store.LoadAsync() is { GroupActiveByTag: true, GroupUserPresetsByTag: true },
            "Existing preferences without a grouping choice did not get the new default.");
        await store.SaveAsync(new UiPreferences
        {
            TemplateTagsByProfile = new() { ["profile"] = edited.RemoveCard(other), ["other"] = edited.RemoveCard(active).RemoveCard(custom) },
            ShowTemplateTags = false, ShowTemplateTagPanel = false, ShowTemplateDescriptions = true,
            ActiveTemplatePriceOrder = TemplatePriceOrder.Ascending, UserTemplateSortByTag = true,
            GroupActiveByTag = false, GroupUserPresetsByTag = false, ViewerChatShowTimestamps = true
        });
        var restored = await store.LoadAsync();
        Check(!restored.ShowTemplateTags && !restored.ShowTemplateTagPanel && restored.ShowTemplateDescriptions &&
            restored.ActiveTemplatePriceOrder == TemplatePriceOrder.Ascending && !restored.ActiveTemplateSortByTag && restored.UserTemplateSortByTag &&
            !restored.GroupActiveByTag && !restored.GroupUserPresetsByTag && restored.ViewerChatShowTimestamps &&
            restored.TemplateTagsFor("profile").Cards.Count == 2 && restored.TemplateTagsFor("other").Cards.Count == 1 &&
            restored.TemplateTagsFor("profile").Tags.Single().Name == "Дать снаряжение" && !File.Exists(paths.SettingsFile),
            "Tag preferences did not round-trip separately from donation rules.");

        var alpha = new TemplateTag("a", "Альфа", "pine");
        var beta = new TemplateTag("b", "Бета", "clay");
        var gamma = new TemplateTag("c", "Гамма", "slate");
        var actionA = Card("Альфа 150", 150, "npc_mutants", alpha);
        var actionB = Card("Бета 50", 50, "world", beta);
        var actionC = Card("Альфа 100", 100, "npc_mutants", beta, alpha);
        var actionD = Card("Другая 100", 100, "world", gamma);
        var actionE = Card("Первая 200", 200, "world");
        var actionF = Card("Вторая 200", 200, "world");
        actionD.Model.StrictSequence = true;
        actionD.Model.GroupDelaySeconds = 5;
        var actions = new ObservableCollection<ActionViewModel>([actionA, actionE, actionB, actionD, actionC, actionF]);
        var browser = new ActionBrowserViewModel(actions, groupEqualPrices: true, supportsTags: true);
        browser.SetKnownTags([alpha, beta, gamma]);
        Check(browser.GroupByTags && browser.VisibleEntries.Count(entry => entry.IsGroup) == 2 &&
            browser.VisibleEntries.Where(entry => entry.IsTagGroup).Select(entry => entry.TagGroup?.Name).SequenceEqual(["Альфа", "Бета", "Без тегов"]),
            "Tag grouping did not organize the two functional groups and standalone cards.");
        var group = browser.VisibleEntries.First(entry => entry.IsGroup).Group!;
        browser.RenamePriceGroup(group, "Именованная группа");
        browser.PriceOrder = TemplatePriceOrder.Ascending;
        Check(browser.VisibleEntries.First(entry => !entry.IsTagGroup).Group == group && group.Actions.SequenceEqual([actionD, actionC]) &&
            group.TemplateTags.SequenceEqual([alpha, beta, gamma]) &&
            group.RenderedActions.SequenceEqual(group.Actions) && actionC.SequenceOrdinal == 2 &&
            browser.BuildExportActions().First().DisplayName == "Именованная группа",
            "Price ordering or tag grouping reordered functional members or lost their export name.");
        browser.ToggleTagFilter(beta.Id, true);
        Check(browser.VisibleEntries.Single(entry => entry.IsGroup).Group == group && group.Actions.SequenceEqual([actionD, actionC]) &&
            group.RenderedActions.SequenceEqual([actionD, actionC]) && group.StrictSequence && group.GroupDelaySeconds == 5 &&
            actionC.SequenceOrdinal == 2 && browser.BuildExportActions().Select(item => item.DisplayName).SequenceEqual(["Бета 50", "Именованная группа"]),
            "A tag did not select the whole functional group, or the filter changed its sequence or exported it twice.");
        group.IsExpanded = true;
        var sectionText = ActivePresetTextExporter.BuildRows(browser.BuildExportRows());
        Check(sectionText.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).SequenceEqual(
                ["[Бета]", "№1 Бета 50: 50 RUB", "№2 Именованная группа: 100 RUB"]),
            "The expanded price group did not export as one line under its tag heading.");
        group.IsExpanded = false;
        browser.ToggleTagFilter(alpha.Id, true);
        Check(browser.VisibleEntries.Where(entry => entry.IsTagGroup).Select(entry => entry.TagGroup?.Name).SequenceEqual(["Альфа", "Бета"]) &&
            browser.BuildExportActions().Select(item => item.DisplayName).SequenceEqual(["Именованная группа", "Альфа 150", "Бета 50"]),
            "Tag groups did not take priority over price order or included duplicate cards.");
        browser.SetKnownTags([beta, alpha, gamma]);
        Check(browser.VisibleEntries.Where(entry => entry.IsTagGroup).Select(entry => entry.TagGroup?.Name).SequenceEqual(["Бета", "Альфа"]) &&
            browser.BuildExportActions().Select(item => item.DisplayName).SequenceEqual(["Бета 50", "Именованная группа", "Альфа 150"]) &&
            group.Actions.SequenceEqual([actionD, actionC]),
            "Custom priority was not reflected in the view and export or changed the actual group sequence.");
        browser.SelectCategory("npc_mutants");
        Check(browser.VisibleActions.Contains(actionC) && !browser.VisibleActions.Contains(actionD) &&
            browser.BuildExportActions("150").Single().Id == actionA.Id &&
            browser.BuildExportActions("100").Single().DisplayName == "Именованная группа" &&
            browser.BuildExportActions("Другая").Count == 0 &&
            browser.BuildExportActions().Select(item => item.DisplayName).SequenceEqual(["Именованная группа", "Альфа 150"]),
            "The combined tag, category and search selection lost the group or leaked unrelated rows.");
        browser.SetKnownTags([beta]);
        Check(browser.TagFilterCount == 1 && !browser.HasTagFilter(alpha.Id), "A deleted tag remained as a filter.");
        browser.SetTagFilter([]);
        browser.GroupByTags = false;
        browser.PriceOrder = TemplatePriceOrder.AsListed;
        Check(actions.SequenceEqual([actionA, actionE, actionB, actionD, actionC, actionF]) && browser.VisibleEntries.Any(entry => entry.IsGroup) &&
            browser.BuildExportRows().All(row => row.TagHeading is null),
            "Presentation sort or filtering changed the execution order or real price groups.");

        browser.SelectCategory("all");
        browser.SetKnownTags([beta, alpha, gamma]);
        browser.PriceOrder = TemplatePriceOrder.TagPriority;
        Check(browser.VisibleEntries.Count == 4 && browser.VisibleEntries[0].Action == actionB && browser.VisibleEntries[1].Group == group &&
            browser.VisibleEntries[2].Action == actionA && browser.VisibleEntries[^1].Group?.Actions.SequenceEqual([actionE, actionF]) == true &&
            group.Actions.SequenceEqual([actionD, actionC]) && browser.BuildExportRows().All(row => row.TagHeading is null) &&
            browser.BuildExportActions().Take(3).Select(item => item.DisplayName).SequenceEqual(["Бета 50", "Именованная группа", "Альфа 150"]),
            "Sorting by tags without headings ignored priority, changed the group's steps, or put untagged cards first.");
        browser.SetKnownTags([alpha, beta, gamma]);
        Check(browser.VisibleEntries[0].Action == actionA && browser.VisibleEntries[1].Group == group && browser.VisibleEntries[2].Action == actionB &&
            actions.SequenceEqual([actionA, actionE, actionB, actionD, actionC, actionF]),
            "Moving a tag did not immediately sort the display or changed the underlying order.");

        var withoutStandaloneTags = new ActionBrowserViewModel([actionD, actionC, actionE, actionF],
            groupEqualPrices: true, supportsTags: true);
        Check(withoutStandaloneTags.GroupByTags && withoutStandaloneTags.VisibleEntries.Count(entry => entry.IsGroup) == 2 &&
            withoutStandaloneTags.BuildExportRows().Where(row => row.TagHeading is not null).Select(row => row.TagHeading).SequenceEqual(["Альфа", "Без тегов"]),
            "Group-only lists did not inherit tags and keep untagged price groups separate.");
        var multi = Card("Два тега", 10, "world", alpha, beta);
        var customBrowser = new ActionBrowserViewModel([multi], supportsTags: true);
        customBrowser.SetKnownTags([beta, alpha]);
        Check(customBrowser.VisibleEntries[0].TagGroup?.Tag == beta && customBrowser.BuildExportActions().Single().Id == multi.Id,
            "A card with two tags did not use the highest-priority tag, or appeared twice.");
        CheckCurrencyPriceOrder();
        await LegacyProfileTagsAsync();
        await ProfileTagsAsync();
    }

    private static void CheckCurrencyPriceOrder()
    {
        var azazel = Card("Азазель", 87, "world");
        azazel.Model.Triggers.Insert(0, new() { Amount = 0.96m, Currency = "EUR" });
        var btr = Card("БТР", 1, "world");
        btr.Model.Triggers.Add(new() { Amount = 0.01m, Currency = "EUR" });
        var guitar = Card("Гитара", 14, "world");
        var eurOnly = Card("Только EUR", 1, "world");
        eurOnly.Model.Triggers[0].Enabled = false;
        eurOnly.Model.Triggers.Add(new() { Amount = 0.10m, Currency = "EUR" });
        var unknown = Card("Без курса", 1, "world");
        unknown.Model.Triggers[0].Currency = "XYZ";
        var noPrice = Card("Без цены", 1, "world");
        noPrice.Model.Triggers.Clear();
        var browser = new ActionBrowserViewModel([azazel, unknown, guitar, eurOnly, btr, noPrice], groupEqualPrices: true, supportsTags: true)
        {
            GroupByTags = false,
            PriceOrder = TemplatePriceOrder.Ascending
        };
        Check(browser.VisibleActions.Cast<ActionViewModel>().SequenceEqual([btr, guitar, azazel, unknown, eurOnly, noPrice]),
            "Raw foreign numbers outranked ruble prices, or unpriced cards changed their order without a rate.");

        var rates = new Dictionary<string, decimal> { ["EUR"] = 90m };
        browser.SetPriceSortRates(rates);
        Check(DonationCurrencyPriceCalculator.SortAmountInRubles(azazel.Model.Triggers, rates) == 87m &&
            DonationCurrencyPriceCalculator.SortAmountInRubles(eurOnly.Model.Triggers, rates) == 9m &&
            browser.VisibleActions.Cast<ActionViewModel>().SequenceEqual([btr, eurOnly, guitar, azazel, unknown, noPrice]),
            "A cached rate overrode a real ruble price or was not applied to an enabled foreign-only price.");
        browser.PriceOrder = TemplatePriceOrder.Descending;
        Check(browser.BuildExportActions().Select(item => item.DisplayName).SequenceEqual(["Азазель", "Гитара", "Только EUR", "БТР", "Без курса", "Без цены"]) &&
            azazel.Model.Triggers.Select(rule => (rule.Amount, rule.Currency)).SequenceEqual([(0.96m, "EUR"), (87m, "RUB")]),
            "Descending price export moved unknown currencies to the top or rewrote configured prices.");
    }

    private static async Task LegacyProfileTagsAsync()
    {
        using var directory = new Program.TemporaryDirectory();
        var paths = new AppPaths(directory.Path);
        var source = new DonationProfile { Name = "Текущий" };
        var other = new DonationProfile { Name = "Старый" };
        var empty = new DonationProfile { Name = "Без тегов" };
        var active = Card("Активный босс", 10, "world").Model;
        var custom = Card("Пользовательский босс", 25, "npc_mutants").Model;
        other.Actions.AddRange([Card("Старый босс", 10, "world").Model, Card("Старый мутант", 15, "npc_mutants").Model]);
        var activeKey = TemplateTagCatalog.CardKey(source.Id, false, active.Id);
        var customKey = TemplateTagCatalog.CardKey(source.Id, true, custom.Id);
        var otherBoss = TemplateTagCatalog.CardKey(other.Id, false, other.Actions[0].Id);
        var otherMutant = TemplateTagCatalog.CardKey(other.Id, false, other.Actions[1].Id);
        var legacy = new TemplateTagCatalog().CreateForCard(otherMutant, "Мутант", "clay")
            .CreateForCard(activeKey, "Боссы", "olive").CreateForCard(customKey, "Боссы", "olive")
            .CreateForCard(otherBoss, "Боссы", "olive").CreateTag("Без назначения", "pine");
        var oldPath = Path.Combine(directory.Path, "ui-preferences.json");
        var oldJson = JsonSerializer.Serialize(new { templateTags = legacy, showTemplateTags = false }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await File.WriteAllTextAsync(oldPath, oldJson);
        var settings = new AppSettings
        {
            ActiveProfileId = source.Id, Profiles = [source, other, empty], Actions = [active], UserPresets = [custom]
        };
        var store = new JsonUiPreferencesStore(paths);
        var migrated = (await store.LoadAsync()).MigrateTemplateTags(settings);
        await store.SaveAsync(migrated);
        var reloaded = await store.LoadAsync();
        var current = reloaded.TemplateTagsFor(source.Id);
        var previous = reloaded.TemplateTagsFor(other.Id);
        Check(reloaded.LegacyTemplateTags is null && !reloaded.ShowTemplateTags && ReferenceEquals(reloaded.MigrateTemplateTags(settings), reloaded) &&
            current.Tags.Select(tag => tag.Name).SequenceEqual(["Боссы", "Без назначения"]) && current.Cards.Count == 2 &&
            current.ForCard(activeKey).Single() == current.Tags[0].Id && current.ForCard(customKey).Single() == current.Tags[0].Id &&
            previous.Tags.Select(tag => tag.Name).SequenceEqual(["Мутант", "Боссы"]) && previous.ForCard(otherBoss).Single() == previous.Tags[1].Id &&
            previous.ForCard(otherMutant).Single() == previous.Tags[0].Id && reloaded.TemplateTagsFor(empty.Id).Tags.Count == 0 &&
            File.ReadAllText(oldPath) == oldJson,
            "Migration lost profile assignments, priority, an unassigned tag or the original preferences.");
    }

    private static async Task ProfileTagsAsync()
    {
        using var directory = new Program.TemporaryDirectory();
        var paths = new AppPaths(directory.Path);
        await using var runtime = new BridgeRuntime(paths);
        var source = new DonationProfile { Name = "Original profile" };
        runtime.Settings.Profiles.Add(source);
        runtime.Settings.ActiveProfileId = source.Id;
        runtime.Settings.Actions = source.Actions;
        runtime.Settings.UserPresets = source.UserPresets;
        var tagged = Card("Same name", 10, "world").Model;
        var plain = Card("Same name", 20, "world").Model;
        source.UserPresets.AddRange([tagged, plain]);
        source.Actions.Add(tagged.CloneAsNewInstance());
        var sourceKey = TemplateTagCatalog.CardKey(source.Id, true, tagged.Id);
        var activeKey = TemplateTagCatalog.CardKey(source.Id, false, source.Actions[0].Id);
        var sourceTags = new TemplateTagCatalog().CreateForCard(sourceKey, "Избранное", "wine")
            .CreateForCard(activeKey, "Только в активных", "olive");
        await runtime.SaveUiPreferencesAsync(new UiPreferences().WithTemplateTagsFor(source.Id, sourceTags));

        var copy = await runtime.CreateProfileAsync("With tags", copyUserPresets: true, copyTemplateTags: true);
        var copyKey = TemplateTagCatalog.CardKey(copy.Id, true, copy.UserPresets[0].Id);
        var plainCopyKey = TemplateTagCatalog.CardKey(copy.Id, true, copy.UserPresets[1].Id);
        var store = new JsonUiPreferencesStore(paths);
        var saved = await store.LoadAsync();
        var cloneTags = saved.TemplateTagsFor(copy.Id);
        Check(copy.UserPresets[0].Id != tagged.Id && copy.Actions.Count == 0 && copy.UserPresets.Count == 2 &&
            cloneTags.Tags.Select(tag => (tag.Name, tag.ColorId)).SequenceEqual(sourceTags.Tags.Select(tag => (tag.Name, tag.ColorId))) &&
            !cloneTags.Tags.Select(tag => tag.Id).Intersect(sourceTags.Tags.Select(tag => tag.Id)).Any() &&
            cloneTags.ForCard(copyKey).Single() == cloneTags.Tags[0].Id && cloneTags.ForCard(plainCopyKey).Count == 0 && cloneTags.Cards.Count == 1 &&
            saved.TemplateTagsFor(source.Id).Tags.SequenceEqual(sourceTags.Tags) && saved.TemplateTagsFor(source.Id).Cards.Count == 2,
            "Profile copy moved, duplicated or assigned tags to the wrong templates.");
        await runtime.UpdateUiPreferencesAsync(current => current.WithTemplateTagsFor(copy.Id,
            current.TemplateTagsFor(copy.Id).Edit(cloneTags.Tags[0].Id, "Своя копия", "slate").Delete(cloneTags.Tags[1].Id)));
        Check(runtime.UiPreferences.TemplateTagsFor(copy.Id).Tags.Single() is { Name: "Своя копия", ColorId: "slate" } &&
            runtime.UiPreferences.TemplateTagsFor(source.Id).Tags.SequenceEqual(sourceTags.Tags) &&
            runtime.UiPreferences.TemplateTagsFor(source.Id).ForCard(activeKey).Count == 1,
            "Renaming, recoloring or deleting a copied tag changed the source profile.");

        await runtime.SwitchProfileAsync(source.Id);
        var noTags = await runtime.CreateProfileAsync("Without tags", copyUserPresets: true, copyTemplateTags: false);
        Check(noTags.UserPresets.Count == 2 && runtime.UiPreferences.TemplateTagsFor(noTags.Id).Tags.Count == 0 &&
            runtime.UiPreferences.TemplateTagsFor(noTags.Id).Cards.Count == 0,
            "Turning off tag copy also removed template copies or copied tags anyway.");
        await runtime.UpdateUiPreferencesAsync(current => current.WithTemplateTagsFor(noTags.Id,
            current.TemplateTagsFor(noTags.Id).CreateTag("Избранное", "teal")));
        Check(runtime.UiPreferences.TemplateTagsFor(noTags.Id).Tags.Single() is { ColorId: "teal" } &&
            runtime.UiPreferences.TemplateTagsFor(source.Id).Tags[0].ColorId == "wine", "Two profiles could not use the same name independently.");
        await runtime.SwitchProfileAsync(source.Id);
        var noCards = await runtime.CreateProfileAsync("Without cards", copyUserPresets: false, copyTemplateTags: true);
        var definitionsOnly = runtime.UiPreferences.TemplateTagsFor(noCards.Id);
        Check(noCards.UserPresets.Count == 0 && definitionsOnly.Tags.Count == 2 && definitionsOnly.Cards.Count == 0,
            "A copy without templates lost the tag list or got orphan assignments.");
        await runtime.DeleteProfileAsync(copy.Id);
        Check(!(await store.LoadAsync()).TemplateTagsByProfile.ContainsKey(copy.Id) &&
            runtime.UiPreferences.TemplateTagsFor(source.Id).Cards.Count == 2, "Profile deletion retained its tags or touched another profile.");

        await runtime.SwitchProfileAsync(source.Id);
        Directory.CreateDirectory(paths.SettingsFile + ".tmp");
        var failed = false;
        try { await runtime.CreateProfileAsync("Save fails", copyUserPresets: true, copyTemplateTags: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { failed = true; }
        Check(failed && runtime.Settings.ActiveProfileId == source.Id && runtime.Profiles.All(profile => profile.Name != "Save fails") &&
            (await store.LoadAsync()).TemplateTagsByProfile.Keys.ToHashSet().SetEquals([source.Id, noCards.Id, noTags.Id]),
            "A failed settings save left copied tags or a partially created profile.");
    }

    internal static int RenderAndExercise(string output)
    {
        try
        {
            Directory.CreateDirectory(output);
            var application = new AnomalyDonationBridge.App.App(startRuntime: false);
            application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
            using var errors = new StringWriter();
            using var listener = new TextWriterTraceListener(errors);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            var runtime = new BridgeRuntime(new AppPaths(Path.Combine(output, "isolated-" + Guid.NewGuid().ToString("N"))));
            var profile = new DonationProfile { Name = "Теги · проверка" };
            runtime.Settings.Profiles.Add(profile);
            runtime.Settings.ActiveProfileId = profile.Id;
            runtime.Settings.Actions = profile.Actions;
            runtime.Settings.UserPresets = profile.UserPresets;
            foreach (var (name, price, category) in new (string, int, string)[]
            {
                ("Отряд Долга", 350, "npc_mutants"), ("Дождь из объектов", 250, "world"),
                ("Напарник с именем донатчика", 150, "npc_mutants"), ("Мутант-напарник", 650, "npc_mutants")
            }) profile.Actions.Add(Card(name, price, category).Model);
            var custom = Card("Полевой комплект", 75, "inventory").Model;
            profile.UserPresets.Add(custom);
            var model = new MainViewModel(runtime) { ShowTemplateDescriptions = false };
            model.RefreshFromSettings();
            var window = new MainWindow(model, runtime)
            {
                ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Width = 1320, Height = 755,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000
            };
            window.Show();
            var wide = (FrameworkElement)window.FindName("WideShell");
            PumpSearch(model, window);
            var cards = (ItemsControl)window.FindName("ActiveActionsList");
            var first = model.ActiveActions[0];
            var strip = Find<TemplateTagStrip>(cards).First(item => ReferenceEquals(item.DataContext, first));
            var cardContent = (StackPanel)VisualTreeHelper.GetParent(strip);
            Check(cardContent.Children[0] is DockPanel && ReferenceEquals(cardContent.Children[1], strip) &&
                cardContent.Children.OfType<ContentPresenter>().All(price => cardContent.Children.IndexOf(price) > 1),
                "Grid tag chips are no longer directly under the name and above prices.");
            var addTag = Find<Button>(strip).Single(item => AutomationProperties.GetName(item) == "+ тег");
            ClickInWindow(window, addTag);
            var picker = OpenPopup(window);
            Check(Find<TextBlock>(picker.Child).Any(text => text.Text == "Добавьте теги во вкладке «Теги».") &&
                !Find<TextBox>(picker.Child).Any() && !HasDeleteControl(picker.Child), "The empty card picker should only link to tag management.");
            var link = Find<TextBlock>(picker.Child).SelectMany(text => text.Inlines.OfType<Hyperlink>()).Single();
            link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent, link));
            PumpSearch(model, window);
            Check(!picker.IsOpen && model.SelectedSectionIndex == MainViewModel.TemplateTagsSectionIndex, "The empty picker link did not open tag management.");
            CreateFromManager(window, Find<TemplateTagsView>(wide).Single(), "Заспавнить напарника");
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            var added = model.TemplateTagRows.Single().Tag;
            Check(first.TemplateTags.Count == 0 && model.TemplateTagRows.Single().Count == 0, "Creating a tag unexpectedly assigned it to a card.");
            model.SelectedSectionIndex = 0;
            PumpSearch(model, window);
            strip = Find<TemplateTagStrip>(cards).First(item => ReferenceEquals(item.DataContext, first));
            picker = OpenPickerFromMenu(window, strip);
            Check(Find<WrapPanel>(picker.Child).Single().Children.OfType<ToggleButton>().Count() == 1 &&
                !Find<TextBox>(picker.Child).Any() && !Find<CheckBox>(picker.Child).Any() && !HasDeleteControl(picker.Child),
                "The card picker should show only ready-made wrapping chips without checkboxes.");
            SetTagInPicker(picker, added.Name, true);
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            PumpSearch(model, window);
            Check(picker.IsOpen && first.TemplateTags.Single().Id == added.Id && model.TemplateTagRows.Single().Count == 1,
                "Assigning a tag did not persist the change or closed the picker.");
            SetTagInPicker(picker, added.Name, false);
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            PumpSearch(model, window);
            Check(picker.IsOpen && first.TemplateTags.Count == 0, "Unchecking a tag closed the picker or kept the tag.");
            SetTagInPicker(picker, added.Name, true);
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            PumpSearch(model, window);
            Check(picker.IsOpen && first.TemplateTags.Single().Id == added.Id, "Rechecking a tag closed the picker or failed to assign it.");
            window.CloseTemplatePopup();

            var assignedCards = model.ActiveActions.Skip(2).Select(model.TagKeyFor).ToArray();
            Await(model.UpdateTemplateTagsAsync(tags => assignedCards.Aggregate(tags,
                (catalog, key) => catalog.SetMembership(key, added.Id, true))), window.Dispatcher);
            model.ActiveBrowser.SelectedView = ActionBrowserViewModel.ViewOptions[0];
            PumpSearch(model, window);
            strip = Find<TemplateTagStrip>(cards).First(item => item.IsCompact && ReferenceEquals(item.DataContext, first));
            var activeCompactRow = CheckCompactPlacement(window, strip);
            var activeCompactHeight = activeCompactRow.ActualHeight;
            CheckPassiveTags(strip, added.Name);
            var activeQuick = Find<TemplateTagQuickFilters>(wide).Single(panel => panel.IsVisible);
            var activeFilter = activeQuick.Children.OfType<ToggleButton>().Single();
            Toggle(activeFilter, true);
            PumpSearch(model, window);
            Check(model.ActiveBrowser.VisibleActions.Cast<ActionViewModel>().Count() == 3 &&
                activeFilter.BorderBrush is SolidColorBrush { Color.A: 0 } && activeFilter.Focusable,
                "The filter panel did not filter the current list with the borderless selected state.");
            var sort = Find<Button>(wide).Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Сортировка");
            Click(sort);
            var sorting = OpenPopup(window);
            var priceOrderButtons = Find<Button>(sorting.Child).Where(button => button.Content is string title && title != "×").ToArray();
            Check(!HasDeleteControl(sorting.Child) && !Find<CheckBox>(sorting.Child).Any() &&
                priceOrderButtons.Select(button => button.Content).SequenceEqual(["По возрастанию", "По убыванию", "По тегам", "Как в списке"]),
                "The sort menu lacks tag priority, has the wrong option order or contains tag filters.");
            Check(priceOrderButtons.All(button =>
                button.Template.FindName("ButtonContent", button) is ContentPresenter { HorizontalAlignment: HorizontalAlignment.Left } label &&
                Math.Abs(label.TranslatePoint(new Point(), button).X - button.Padding.Left) <= 1 &&
                !Find<VectorIcon>(button).Any()), "The price order options did not align to the left without icons.");
            Save((FrameworkElement)sorting.Child, Path.Combine(output, "sort.png"));
            Click(priceOrderButtons.Single(button => Equals(button.Content, "По тегам")));
            Await(model.PendingBrowserViewWrite, window.Dispatcher);
            Check(!sorting.IsOpen && model.ActiveBrowser.PriceOrder == TemplatePriceOrder.TagPriority && model.ActiveBrowser.GroupByTags &&
                runtime.UiPreferences.ActiveTemplateSortByTag && runtime.UiPreferences.ActiveTemplatePriceOrder == TemplatePriceOrder.AsListed &&
                !runtime.UiPreferences.UserTemplateSortByTag,
                "The popup did not persist tag ordering independently of tag grouping and the other section.");
            Click(sort);
            sorting = OpenPopup(window);
            Click(Find<Button>(sorting.Child).Single(button => Equals(button.Content, "По возрастанию")));
            PumpSearch(model, window);
            Check(model.ActiveBrowser.BuildExportActions().Select(item => item.Triggers[0].Amount).SequenceEqual([150M, 350M, 650M]),
                "The visible tag filter did not produce exactly three price-ordered export lines.");
            Check(!sorting.IsOpen, "Picking a price order did not dismiss its menu.");
            var exportPath = Path.Combine(output, "filtered-export.txt");
            var exportPreview = "";
            model.ShowActivePresetExport = (actions, _) =>
            {
                var options = new ActivePresetExportOptions(AmountFirst: true, NumberRows: false);
                var exportDialog = new ActivePresetExportWindow(actions, options);
                exportPreview = ((TextBox)exportDialog.FindName("PreviewText")).Text;
                exportDialog.Close();
                return new(exportPath, options);
            };
            Await(model.ExportActivePresetsAsync(), window.Dispatcher);
            var txtLines = File.ReadAllLines(exportPath);
            Check(txtLines.Length == 4 && txtLines[0] == $"[{added.Name}]" && txtLines[1].StartsWith("150 RUB: ", StringComparison.Ordinal) &&
                txtLines[2].StartsWith("350 RUB: ", StringComparison.Ordinal) && txtLines[3].StartsWith("650 RUB: ", StringComparison.Ordinal) &&
                File.ReadAllText(exportPath).TrimEnd('\r', '\n') == exportPreview,
                "The TXT file did not match the preview, visible price order or numbering choice.");

            var plainExportPath = Path.Combine(output, "filtered-export-without-headings.txt");
            model.ShowActivePresetExport = (rows, saved) =>
            {
                Check(saved is { AmountFirst: true, NumberRows: false, ShowTagHeadings: true }, "Export did not remember its options or default to showing tags.");
                var exportDialog = new ActivePresetExportWindow(rows, saved);
                try
                {
                    var tagsOption = (CheckBox)exportDialog.FindName("ShowTagHeadingsOption");
                    var previewBox = (TextBox)exportDialog.FindName("PreviewText");
                    Check(Equals(tagsOption.Content, "Отображать первый тег") && tagsOption.IsChecked == true && previewBox.Text == exportPreview,
                        "First tag checkbox or tagged preview is missing.");
                    tagsOption.IsChecked = false;
                    exportPreview = previewBox.Text;
                    Check(exportPreview.Split(Environment.NewLine).SequenceEqual(txtLines.Skip(1)),
                        "Hiding the first tag changed the visible order or failed to refresh the preview.");
                    return new(plainExportPath, exportDialog.Options);
                }
                finally { exportDialog.Close(); }
            };
            Await(model.ExportActivePresetsAsync(), window.Dispatcher);
            Check(File.ReadAllLines(plainExportPath).SequenceEqual(txtLines.Skip(1)) &&
                File.ReadAllText(plainExportPath).TrimEnd('\r', '\n') == exportPreview &&
                !runtime.UiPreferences.ActiveExportShowTagHeadings && model.Notice == "Экспортировано строк: 3.",
                "The TXT file or row count ignored the unchecked tag option, or the choice was not saved.");
            Save(wide, Path.Combine(output, "active.png"));

            var view = Find<ComboBox>(wide).Single(box => box.IsVisible && AutomationProperties.GetName(box) == "Вид шаблонов");
            var exportButton = Find<Button>(wide).Single(button => button.IsVisible && Equals(button.Content, "Экспорт для стрима…"));
            var tagView = Find<Button>(wide).Single(button => button.IsVisible && AutomationProperties.GetName(button) == "Вид тегов");
            foreach (var button in new[] { sort, exportButton, tagView })
                Check(button.Background?.ToString() == view.Background?.ToString() &&
                    button.BorderBrush?.ToString() == view.BorderBrush?.ToString() && Math.Abs(button.ActualHeight - view.ActualHeight) <= 1,
                    $"Toolbar {{ {button.Background}, {button.BorderBrush}, {button.ActualHeight} }} and view selector {{ {view.Background}, {view.BorderBrush}, {view.ActualHeight} }} differ.");
            view.IsDropDownOpen = true;
            Idle(window.Dispatcher);
            var viewPopup = (Popup)view.Template.FindName("PART_Popup", view);
            var description = Find<CheckBox>(viewPopup.Child).Single();
            Check(Equals(description.Content, "Описание") && description.IsVisible && description.IsChecked == false,
                "The view menu is missing its description option or it defaults to on.");
            description.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            Await(model.PendingBrowserViewWrite, window.Dispatcher);
            Check(model.ShowTemplateDescriptions && runtime.UiPreferences.ShowTemplateDescriptions,
                "The description checkbox did not update the global card preference.");
            view.IsDropDownOpen = false;

            Click(tagView);
            var tagOptions = OpenPopup(window);
            var tagChecks = Find<CheckBox>(tagOptions.Child).ToArray();
            Check(tagChecks.Select(option => option.Content).SequenceEqual(
                ["Группировать карточки по тегам", "Показать теги в карточках", "Показать панель тегов"]) &&
                tagChecks.All(option => option.IsChecked == true), "Tag view is missing one of its three settings.");
            var quickPanel = Find<TemplateTagQuickFilters>(wide).Single(panel => panel.IsVisible);
            Toggle(tagChecks[2], false);
            Await(model.PendingBrowserViewWrite, window.Dispatcher);
            Check(!quickPanel.IsVisible && !runtime.UiPreferences.ShowTemplateTagPanel && strip.IsVisible &&
                model.ActiveBrowser.TagFilterCount == 1, "Hiding the filter bar changed tags on cards or cleared the filter.");
            Toggle(tagChecks[2], true);
            Toggle(tagChecks[1], false);
            Await(model.PendingBrowserViewWrite, window.Dispatcher);
            Idle(window.Dispatcher);
            Check(!model.ShowTemplateTags && !runtime.UiPreferences.ShowTemplateTags &&
                strip.Visibility == Visibility.Collapsed && model.ActiveBrowser.TagFilterCount == 1 &&
                Math.Abs(activeCompactRow.ActualHeight - activeCompactHeight) <= 1,
                "Hiding tags left them on cards or silently cleared the active filter.");
            Toggle(tagChecks[0], false);
            PumpSearch(model, window);
            Check(tagOptions.IsOpen && !model.ActiveBrowser.GroupByTags &&
                model.ActiveBrowser.BuildExportRows().All(row => row.TagHeading is null), "Hiding tag grouping left its TXT headings or closed the options.");
            Toggle(tagChecks[0], true);
            window.CloseTemplatePopup();

            model.SelectedSectionIndex = MainViewModel.TemplateTagsSectionIndex;
            PumpSearch(model, window);
            var tags = Find<TemplateTagsView>(wide).Single(view => view.IsVisible);
            var tabs = (TabControl)window.FindName("MainSections");
            var tagsTab = (TabItem)window.FindName("TagsNavigationTab");
            var safeZoneTab = (TabItem)window.FindName("SafeZoneNavigationTab");
            var settingsTab = (TabItem)window.FindName("SettingsNavigationTab");
            Check(tabs.Items.OfType<TabItem>().All(tab => tab.ToolTip is null),
                "A navigation tooltip is still on the TabItem that owns the template cards.");
            CheckSidebarOrder(tagsTab, safeZoneTab, settingsTab, tabs);
            model.SelectedSectionIndex = MainViewModel.SafeZoneSectionIndex;
            PumpSearch(model, window);
            var safeZone = Find<SafeZoneView>(wide).Single(view => view.IsVisible);
            safeZone.Editor.Enabled = true;
            Click((Button)safeZone.FindName("SaveButton"));
            Await(safeZone.PendingApply, window.Dispatcher);
            Check(runtime.Settings.SafeZone.Enabled && ((TextBlock)safeZone.FindName("SaveStatus")).Text == "Настройки сохранены.",
                "Saving the new Safe Zone page did not apply its settings.");
            Click(Find<Button>(safeZone).Single(button => Equals(button.Content, "Закрыть")));
            PumpSearch(model, window);
            Check(model.SelectedSectionIndex == MainViewModel.TemplateTagsSectionIndex, "Closing Safe Zone did not return to the previous section.");
            Check(HasDeleteControl(tags) && Find<Button>(tags).Any(button => Equals(button.Content, "Имя и цвет")),
                "The tag manager did not expose color/name editing and global deletion.");
            Save(wide, Path.Combine(output, "manage.png"));
            Await(model.UpdateTemplateTagsAsync(catalog => catalog.Edit(added.Id, "Напарники", "lilac")), window.Dispatcher);
            Check(model.ActiveBrowser.SelectedTagFilters.Single() is { Name: "Напарники", ColorId: "lilac" },
                "Editing a tag did not update active filters.");
            Await(model.UpdateTemplateTagsAsync(catalog => catalog.Delete(added.Id)), window.Dispatcher);
            Check(model.ActiveActions.All(card => card.TemplateTags.Count == 0) && !model.ActiveBrowser.HasTagFilters &&
                model.TemplateTagRows.Count == 0 && !model.ShowTemplateTags, "Global deletion left a stale tag or reset visibility.");

            model.ShowTemplateTags = true;
            model.SelectedSectionIndex = 1;
            model.UserPresetBrowser.SelectedView = ActionBrowserViewModel.ViewOptions[0];
            var customCard = model.UserPresets.Single();
            var customKey = model.TagKeyFor(customCard);
            Await(model.UpdateTemplateTagsAsync(catalog => catalog.CreateForCard(customKey, "Аптечки", "pine")
                .CreateForCard(customKey, "Броня", "slate").CreateForCard(customKey, "Вода", "teal")
                .CreateForCard(customKey, "Гранаты", "wine")), window.Dispatcher);
            PumpSearch(model, window);
            var userCards = (ItemsControl)window.FindName("UserPresetsList");
            var customStrip = Find<TemplateTagStrip>(userCards).Single(item => item.IsCompact && ReferenceEquals(item.DataContext, customCard));
            _ = CheckCompactPlacement(window, customStrip);
            var quick = Find<TemplateTagQuickFilters>(wide).Single(panel => panel.IsVisible);
            var filterButton = quick.Children.OfType<ToggleButton>().Single(button => AutomationProperties.GetName(button) == "Аптечки");
            Check(filterButton.IsChecked == false && filterButton.IsVisible, "A quick filter was missing or preselected in the wide window.");
            Toggle(filterButton, true);
            Check(model.UserPresetBrowser.HasTagFilter(((TemplateTag)filterButton.DataContext).Id), "The quick filter did not target the current section.");
            Toggle(filterButton, false);
            PumpSearch(model, window);
            Check(Find<Button>(customStrip).Count(button => button.IsVisible) == 1 &&
                Find<Button>(customStrip).Single(button => button.DataContext is TemplateTagChip { IsAdd: true }).DataContext is TemplateTagChip { HiddenCount: 1 },
                "Compact tags expanded the row instead of putting the fourth tag into the picker.");
            CheckPassiveTags(customStrip, "Аптечки");
            Toggle(filterButton, true);
            PumpSearch(model, window);
            customStrip = Find<TemplateTagStrip>(userCards).Single(item => item.IsCompact && ReferenceEquals(item.DataContext, customCard));
            var userPicker = OpenPickerFromMenu(window, customStrip);
            SetTagInPicker(userPicker, "Аптечки", false);
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            PumpSearch(model, window);
            Check(userPicker.IsOpen && model.UserPresetBrowser.VisibleActions.IsEmpty,
                "The card picker closed when removing a tag hid its anchor card.");
            SetTagInPicker(userPicker, "Аптечки", true);
            Await(model.PendingTemplateTagWrites, window.Dispatcher);
            PumpSearch(model, window);
            Check(userPicker.IsOpen && model.UserPresetBrowser.VisibleActions.Cast<ActionViewModel>().Count() == 1,
                "The user could not restore a tag while its card was filtered out.");
            Click(Find<Button>(userPicker.Child).Single(button => AutomationProperties.GetName(button) == "Закрыть"));
            Check(!userPicker.IsOpen, "The picker could no longer be dismissed explicitly.");
            Save(wide, Path.Combine(output, "user-compact.png"));

            model.UserPresetBrowser.SetTagFilter([]);
            model.SelectedSectionIndex = MainViewModel.TemplateTagsSectionIndex;
            PumpSearch(model, window);
            var tagSettings = Find<TemplateTagsView>(wide).Single(view => view.IsVisible);
            var moveFirst = model.TemplateTagRows.Last().Tag;
            var firstTarget = model.TemplateTagRows[0].Tag;
            Check(Find<Border>(tagSettings).Count(border => AutomationProperties.GetName(border) == "Изменить приоритет тега" && border.Cursor == Cursors.SizeAll) == 4,
                "A priority drag handle did not render for every tag.");
            Await(tagSettings.MoveTagAsync(moveFirst.Id, firstTarget.Id, after: false), window.Dispatcher);
            Check(runtime.UiPreferences.TemplateTagsFor(profile.Id).Tags[0] == moveFirst && model.TemplateTagRows[0].Tag == moveFirst &&
                customCard.CompactTemplateTagChips[0].Tag == moveFirst,
                "Reordering tags did not update stored priority and compact dots together.");
            CheckProfileDialog(window.Dispatcher);
            CheckQuickFilterOverflow(window.Dispatcher);

            model.SelectedSectionIndex = 0;
            var pair = model.ActiveActions.Take(2).ToArray();
            pair[1].Triggers[0].Model.Amount = pair[0].Triggers[0].Model.Amount;
            pair[1].Triggers[0].Refresh();
            var firstMemberKey = model.TagKeyFor(pair[0]);
            var secondMemberKey = model.TagKeyFor(pair[1]);
            var groupTags = model.TemplateTagRows.Select(row => row.Tag).ToArray();
            Await(model.UpdateTemplateTagsAsync(catalog => groupTags.Select((tag, index) => (tag, index)).Aggregate(catalog,
                (updated, entry) => updated.SetMembership(entry.index % 2 == 0 ? firstMemberKey : secondMemberKey, entry.tag.Id, true))), window.Dispatcher);
            PumpSearch(model, window);
            var groupStrip = Find<TemplateTagStrip>(cards).Single(item => item.DataContext is ActivePriceGroupViewModel && item.IsVisible);
            var group = (ActivePriceGroupViewModel)groupStrip.DataContext;
            Check(group.Actions.SequenceEqual(pair) && group.TemplateTags.SequenceEqual(groupTags), "The group header did not inherit every child tag.");
            ClickInWindow(window, Find<Button>(groupStrip).Single(button => button.DataContext is TemplateTagChip { HiddenCount: 1 }));
            var groupTagList = OpenPopup(window);
            var hiddenTag = groupTags[^1];
            Check(Find<TextBlock>(groupTagList.Child).Any(label => label.Text == hiddenTag.Name) && !model.ActiveBrowser.HasTagFilters &&
                Find<Button>(groupTagList.Child).All(button => AutomationProperties.GetName(button) == "Закрыть"),
                "The group overflow list still offered tag filters or hid assigned tag names.");
            window.CloseTemplatePopup();
            var groupFilterPanel = Find<TemplateTagQuickFilters>(wide).Single(panel => panel.IsVisible);
            Toggle(groupFilterPanel.Children.OfType<ToggleButton>().Single(button => Equals(button.DataContext, hiddenTag)), true);
            PumpSearch(model, window);
            Check(model.ActiveBrowser.HasTagFilter(hiddenTag.Id) && model.ActiveBrowser.VisibleEntries.Single(entry => entry.IsGroup).Group == group &&
                group.RenderedActions.SequenceEqual(pair) && model.ActiveBrowser.BuildExportRows().First().TagHeading == hiddenTag.Name,
                "The panel did not filter the entire group and move it under the selected tag.");
            var compactGap = TagHeadingGap(cards);
            model.ActiveBrowser.SelectedView = ActionBrowserViewModel.ViewOptions[1];
            PumpSearch(model, window);
            Check(Math.Abs(TagHeadingGap(cards) - compactGap) <= 1,
                "The grid has more space under its tag heading than the compact list.");
            model.SelectedSectionIndex = MainViewModel.TemplateTagsSectionIndex;
            PumpSearch(model, window);

            window.Width = 680;
            Idle(window.Dispatcher);
            var compact = (CompactMainView)window.FindName("CompactShell");
            Check(compact.IsVisible && Find<TemplateTagsView>(compact).Any(tagsView => tagsView.IsVisible),
                "The compact window lost the tag manager.");
            CheckSidebarOrder((FrameworkElement)compact.FindName("TagsNavigationTab"), (FrameworkElement)compact.FindName("SafeZoneNavigationTab"),
                (FrameworkElement)compact.FindName("SettingsNavigationTab"), compact);
            model.SelectedSectionIndex = MainViewModel.SafeZoneSectionIndex;
            PumpSearch(model, window);
            Check(Find<SafeZoneView>(compact).Single(view => view.IsVisible).Editor.Enabled, "The compact window lost the Safe Zone page or its saved state.");
            model.SelectedSectionIndex = 1;
            PumpSearch(model, window);
            Check(Find<Button>(compact).Any(button => button.IsVisible && AutomationProperties.GetName(button) == "Сортировка"),
                "Compact user templates do not offer tag sorting.");
            var compactStrip = Find<TemplateTagStrip>(compact).Single(item => item.IsVisible && ReferenceEquals(item.DataContext, customCard));
            var compactPicker = OpenPickerFromMenu(window, compactStrip);
            Check(compactPicker.IsOpen && Find<TextBlock>(compactPicker.Child).Any(text => text.Text == "В этом профиле"),
                "The compact right-click menu did not open the profile-local tag picker.");
            window.CloseTemplatePopup();
            Save(compact, Path.Combine(output, "compact.png"));

            model.SelectedSectionIndex = MainViewModel.TemplateTagsSectionIndex;
            PumpSearch(model, window);
            var openedManager = Find<TemplateTagsView>(compact).Single(view => view.IsVisible);
            var managerList = (ItemsControl)openedManager.FindName("TagCatalog");
            var originalRows = managerList.Items.Cast<TemplateTagUsage>().ToArray();
            Check(originalRows.Length == 4 && originalRows.All(row => row.Count == 2),
                "The original tag manager did not count one active and one user card per tag.");
            var copied = runtime.CreateProfileAsync("Копия для проверки", copyUserPresets: true, copyTemplateTags: true);
            Await(copied, window.Dispatcher);
            model.RefreshFromSettings();
            PumpSearch(model, window);
            var copiedRows = managerList.Items.Cast<TemplateTagUsage>().ToArray();
            Check(copiedRows.Select(row => row.Tag.Name).SequenceEqual(originalRows.Select(row => row.Tag.Name)) &&
                copiedRows.All(row => row.Count == 1) && model.ActiveActions.Count == 0 && !model.ActiveBrowser.HasTagFilters &&
                model.UserPresets.Single().TemplateTags.Count == 4,
                "The open manager did not switch to this profile's tags, counts or reset the old filter.");
            var clonedTag = copiedRows[0].Tag;
            Await(model.UpdateTemplateTagsAsync(tags => tags.Edit(clonedTag.Id, "Личный тег копии", "wine")), window.Dispatcher);
            Check(managerList.Items.Cast<TemplateTagUsage>().First().Tag.Name == "Личный тег копии" &&
                model.UserPresetBrowser.KnownTags.Any(tag => tag.Name == "Личный тег копии"),
                "Editing a copied tag did not update only the open profile's manager and filters.");
            Await(runtime.SwitchProfileAsync(profile.Id), window.Dispatcher);
            model.RefreshFromSettings();
            PumpSearch(model, window);
            Check(ReferenceEquals(Find<TemplateTagsView>(compact).Single(view => view.IsVisible), openedManager) &&
                managerList.Items.Cast<TemplateTagUsage>().SequenceEqual(originalRows) && model.ActiveBrowser.KnownTags.SequenceEqual(originalRows.Select(row => row.Tag)),
                "Switching back did not restore the original tag manager and filter list in place.");
            Check(string.IsNullOrWhiteSpace(errors.ToString()), "WPF binding errors: " + errors);
            window.Close();
            runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Console.WriteLine("PASS WPF tag controls, independent profile copy and manager switching, persistent picker, exact export and compact layouts.");
            return 0;
        }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    private static ActionViewModel Card(string name, decimal amount, string category, params TemplateTag[] tags)
    {
        var model = new ActionDefinition
        {
            Id = ActionDefinition.NewInstanceId(), HandlerId = "qa_template_tag", CategoryId = category,
            DisplayName = name, Triggers = [new TriggerRule { Amount = amount, Currency = "RUB" }]
        };
        var card = new ActionViewModel(model);
        card.SetTemplateTags(tags);
        return card;
    }

    private static Popup OpenPopup(MainWindow window)
    {
        Idle(window.Dispatcher);
        return typeof(MainWindow).GetField("_templatePopup", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window) as Popup
            ?? throw new InvalidOperationException("The template popup did not open.");
    }

    private static void PumpSearch(MainViewModel model, Window window)
    {
        TemplateSearchUiChecks.WaitForSearch(model, window.Dispatcher);
        window.UpdateLayout();
        Idle(window.Dispatcher);
    }

    private static void Await(Task task, Dispatcher dispatcher)
    {
        var timeout = Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(8))
        {
            Idle(dispatcher);
            Thread.Sleep(2);
        }
        Check(task.IsCompleted, "Tag preference write timed out.");
        task.GetAwaiter().GetResult();
        Idle(dispatcher);
    }

    private static void Idle(Dispatcher dispatcher) => dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));

    private static void CreateFromManager(Window owner, TemplateTagsView manager, string name)
    {
        Exception? error = null;
        owner.Dispatcher.InvokeAsync(() =>
        {
            var editor = Application.Current.Windows.OfType<TemplateTagEditWindow>().SingleOrDefault();
            if (editor is null) { error = new InvalidOperationException("Tag editor did not open."); return; }
            try
            {
                editor.Opacity = 0;
                editor.UpdateLayout();
                Check(Find<UniformGrid>(editor).Any(grid => grid.Children.Count == 12), "Tag creation lost the color palette.");
                Find<TextBox>(editor).Single().Text = name;
                Click(Find<Button>(editor).Single(button => Equals(button.Content, "Создать")));
                Check(!editor.IsVisible, "Accepting the tag did not close the editor.");
            }
            catch (Exception exception) { error = exception; if (editor.IsVisible) editor.Close(); }
        }, DispatcherPriority.Background);
        Click(Find<Button>(manager).Single(button => Equals(button.Content, "Создать тег")));
        Idle(owner.Dispatcher);
        if (error is not null) throw error;
    }

    private static Popup OpenPickerFromMenu(MainWindow window, FrameworkElement card)
    {
        var menu = window.GetTemplateContextMenu(card, out var anchor) ?? throw new InvalidOperationException("Missing template context menu.");
        if (window.IsCompactLayout)
            ((CompactMainView)window.FindName("CompactShell")).OpenTemplateMenu(anchor!, menu, atPointer: false);
        else Click((Button)anchor!);
        Idle(window.Dispatcher);
        Check(menu.IsOpen, "Template context menu did not open.");
        var item = menu.Items.OfType<MenuItem>().Single(entry => Equals(entry.Header, "Теги"));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        var picker = OpenPopup(window);
        Check(!menu.IsOpen && picker.IsOpen, "Tag action did not replace the menu with the card picker.");
        return picker;
    }

    private static void CheckPassiveTags(TemplateTagStrip strip, string name) =>
        Check(Find<FrameworkElement>(strip).Any(label => label.IsVisible &&
                (AutomationProperties.GetName(label) == name || label is TextBlock text && text.Text == name)) &&
            !Find<ButtonBase>(strip).Any(button => button.IsVisible && button.DataContext is TemplateTagChip { Tag: not null }),
            "An assigned tag is missing or still acts as a filter button.");

    private static void CheckSidebarOrder(FrameworkElement tags, FrameworkElement safeZone, FrameworkElement settings, FrameworkElement ancestor) =>
        Check(tags.TranslatePoint(new Point(), ancestor).Y < safeZone.TranslatePoint(new Point(), ancestor).Y &&
            safeZone.TranslatePoint(new Point(), ancestor).Y < settings.TranslatePoint(new Point(), ancestor).Y,
            "Safe Zone did not appear between Tags and Settings.");

    private static double TagHeadingGap(ItemsControl cards)
    {
        var index = Array.FindIndex(cards.Items.Cast<object>().ToArray(), item => item is ActiveActionListEntryViewModel { IsTagGroup: true });
        Check(index >= 0, "No tag heading rendered to measure spacing.");
        var heading = (FrameworkElement)cards.ItemContainerGenerator.ContainerFromIndex(index);
        var first = (FrameworkElement)cards.ItemContainerGenerator.ContainerFromIndex(index + 1);
        return first.TranslatePoint(new Point(), cards).Y - heading.TranslatePoint(new Point(0, heading.ActualHeight), cards).Y;
    }

    private static void ClickInWindow(Window window, Button button)
    {
        var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
        var target = window.InputHitTest(center);
        var hit = target as DependencyObject;
        while (hit is Visual && !ReferenceEquals(hit, button)) hit = VisualTreeHelper.GetParent(hit);
        Check(ReferenceEquals(hit, button) && button.ToolTip is null,
            $"Tag button '{AutomationProperties.GetName(button)}' at {center} ({button.RenderSize}, enabled {button.IsEnabled}) hit {target}, tooltip {button.ToolTip}.");
        Click(button);
    }

    private static Grid CheckCompactPlacement(Window window, TemplateTagStrip strip)
    {
        var row = (Grid)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(strip));
        var toolbar = row.Children.OfType<CardToolbarPanel>().Single();
        var dotEnd = strip.TranslatePoint(new Point(strip.ActualWidth, strip.ActualHeight / 2), window);
        var actionsStart = toolbar.TranslatePoint(new Point(0, toolbar.ActualHeight / 2), window);
        Check(row.RowDefinitions.Count <= 1 && dotEnd.X <= actionsStart.X && Math.Abs(dotEnd.Y - actionsStart.Y) <= 2,
            "The compact row put tags below or among its action buttons.");
        return row;
    }

    private static void SetTagInPicker(Popup picker, string name, bool enabled)
    {
        var mark = Find<ToggleButton>(picker.Child).Single(chip => AutomationProperties.GetName(chip) == name);
        Check(mark.IsEnabled && mark.IsChecked != enabled, "The tag picker did not refresh its checked state.");
        Toggle(mark, enabled);
    }

    private static void Toggle(ToggleButton button, bool value)
    {
        button.SetCurrentValue(ToggleButton.IsCheckedProperty, value);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void CheckQuickFilterOverflow(Dispatcher dispatcher)
    {
        var known = Enumerable.Range(1, 36).Select(index => new TemplateTag($"tag{index}", $"Длинная подпись тега {index:00}", "pine")).ToArray();
        var browser = new ActionBrowserViewModel([], supportsTags: true);
        browser.SetKnownTags(known);
        var panel = new TemplateTagQuickFilters { DataContext = browser };
        var scroll = new ScrollViewer
        {
            Content = panel, MaxHeight = TemplateTagQuickFilters.ExpandedViewportHeight,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var window = new Window
        {
            Content = scroll, Width = 480, Height = 510, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false, ShowActivated = false, Opacity = 0, Left = -32000, Top = -32000
        };
        window.Show();
        Idle(dispatcher);
        var chips = panel.Children.OfType<ToggleButton>().ToArray();
        var more = panel.Children.OfType<Button>().Single();
        Check(chips.Select(button => button.DataContext).SequenceEqual(known) && chips.Any(button => !button.IsVisible) && more.IsVisible &&
            panel.Children.Cast<UIElement>().Where(child => child.IsVisible).Select(child => child.TranslatePoint(new Point(), panel).Y).Distinct().Count() == 1,
            "The quick filter did not retain priority and limit overflow to one line including More.");
        Click(more);
        Idle(dispatcher);
        Check(chips.All(button => button.IsVisible) && Equals(more.Content, "Свернуть теги") && scroll.ScrollableHeight > 0 &&
            Math.Abs(scroll.ActualHeight - TemplateTagQuickFilters.ExpandedViewportHeight) <= 1,
            "The expanded tag panel did not limit its viewport to five lines.");
        scroll.ScrollToBottom();
        Idle(dispatcher);
        var lastBottom = chips[^1].TranslatePoint(new Point(0, chips[^1].ActualHeight), scroll).Y;
        Check(scroll.VerticalOffset > 0 && lastBottom > 0 && lastBottom <= scroll.ActualHeight + 1, "The final tag cannot be reached by scrolling.");
        Toggle(chips[^1], true);
        scroll.ScrollToTop();
        Idle(dispatcher);
        Click(more);
        Idle(dispatcher);
        Check(!chips[^1].IsVisible && browser.HasTagFilter(known[^1].Id), "Collapsing the filter removed a tag choice.");
        browser.SetTagFilter([]);
        Check(chips[^1].IsChecked == false, "Removing a filter elsewhere did not update its quick button.");
        browser.SetKnownTags(known.Take(6).ToArray());
        Idle(dispatcher);
        Click(more);
        Idle(dispatcher);
        Check(scroll.ActualHeight < TemplateTagQuickFilters.ExpandedViewportHeight && scroll.ScrollableHeight == 0,
            "A shorter expanded list reserved empty rows or unnecessary scrolling.");
        window.Close();
    }

    private static void CheckProfileDialog(Dispatcher dispatcher)
    {
        var dialog = new PresetNameWindow("Название нового профиля", "Копия", true, true, true)
        {
            ShowActivated = false, Opacity = 0, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000, Top = -32000
        };
        dialog.Show();
        Idle(dispatcher);
        var user = (CheckBox)dialog.FindName("CopyUserPresetsBox");
        var tags = (CheckBox)dialog.FindName("CopyTemplateTagsBox");
        Check(tags.IsVisible && tags.IsEnabled && dialog.CopyTemplateTags, "The transfer option was missing or unchecked by default.");
        tags.IsChecked = false;
        Check(!dialog.CopyTemplateTags && dialog.CopyUserPresets, "Tag copy was not independently optional.");
        tags.IsChecked = true;
        user.IsChecked = false;
        Idle(dispatcher);
        Check(tags.IsEnabled && dialog.CopyTemplateTags && !dialog.CopyUserPresets, "The profile cannot copy its tag list independently of cards.");
        dialog.Close();
        var rename = new PresetNameWindow("Переименование", "Копия");
        Check(((CheckBox)rename.FindName("CopyTemplateTagsBox")).Visibility == Visibility.Collapsed && !rename.CopyTemplateTags,
            "The transfer option leaked into the rename dialog.");
        rename.Close();
    }

    private static bool HasDeleteControl(DependencyObject root) => Find<Button>(root)
        .Any(button => AutomationProperties.GetName(button).Contains("Удалить тег", StringComparison.Ordinal));

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T item) yield return item;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var element in Find<T>(VisualTreeHelper.GetChild(root, index))) yield return element;
    }

    private static void Save(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),
            (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Check(bool value, string error)
    {
        if (!value) throw new InvalidOperationException(error);
    }
}
