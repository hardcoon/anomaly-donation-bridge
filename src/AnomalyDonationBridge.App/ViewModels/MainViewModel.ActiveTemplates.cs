using System.Text;
using System.Windows.Input;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.Core;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App.ViewModels;

public sealed partial class MainViewModel
{
    private ActivePriceMoveUndo? _activePriceMoveUndo;
    private bool _savingActivePriceMove;
    private PriceSortRateCache? _priceSortRates;

    public ICommand UndoActivePriceMoveCommand { get; }
    public bool ShowActivePriceMoveUndo => SelectedSectionIndex == 0 && _activePriceMoveUndo is not null;
    internal bool CanMoveActivePrice => SelectedSectionIndex == 0 && !_savingActivePriceMove;
    internal string ActivePriceProfileId => _runtime.Settings.ActiveProfileId;
    internal Func<IReadOnlyList<ActivePresetExportRow>, ActivePresetExportOptions, ActivePresetExportSelection?>? ShowActivePresetExport { get; set; }

    private void ApplyPriceSortRates(PriceSortRateCache? snapshot)
    {
        _priceSortRates = snapshot;
        ActiveBrowser.SetPriceSortRates(snapshot?.RublesPerUnit);
        UserPresetBrowser.SetPriceSortRates(snapshot?.RublesPerUnit);
    }

    internal async Task RememberPriceSortRatesAsync(ExchangeRateSnapshot snapshot)
    {
        var existing = _priceSortRates ?? _runtime.UiPreferences.LastPriceSortRates;
        if (existing?.EffectiveDate > snapshot.EffectiveDate) return;
        var rates = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var (currency, rate) in snapshot.RublesPerUnit)
            if (rate > 0 && Money.TryNormalizeCurrency(currency, out var code) && code != "RUB") rates[code] = rate;
        if (rates.Count == 0) return;
        var candidate = new PriceSortRateCache(snapshot.EffectiveDate, rates);
        if (!SameRates(_priceSortRates, candidate)) ApplyPriceSortRates(candidate);
        try
        {
            await _runtime.UpdateUiPreferencesAsync(current =>
                current.LastPriceSortRates?.EffectiveDate > candidate.EffectiveDate || SameRates(current.LastPriceSortRates, candidate)
                    ? current : current with { LastPriceSortRates = candidate });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Notice = "Курс доступен для сортировки в этом сеансе. Не удалось сохранить его для следующего запуска.";
        }
    }

    private static bool SameRates(PriceSortRateCache? old, PriceSortRateCache candidate) =>
        old is { RublesPerUnit: { } rates } && old.EffectiveDate == candidate.EffectiveDate && rates.Count == candidate.RublesPerUnit.Count &&
        candidate.RublesPerUnit.All(pair => rates.TryGetValue(pair.Key, out var rate) && rate == pair.Value);

    internal async Task ExportActivePresetsAsync()
    {
        try
        {
            var rows = ActiveBrowser.BuildExportRows(TemplateSearchText);
            if (rows.Count == 0)
            {
                Notice = "Нет шаблонов для экспорта по выбранным фильтрам.";
                return;
            }
            var preferences = _runtime.UiPreferences;
            var savedOptions = new ActivePresetExportOptions(preferences.ActiveExportAmountFirst, preferences.ActiveExportNumberRows,
                preferences.ActiveExportShowTagHeadings);
            var selection = ShowActivePresetExport?.Invoke(rows, savedOptions);
            if (selection is null) return;

            var options = selection.Options;
            var outputRows = options.SelectRows(rows);
            var text = ActivePresetTextExporter.BuildRows(outputRows, options.AmountFirst, options.NumberRows);
            await File.WriteAllTextAsync(selection.Path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Notice = $"Экспортировано строк: {outputRows.Count}.";
            if (savedOptions != options)
            {
                try
                {
                    await _runtime.UpdateUiPreferencesAsync(current => current with
                    {
                        ActiveExportAmountFirst = options.AmountFirst,
                        ActiveExportNumberRows = options.NumberRows,
                        ActiveExportShowTagHeadings = options.ShowTagHeadings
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
