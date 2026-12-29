using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.Core;

namespace AnomalyDonationBridge.App.ViewModels;

public sealed class ActionEditorViewModel(ActionViewModel source, Func<ActionViewModel, Task> save,
    Func<Task<string>>? runImmediateAction = null, Action<TemplateSourceLink>? openSource = null,
    IEnumerable<ActionDefinition>? activeTemplates = null) : ObservableObject
{
    private bool _isSaving;
    private bool _isRunningImmediateAction;
    private string _error = string.Empty;
    private string _immediateActionStatus = string.Empty;
    public ActionViewModel Draft { get; } = source.CreateEditorDraft(activeTemplates);
    public IReadOnlyList<TemplateSourceLink> SourceLinks => TemplateSourceLinks.For(Draft.HandlerId);
    public bool ShowSourceLinks => SourceLinks.Count > 0;
    public void OpenSource(TemplateSourceLink link)
    {
        if (!SourceLinks.Contains(link) || IsBusy) return;
        Error = string.Empty;
        try { openSource?.Invoke(link); }
        catch (Exception exception) { Error = exception.Message; }
    }
    public bool IsSaving { get => _isSaving; private set { if (SetProperty(ref _isSaving, value)) NotifyBusyChanged(); } }
    public bool IsBusy => IsSaving || _isRunningImmediateAction;
    public bool ShowImmediateAction => Draft.HandlerId is ActorBoostRecovery.HandlerId or ObjectRainCleanup.HandlerId or DiplomacyReset.HandlerId;
    public string ImmediateActionLabel => Draft.HandlerId switch
    {
        ActorBoostRecovery.HandlerId => "Сбросить параметры к базовым",
        DiplomacyReset.HandlerId => "Сбросить отношения",
        ObjectRainCleanup.HandlerId => "Удалить созданные объекты",
        _ => string.Empty
    };
    public string ImmediateActionDescription => Draft.HandlerId switch
    {
        ActorBoostRecovery.HandlerId => "Сбросит прыжок, скорость и переносимый вес к значениям конфигов игры, остановит эффект и очистит старые записи этих параметров ADB.",
        DiplomacyReset.HandlerId => "Вернуть отношения до первого изменения дипломатии через Bridge в этом сохранении? Действующие контракты и отложенные изменения будут отменены.",
        ObjectRainCleanup.HandlerId => "Остановит дождь и удалит созданные этим шаблоном объекты из загруженного сохранения.",
        _ => string.Empty
    };
    public string SaveHint => Draft.HandlerId switch
    {
        ActorBoostRecovery.HandlerId or DiplomacyReset.HandlerId => "Настройки применятся после сохранения. Сброс выполняется сразу.",
        ObjectRainCleanup.HandlerId => "Настройки применятся после сохранения. Удаление выполняется сразу.",
        _ => "Изменения применятся только после сохранения."
    };
    public bool CanRunImmediateAction => ShowImmediateAction && runImmediateAction is not null && !IsBusy;
    public string ImmediateActionStatus { get => _immediateActionStatus; private set => SetProperty(ref _immediateActionStatus, value); }
    public string Error { get => _error; private set => SetProperty(ref _error, value); }

    public async Task<bool> SaveAsync()
    {
        if (IsBusy) return false;
        Error = string.Empty;
        if (!Draft.TryCommitPendingEdits(out var error)) { Error = error; return false; }
        IsSaving = true;
        try { await save(Draft); return true; }
        catch (Exception exception) { Error = exception.Message; return false; }
        finally { IsSaving = false; }
    }

    public async Task<bool> RunImmediateActionAsync()
    {
        if (!CanRunImmediateAction) return false;
        Error = ImmediateActionStatus = string.Empty;
        _isRunningImmediateAction = true;
        NotifyBusyChanged();
        try { ImmediateActionStatus = await runImmediateAction!(); return true; }
        catch (Exception exception) { Error = exception.Message; return false; }
        finally
        {
            _isRunningImmediateAction = false;
            NotifyBusyChanged();
        }
    }

    private void NotifyBusyChanged()
    {
        RaisePropertyChanged(nameof(IsBusy));
        RaisePropertyChanged(nameof(CanRunImmediateAction));
    }
}
