using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

public sealed partial class BridgeRuntime
{
    private readonly SemaphoreSlim _sequenceEditGate = new(1, 1);

    public async Task ReorderActiveGroupAsync(string key, string sourceId, string targetId, bool after)
    {
        await _sequenceEditGate.WaitAsync();
        try
        {
            var reordered = ActionPriceOrdering.MoveWithinGroup(Settings.Actions, key, sourceId, targetId, after);
            await CommitActiveOrderAsync(reordered, () => SaveSettingsAsync());
        }
        finally { _sequenceEditGate.Release(); }
    }

    private async Task CommitActiveOrderAsync(List<ActionDefinition> reordered, Func<Task> save)
    {
        var profile = Settings.Profiles.Find(item => item.Id == Settings.ActiveProfileId);
        var previous = Settings.Actions;
        var hotkeys = Settings.ActivePresetHotkeys.Select(binding => (Binding: binding, Number: binding.PresetNumber)).ToArray();
        // A hotkey follows the active instance when its ordinal changes.
        foreach (var (binding, number) in hotkeys)
        {
            var oldIndex = number - 1;
            if (oldIndex >= 0 && oldIndex < previous.Count)
                binding.PresetNumber = reordered.FindIndex(action => action.Id == previous[oldIndex].Id) + 1;
        }
        Settings.Actions = reordered;
        try
        {
            await save();
        }
        catch
        {
            if (ReferenceEquals(Settings.Actions, reordered)) Settings.Actions = previous;
            if (profile is not null && ReferenceEquals(profile.Actions, reordered)) profile.Actions = previous;
            foreach (var (binding, number) in hotkeys) binding.PresetNumber = number;
            SettingsChanged?.Invoke();
            throw;
        }
    }

    public async Task SetGroupStrictSequenceAsync(string key, bool enabled)
    {
        await _sequenceEditGate.WaitAsync();
        var members = Settings.Actions.Where(action => ActionPriceOrdering.GroupKey(action) == key).ToList();
        var previous = members.Select(action => action.StrictSequence).ToArray();
        try
        {
            foreach (var action in members) action.StrictSequence = enabled;
            await SaveSettingsAsync();
        }
        catch
        {
            for (var index = 0; index < members.Count; index++) members[index].StrictSequence = previous[index];
            SettingsChanged?.Invoke();
            throw;
        }
        finally { _sequenceEditGate.Release(); }
    }

    public async Task SetGroupDelayAsync(string key, int seconds)
    {
        if (seconds is < 0 or > 86_400)
            throw new ArgumentOutOfRangeException(nameof(seconds), "Задержка должна быть от 0 до 86 400 секунд.");
        await _sequenceEditGate.WaitAsync();
        var members = Settings.Actions.Where(action => ActionPriceOrdering.GroupKey(action) == key).ToList();
        var previous = members.Select(action => action.GroupDelaySeconds).ToArray();
        try
        {
            foreach (var action in members) action.GroupDelaySeconds = seconds;
            await SaveSettingsAsync();
        }
        catch
        {
            for (var index = 0; index < members.Count; index++) members[index].GroupDelaySeconds = previous[index];
            SettingsChanged?.Invoke();
            throw;
        }
        finally { _sequenceEditGate.Release(); }
    }
}
