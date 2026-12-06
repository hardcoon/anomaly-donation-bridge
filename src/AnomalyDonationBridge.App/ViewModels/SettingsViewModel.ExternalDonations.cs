using AnomalyDonationBridge.App.Services;

namespace AnomalyDonationBridge.App.ViewModels;

public sealed partial class SettingsViewModel
{
    private bool _limitDonattyApiRequests;

    public bool LimitDonattyApiRequests
    {
        get => _limitDonattyApiRequests;
        set => SetProperty(ref _limitDonattyApiRequests, value);
    }

    public bool DonattyHasToken => HasExternalToken(ExternalDonationProvider.Donatty);
    public bool OdaHasToken => HasExternalToken(ExternalDonationProvider.Oda);
    public string DonattyTokenHint => ExternalTokenHint(DonattyHasToken);
    public string OdaTokenHint => ExternalTokenHint(OdaHasToken);
    public string DonattyStatus => _runtime.DonattyConnection.Message;
    public string OdaStatus => _runtime.OdaConnection.Message;

    internal async Task ConnectExternalDonationAsync(ExternalDonationProvider provider, string suppliedToken)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            if (provider == ExternalDonationProvider.Donatty &&
                _runtime.Settings.LimitDonattyApiRequests != LimitDonattyApiRequests)
            {
                _runtime.Settings.LimitDonattyApiRequests = LimitDonattyApiRequests;
                await _runtime.SaveSettingsAsync();
            }
            Status = "Проверяем токен " + provider.Label() + "…";
            await _runtime.ConnectExternalDonationAsync(provider, suppliedToken);
            Status = "Подключён сервис " + provider.Label() + ".";
        }
        finally
        {
            Busy = false;
            RefreshExternalDonationState();
        }
    }

    internal async Task DisconnectExternalDonationAsync(ExternalDonationProvider provider)
    {
        if (Busy) return;
        Busy = true;
        try
        {
            await _runtime.DisconnectExternalDonationAsync(provider);
            Status = "Отключён сервис " + provider.Label() + ".";
        }
        finally
        {
            Busy = false;
            RefreshExternalDonationState();
        }
    }

    internal void RefreshExternalDonationState()
    {
        RaisePropertyChanged(nameof(DonattyHasToken));
        RaisePropertyChanged(nameof(OdaHasToken));
        RaisePropertyChanged(nameof(DonattyTokenHint));
        RaisePropertyChanged(nameof(OdaTokenHint));
        RaisePropertyChanged(nameof(DonattyStatus));
        RaisePropertyChanged(nameof(OdaStatus));
    }

    private bool HasExternalToken(ExternalDonationProvider provider) =>
        !string.IsNullOrWhiteSpace(_runtime.ExternalDonationToken(provider));

    private static string ExternalTokenHint(bool saved) => saved
        ? "Токен сохранён в DPAPI. Оставьте поле пустым, чтобы проверить сохранённый токен."
        : "Токен ещё не сохранён.";
}
