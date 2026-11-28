using System.Text;
using System.Windows.Input;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.ViewModels;

public sealed partial class MainViewModel
{
    private ActivePriceMoveUndo? _activePriceMoveUndo;
    private bool _savingActivePriceMove;

    public ICommand UndoActivePriceMoveCommand { get; }
    public bool ShowActivePriceMoveUndo => SelectedSectionIndex == 0 && _activePriceMoveUndo is not null;
    internal bool CanMoveActivePrice => SelectedSectionIndex == 0 && !_savingActivePriceMove;
    internal string ActivePriceProfileId => _runtime.Settings.ActiveProfileId;
    internal Func<IReadOnlyList<ActionDefinition>, ActivePresetExportOptions, ActivePresetExportSelection?>? ShowActivePresetExport { get; set; }

    internal async Task ExportActivePresetsAsync()
    {
        try
        {
            var actions = ActiveBrowser.BuildExportActions();
            if (actions.Count == 0) return;
            var preferences = _runtime.UiPreferences;
            var savedOptions = new ActivePresetExportOptions(preferences.ActiveExportAmountFirst, preferences.ActiveExportNumberRows);
            var selection = ShowActivePresetExport?.Invoke(actions, savedOptions);
            if (selection is null) return;

            var options = selection.Options;
            var text = ActivePresetTextExporter.Build(actions, options.AmountFirst, options.NumberRows);
            await File.WriteAllTextAsync(selection.Path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Notice = $"Экспортировано строк: {actions.Count}.";
            if (savedOptions != options)
            {
                try
                {
                    await _runtime.UpdateUiPreferencesAsync(current => current with
                    {
                        ActiveExportAmountFirst = options.AmountFirst,
                        ActiveExportNumberRows = options.NumberRows
                    });
                }
                catch (Exception exception)
                {
                    Notice = "TXT сохранён. Не удалось запомнить формат экспорта. " + exception.Message;
                }
            }
        }
        catch (Exception exception)
        {
            ShowError("Не удалось экспортировать список. " + exception.Message);
        }
    }

    internal async Task MoveActivePriceAsync(string profileId, string sourceId, string? sourceKey,
        string targetId, string targetKey, string displayName, string price)
    {
        if (!CanMoveActivePrice) return;
        _savingActivePriceMove = true;
        NotifyActivePriceMoveChanged();
        try
        {
            var undo = await _runtime.MoveActivePriceAsync(profileId, sourceId, sourceKey, targetId, targetKey);
            if (ActivePriceProfileId != profileId) return;
            _activePriceMoveUndo = undo;
            ActiveBrowser.ExpandPriceGroup(targetKey);
            Notice = $"«{displayName}» добавлен в группу ({price}).";
        }
        catch (Exception exception) { Notice = exception.Message; }
        finally
        {
            _savingActivePriceMove = false;
            NotifyActivePriceMoveChanged();
        }
    }

    private async Task UndoActivePriceMoveAsync()
    {
        if (_activePriceMoveUndo is not { } undo || !CanMoveActivePrice) return;
        _savingActivePriceMove = true;
        NotifyActivePriceMoveChanged();
        try
        {
            var restored = await _runtime.UndoActivePriceMoveAsync(undo);
            _activePriceMoveUndo = null;
            Notice = restored ? "Перенос отменён. Прежняя цена восстановлена."
                : "Цена или состав списка уже изменились. Перенос больше нельзя отменить.";
        }
        catch (Exception exception) { Notice = exception.Message; }
        finally
        {
            _savingActivePriceMove = false;
            NotifyActivePriceMoveChanged();
        }
    }

    private void NotifyActivePriceMoveChanged()
    {
        RaisePropertyChanged(nameof(ShowActivePriceMoveUndo));
        if (UndoActivePriceMoveCommand is AsyncRelayCommand command) command.RaiseCanExecuteChanged();
    }
}
