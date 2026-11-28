using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.Services;

internal sealed record ActivePriceRules(TriggerRule[] Triggers, bool StrictSequence, int? GroupDelaySeconds)
{
    internal static ActivePriceRules Capture(ActionDefinition action) =>
        new(action.Triggers.Select(trigger => trigger.Clone()).ToArray(), action.StrictSequence, action.GroupDelaySeconds);

    internal bool Matches(ActionDefinition action) =>
        action.StrictSequence == StrictSequence && action.GroupDelaySeconds == GroupDelaySeconds &&
        action.Triggers.Select(Key).SequenceEqual(Triggers.Select(Key));

    internal void Restore(ActionDefinition action)
    {
        action.Triggers = Triggers.Select(trigger => trigger.Clone()).ToList();
        action.StrictSequence = StrictSequence;
        action.GroupDelaySeconds = GroupDelaySeconds;
    }

    private static (string, bool, TriggerComparator, decimal, string) Key(TriggerRule rule) =>
        (rule.Id, rule.Enabled, rule.Comparator, rule.Amount, rule.Currency);
}

internal sealed record ActivePriceMoveUndo(
    string ProfileId, string ActionId, int OriginalIndex, string? FollowingId,
    ActivePriceRules PreviousRules, ActivePriceRules AppliedRules);

public sealed partial class BridgeRuntime
{
    internal async Task<ActivePriceMoveUndo> MoveActivePriceAsync(
        string profileId, string sourceId, string? sourceKey, string targetId, string targetKey)
    {
        await _sequenceEditGate.WaitAsync();
        try
        {
            var actions = Settings.Actions;
            var sourceIndex = actions.FindIndex(action => action.Id == sourceId && action.IsActive);
            var target = actions.Find(action => action.Id == targetId && action.IsActive);
            if (Settings.ActiveProfileId != profileId || sourceIndex < 0 || target is null ||
                ActionPriceOrdering.GroupKey(actions[sourceIndex]) != sourceKey ||
                ActionPriceOrdering.GroupKey(target) != targetKey || sourceKey == targetKey)
                throw new InvalidOperationException("Цены или состав списка изменились. Перетащите шаблон ещё раз.");

            var source = actions[sourceIndex];
            var members = actions.Where(action => action.IsActive && ActionPriceOrdering.GroupKey(action) == targetKey).ToArray();
            var replacement = source.Clone();
            replacement.Triggers = target.Triggers.Where(rule => rule.Enabled)
                .Select(rule => new TriggerRule { Amount = rule.Amount, Currency = rule.Currency, Comparator = rule.Comparator })
                .Concat(replacement.Triggers.Where(rule => !rule.Enabled)).ToList();
            replacement.StrictSequence = members.Any(action => action.StrictSequence);
            replacement.GroupDelaySeconds = members.Max(action => action.GroupDelaySeconds);

            var reordered = actions.ToList();
            reordered.RemoveAt(sourceIndex);
            reordered.Insert(reordered.IndexOf(members[^1]) + 1, replacement);
            var undo = new ActivePriceMoveUndo(profileId, sourceId, sourceIndex,
                actions.ElementAtOrDefault(sourceIndex + 1)?.Id, ActivePriceRules.Capture(source), ActivePriceRules.Capture(replacement));
            await PersistPriceMoveAsync(reordered, replacement);
            return undo;
        }
        finally { _sequenceEditGate.Release(); }
    }

    internal async Task<bool> UndoActivePriceMoveAsync(ActivePriceMoveUndo undo)
    {
        await _sequenceEditGate.WaitAsync();
        try
        {
            if (Settings.ActiveProfileId != undo.ProfileId) return false;
            var reordered = Settings.Actions.ToList();
            var current = reordered.Find(action => action.Id == undo.ActionId && action.IsActive);
            if (current is null || !undo.AppliedRules.Matches(current)) return false;

            var restored = current.Clone();
            undo.PreviousRules.Restore(restored);
            reordered.Remove(current);
            var followingIndex = reordered.FindIndex(action => action.Id == undo.FollowingId);
            reordered.Insert(followingIndex >= 0 ? followingIndex : Math.Min(undo.OriginalIndex, reordered.Count), restored);
            await PersistPriceMoveAsync(reordered, restored);
            return true;
        }
        finally { _sequenceEditGate.Release(); }
    }

    private async Task PersistPriceMoveAsync(List<ActionDefinition> reordered, ActionDefinition changed)
    {
        var errors = ValidateActionsForPersistence([changed]);
        if (errors.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors));

        // Price edits only change the active profile's actions and hotkey ordinals.
        await CommitActiveOrderAsync(reordered, () => _settingsStore.SaveAsync(Settings));
        SettingsChanged?.Invoke();
    }
}
