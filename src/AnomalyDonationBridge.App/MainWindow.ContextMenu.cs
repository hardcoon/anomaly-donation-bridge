using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using AnomalyDonationBridge.App.ViewModels;

namespace AnomalyDonationBridge.App;

public partial class MainWindow
{
    private ContextMenu? _templateContextMenu;
    private MenuItem? _battleCancelItem;

    internal static MenuItem? BattleCancelItem(MainViewModel model, ActionViewModel action)
    {
        if (!model.CanCancelBattle(action)) return null;
        var cancel = new MenuItem { Header = "Отменить набор", Command = model.CancelBattleCommand };
        ButtonVisual.SetGlyph(cancel, "\uE711");
        return cancel;
    }

    internal MenuItem TemplateTagPickerMenuItem(ContextMenu menu, ActionViewModel action)
    {
        var item = new MenuItem { Header = "Теги" };
        ButtonVisual.SetGlyph(item, "\uE8EC");
        item.Click += (_, _) => OpenTagPickerFromMenu(menu, action);
        return item;
    }

    private void TemplateTagPickerMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ActionViewModel action } item && ItemsControl.ItemsControlFromItemContainer(item) is ContextMenu menu)
            OpenTagPickerFromMenu(menu, action);
    }

    private void OpenTagPickerFromMenu(ContextMenu menu, ActionViewModel action)
    {
        if (menu.PlacementTarget is not FrameworkElement anchor) return;
        menu.IsOpen = false;
        Dispatcher.InvokeAsync(() =>
        {
            if (anchor.IsVisible && Window.GetWindow(anchor) == this) OpenTemplateTagPicker(anchor, action);
        }, DispatcherPriority.Input);
    }

    internal ContextMenu? GetTemplateContextMenu(DependencyObject source, out FrameworkElement? target)
    {
        target = null;
        ActionViewModel? action = null;
        FrameworkElement? card = null;
        ActivePriceGroupViewModel? group = null;
        FrameworkElement? groupTarget = null;
        for (DependencyObject? current = source; current is not null;)
        {
            if (current is TextBoxBase or PasswordBox or ComboBox or ComboBoxItem or MenuBase or MenuItem or Separator) return null;
            if (current is FrameworkElement { DataContext: ActionViewModel candidate } element)
            {
                action ??= candidate;
                if (ReferenceEquals(action, candidate)) { target ??= element; card = element; }
            }
            if (group is null && current is FrameworkElement { DataContext: ActivePriceGroupViewModel candidateGroup } groupElement)
            {
                group = candidateGroup;
                groupTarget = groupElement;
            }
            if (ReferenceEquals(current, this)) break;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : current is FrameworkContentElement content ? content.Parent : LogicalTreeHelper.GetParent(current);
        }
        if (action is null)
        {
            if (!IsCompactLayout || group is null) return null;
            target = groupTarget;
            return CompactShell.BuildGroupMenu(group);
        }
        if (IsCompactLayout) return CompactShell.BuildActionMenu(action);
        target = card is null ? null : FindTemplateMenuButton(card, action);
        return (target as Button)?.ContextMenu;
    }

    private static Button? FindTemplateMenuButton(DependencyObject root, ActionViewModel action)
    {
        if (root is Button { ContextMenu: not null } button && ReferenceEquals(button.DataContext, action)) return button;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (FindTemplateMenuButton(VisualTreeHelper.GetChild(root, index), action) is { } found) return found;
        return null;
    }

    private void TemplateContextMenu_Opening(object sender, ContextMenuEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || GetTemplateContextMenu(source, out var target) is not { } menu || target is null) return;
        e.Handled = true;
        var atPointer = e.CursorLeft != -1 || e.CursorTop != -1;
        if (IsCompactLayout) CompactShell.OpenTemplateMenu(target, menu, atPointer);
        else if (target is Button button) OpenWideTemplateMenu(button, atPointer);
    }

    private void OpenWideTemplateMenu(Button target, bool atPointer)
    {
        if (target.ContextMenu is not { } menu) return;
        CloseTemplateContextMenu();
        _templateContextMenu = menu;
        if (target.DataContext is ActionViewModel action && BattleCancelItem(_viewModel, action) is { } cancel)
        {
            _battleCancelItem = cancel;
            menu.Items.Insert(0, cancel);
        }
        menu.Closed += TemplateMenu_Closed;
        menu.PlacementTarget = target;
        menu.Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Bottom;
        menu.VerticalOffset = atPointer ? 0 : 6;
        menu.IsOpen = true;
    }

    private void TemplateMenu_Closed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        menu.Closed -= TemplateMenu_Closed;
        if (!ReferenceEquals(_templateContextMenu, menu)) return;
        _templateContextMenu = null;
        if (_battleCancelItem is { } cancel) menu.Items.Remove(cancel);
        _battleCancelItem = null;
    }

    private void CloseTemplateContextMenu()
    {
        var menu = _templateContextMenu;
        _templateContextMenu = null;
        if (menu is null) return;
        menu.Closed -= TemplateMenu_Closed;
        menu.IsOpen = false;
        if (_battleCancelItem is { } cancel) menu.Items.Remove(cancel);
        _battleCancelItem = null;
    }
}
