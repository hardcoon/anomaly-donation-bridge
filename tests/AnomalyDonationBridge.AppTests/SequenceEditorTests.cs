using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;
using AnomalyDonationBridge.App;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.AppTests;

internal static class SequenceEditorTests
{
    private static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
    public static async Task RunAsync()
    {
        using var temporary = new Program.TemporaryDirectory();
        var paths = new AppPaths(temporary.Path);
        await using var runtime = new BridgeRuntime(paths);
        ActionDefinition Make(string id, decimal amount) => new()
        { Id = id, HandlerId = "change_money", DisplayName = id, IsActive = true,
            Triggers = [new() { Amount = amount, Currency = "RUB" }] };
        var a = Make("a", 31); var other = Make("other", 99); var b = Make("b", 31);
        var profile = new DonationProfile { Name = "Test", Actions = [a, other, b],
            ActivePresetHotkeys = [new() { PresetNumber = 1, Hotkey = "F6" }] };
        runtime.Settings.Profiles.Add(profile); runtime.Settings.ActiveProfileId = profile.Id;
        runtime.Settings.Actions = profile.Actions; runtime.Settings.ActivePresetHotkeys = profile.ActivePresetHotkeys;
        var key = ActionPriceOrdering.GroupKey(a)!;
        await runtime.SetGroupStrictSequenceAsync(key, true);
        await runtime.SetGroupDelayAsync(key, 7);
        Check(a.GroupDelaySeconds == 7 && b.GroupDelaySeconds == 7 && other.GroupDelaySeconds is null,
            "Group pause changed an unrelated action or missed a member.");
        await runtime.ReorderActiveGroupAsync(key, "b", "a", false);
        Check(runtime.Settings.Actions.Select(action => action.Id).SequenceEqual(["b", "other", "a"]), "Group reorder changed other slots.");
        Check(runtime.Settings.ActivePresetHotkeys.Single().PresetNumber == 3, "Reorder redirected the hotkey to another action.");
        var loaded = await new JsonSettingsStore(paths).LoadAsync();
        Check(loaded.Actions.Select(action => action.Id).SequenceEqual(["b", "other", "a"]) &&
            loaded.Actions.Where(action => action.Id is "a" or "b").All(action => action.StrictSequence && action.GroupDelaySeconds == 7), "Order, pause or strict mode did not survive settings reload.");
        var browser = new ActionBrowserViewModel(new ObservableCollection<ActionViewModel>(loaded.Actions.Select(action => new ActionViewModel(action))), true);
        var group = browser.VisibleEntries.Single(entry => entry.IsGroup).Group!;
        Check(group.StrictSequence && group.GroupDelaySeconds == 7 && group.Actions.Select(action => action.SequenceOrdinal).SequenceEqual([1, 2]), "Step numbers, pause or group mode are missing.");
        foreach (var invalid in new[] { -1, 86_401 })
        {
            try { await runtime.SetGroupDelayAsync(key, invalid); throw new Exception("Invalid group pause was accepted."); }
            catch (ArgumentOutOfRangeException) { }
        }
        try { await runtime.ReorderActiveGroupAsync(key, "b", "other", true); throw new Exception("Cross-group move was accepted."); }
        catch (InvalidOperationException) { }
        Check(runtime.Settings.Actions.Select(action => action.Id).SequenceEqual(["b", "other", "a"]), "Rejected drop changed the saved order.");
        var uiCheck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await PriceMoveAndExportAsync();
                    uiCheck.SetResult();
                }
                catch (Exception error) { uiCheck.SetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await uiCheck.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task PriceMoveAndExportAsync()
    {
        using var temporary = new Program.TemporaryDirectory();
        var paths = new AppPaths(temporary.Path);
        await using var runtime = new BridgeRuntime(paths);
        ActionDefinition Make(string id, decimal amount) => new()
        {
            Id = id, HandlerId = "change_money", DisplayName = id, IsActive = true,
            Triggers = [new() { Amount = amount, Currency = "RUB" }]
        };
        var source = Make("teleport", 10);
        source.StrictSequence = true;
        source.GroupDelaySeconds = 9;
        source.Triggers.Add(new TriggerRule { Enabled = false, Amount = 2, Currency = "EUR" });
        var other = Make("other", 250);
        var target = Make("mutants", 100);
        target.GroupDelaySeconds = 0;
        target.Triggers.Add(new TriggerRule { Amount = 2.25m, Currency = "USD", Comparator = TriggerComparator.GreaterOrEqual });
        var last = target.Clone();
        last.Id = "radiation";
        last.DisplayName = last.Id;
        var profile = new DonationProfile
        {
            Name = "Тест переноса", Actions = [source, other, target, last],
            ActivePresetHotkeys = [new() { PresetNumber = 1, Hotkey = "F6" }, new() { PresetNumber = 3, Hotkey = "F7" }]
        };
        runtime.Settings.Profiles.Add(profile);
        runtime.Settings.ActiveProfileId = profile.Id;
        runtime.Settings.Actions = profile.Actions;
        runtime.Settings.ActivePresetHotkeys = profile.ActivePresetHotkeys;
        var model = new MainViewModel(runtime);
        model.RefreshFromSettings();
        var sourceKey = ActionPriceOrdering.GroupKey(source);
        var targetKey = ActionPriceOrdering.GroupKey(target)!;

        await model.MoveActivePriceAsync(profile.Id, source.Id, sourceKey, target.Id, targetKey, source.DisplayName, "100 RUB");
        Check(model.ShowActivePriceMoveUndo && model.ActiveBrowser.VisibleEntries.Single(entry => entry.IsGroup).Group is
            { IsExpanded: true, Actions.Count: 3 }, "A persisted drop did not open the destination group or expose undo. " + model.Notice);
        var moved = runtime.Settings.Actions[^1];
        Check(moved.Id == source.Id && ActionPriceOrdering.GroupKey(moved) == targetKey &&
            moved.GroupDelaySeconds == 0 && !moved.StrictSequence &&
            moved.Triggers.Any(rule => rule.Id == source.Triggers[1].Id && !rule.Enabled) &&
            moved.Triggers.Where(rule => rule.Enabled).All(rule => target.Triggers.All(original => original.Id != rule.Id)),
            "Drop did not copy the complete enabled price set and group timing, or discarded disabled rules.");
        Check(runtime.Settings.ActivePresetHotkeys.Select(key => key.PresetNumber).SequenceEqual([4, 2]),
            "The move redirected a hotkey away from its original active instance.");
        var loaded = await new JsonSettingsStore(paths).LoadAsync();
        Check(loaded.Actions.Select(action => action.Id).SequenceEqual([other.Id, target.Id, last.Id, source.Id]) &&
            ActionPriceOrdering.GroupKey(loaded.Actions[^1]) == targetKey, "Drop order or prices did not survive reload.");

        var exportPath = Path.Combine(temporary.Path, "preview.txt");
        var previewRowCount = 0;
        ActivePresetExportOptions? initialOptions = null;
        var chosenOptions = new ActivePresetExportOptions(AmountFirst: true, NumberRows: false, ShowTagHeadings: false);
        model.ShowActivePresetExport = (rows, options) =>
        {
            previewRowCount = rows.Count;
            initialOptions = options;
            return new ActivePresetExportSelection(exportPath, chosenOptions);
        };
        await model.ExportActivePresetsAsync();
        Check(initialOptions is { AmountFirst: false, NumberRows: true, ShowTagHeadings: true } && previewRowCount == 2,
            "Default format or expanded-group export changed.");
        var exported = File.ReadAllLines(exportPath);
        Check(File.ReadAllBytes(exportPath).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }) &&
            exported.SequenceEqual(["250 RUB: " + other.DisplayName, "100 RUB, от 2.25 USD: Шаблонов: 3"]),
            "Export lost the single group row, selected amount-first format, BOM or numbering choice.");
        model.ActiveBrowser.VisibleEntries.Single(entry => entry.IsGroup).Group!.IsExpanded = false;
        Check(model.ActiveBrowser.BuildExportActions().Select(action => action.DisplayName).SequenceEqual([other.DisplayName, "Шаблонов: 3"]),
            "Collapsing the price group changed the exported group name.");
        model.ShowTemplateDescriptions = !model.ShowTemplateDescriptions;
        await runtime.UpdateUiPreferencesAsync(current => current);
        Check(await new JsonUiPreferencesStore(paths).LoadAsync() is
            { ActiveExportAmountFirst: true, ActiveExportNumberRows: false, ActiveExportShowTagHeadings: false },
            "Saving browser preferences reset the export format, numbering or tag headings.");

        // Exercise the saved undo independently of WPF input and preserve a later rename.
        var undo = await runtime.MoveActivePriceAsync(profile.Id, moved.Id, targetKey, other.Id, ActionPriceOrdering.GroupKey(other)!);
        runtime.Settings.Actions.Single(action => action.Id == moved.Id).DisplayName = "новое имя";
        Check(await runtime.UndoActivePriceMoveAsync(undo) &&
            runtime.Settings.Actions[^1] is { DisplayName: "новое имя" } restored &&
            ActionPriceOrdering.GroupKey(restored) == targetKey &&
            runtime.Settings.ActivePresetHotkeys.Select(key => key.PresetNumber).SequenceEqual([4, 2]),
            "Undo failed to restore the original group position or overwrote a later independent edit.");

        Directory.CreateDirectory(paths.SettingsFile + ".tmp");
        var before = runtime.Settings.Actions.ToArray();
        try
        {
            await runtime.MoveActivePriceAsync(profile.Id, moved.Id, targetKey, other.Id, ActionPriceOrdering.GroupKey(other)!);
            throw new InvalidOperationException("A failed write was accepted.");
        }
        catch (UnauthorizedAccessException) { }
        Check(runtime.Settings.Actions.SequenceEqual(before) &&
            runtime.Settings.ActivePresetHotkeys.Select(key => key.PresetNumber).SequenceEqual([4, 2]),
            "A failed move left new prices, order or retargeted hotkeys in memory.");
    }
}
