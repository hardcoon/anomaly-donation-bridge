namespace AnomalyDonationBridge.App;

/// <summary>Shared Fluent caption for ADB's existing dialog layouts.</summary>
public class FluentDialogWindow : Wpf.Ui.Controls.FluentWindow
{
    public FluentDialogWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetResourceReference(StyleProperty, "FluentDialogStyle");
    }
}
