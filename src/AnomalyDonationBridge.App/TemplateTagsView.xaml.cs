using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App;

public partial class TemplateTagsView : UserControl
{
    private const string TagDragFormat = "AnomalyDonationBridge.TemplateTagOrder";
    private string? _pressedTagId;
    private string? _draggingTagId;
    private Point _dragStart;
    private ReorderInsertionAdorner? _marker;
    private AdornerLayer? _markerLayer;

    public TemplateTagsView() => InitializeComponent();

    private void TagHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TemplateTagUsage row } handle || !handle.CaptureMouse()) return;
        _dragStart = e.GetPosition(this);
        _pressedTagId = row.Tag.Id;
        e.Handled = true;
    }

    private void TagHandle_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _pressedTagId = null;
        if (sender is FrameworkElement { IsMouseCaptured: true } handle) handle.ReleaseMouseCapture();
    }

    private void TagHandle_LostCapture(object sender, MouseEventArgs e) => _pressedTagId = null;

    private void TagHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedTagId is not { } id || e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement handle) return;
        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressedTagId = null;
        handle.ReleaseMouseCapture();
        _draggingTagId = id;
        try { DragDrop.DoDragDrop(handle, new DataObject(TagDragFormat, id), DragDropEffects.Move); }
        finally { _draggingTagId = null; ClearTagMarker(); }
        e.Handled = true;
    }

    private void TagRow_DragOver(object sender, DragEventArgs e)
    {
        if (_draggingTagId is not { } source) return;
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: TemplateTagUsage target } row || source == target.Tag.Id)
        {
            e.Effects = DragDropEffects.None;
            ClearTagMarker();
            return;
        }
        e.Effects = DragDropEffects.Move;
        if (_marker?.AdornedElement != row)
        {
            ClearTagMarker();
            if (AdornerLayer.GetAdornerLayer(row) is { } layer)
            {
                _markerLayer = layer;
                _marker = new(row);
                layer.Add(_marker);
            }
        }
        if (_marker is { } marker)
        {
            marker.After = e.GetPosition(row).Y >= row.ActualHeight / 2;
            marker.InvalidateVisual();
        }
        var y = e.GetPosition(TagsScroll).Y;
        if (y < 24) TagsScroll.ScrollToVerticalOffset(TagsScroll.VerticalOffset - 10);
        else if (y > TagsScroll.ActualHeight - 24) TagsScroll.ScrollToVerticalOffset(TagsScroll.VerticalOffset + 10);
    }

    private void TagRow_DragLeave(object sender, DragEventArgs e) => ClearTagMarker();

    private async void TagRow_Drop(object sender, DragEventArgs e)
    {
        if (_draggingTagId is not { } source || !e.Data.GetDataPresent(TagDragFormat) ||
            sender is not FrameworkElement { DataContext: TemplateTagUsage target } row || source == target.Tag.Id) return;
        e.Handled = true;
        e.Effects = DragDropEffects.Move;
        var after = e.GetPosition(row).Y >= row.ActualHeight / 2;
        ClearTagMarker();
        await MoveTagAsync(source, target.Tag.Id, after);
    }

    internal Task MoveTagAsync(string source, string target, bool after) =>
        DataContext is MainViewModel model && Window.GetWindow(this) is { } owner
            ? SaveAsync(model, owner, model.TemplateTagProfileId, tags => tags.MoveTag(source, target, after))
            : Task.CompletedTask;

    private void ClearTagMarker()
    {
        if (_marker is { } marker) _markerLayer?.Remove(marker);
        _marker = null;
        _markerLayer = null;
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || Window.GetWindow(this) is not { } owner) return;
        var profileId = model.TemplateTagProfileId;
        var editor = new TemplateTagEditWindow(null, model.TemplateTagRows.Select(item => item.Tag)) { Owner = owner };
        if (AppDialogs.ShowModal(editor) != true) return;
        await SaveAsync(model, owner, profileId, tags => tags.CreateTag(editor.TagName, editor.ColorId));
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || sender is not Button { DataContext: TemplateTagUsage row } ||
            Window.GetWindow(this) is not { } owner) return;
        var profileId = model.TemplateTagProfileId;
        var editor = new TemplateTagEditWindow(row.Tag, model.TemplateTagRows.Select(item => item.Tag)) { Owner = owner };
        if (AppDialogs.ShowModal(editor) != true) return;
        await SaveAsync(model, owner, profileId, tags => tags.Edit(row.Tag.Id, editor.TagName, editor.ColorId));
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model || sender is not Button { DataContext: TemplateTagUsage row } ||
            Window.GetWindow(this) is not { } owner) return;
        var profileId = model.TemplateTagProfileId;
        if (!AppDialogs.Confirm(owner, "Удалить тег",
            $"Тег «{row.Tag.Name}» исчезнет со всех карточек этого профиля. Сами шаблоны останутся.", "Удалить")) return;
        await SaveAsync(model, owner, profileId, tags => tags.Delete(row.Tag.Id));
    }

    private async Task SaveAsync(MainViewModel model, Window owner, string profileId, Func<TemplateTagCatalog, TemplateTagCatalog> change)
    {
        IsEnabled = false;
        try { await model.UpdateTemplateTagsAsync(profileId, change); }
        catch (Exception exception) { AppDialogs.Info(owner, "Не удалось сохранить теги", exception.Message); }
        finally { IsEnabled = true; }
    }
}

internal sealed class TemplateTagEditWindow : FluentDialogWindow
{
    internal TemplateTagEditWindow(TemplateTag? current, IEnumerable<TemplateTag> definitions)
    {
        Title = current is null ? "Создать тег" : "Изменить тег";
        Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
        SetResourceReference(BackgroundProperty, "DialogSurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        var existing = definitions.ToArray();
        var usedNames = existing.Where(tag => tag.Id != current?.Id).Select(tag => tag.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(TemplateTagUi.Caption("Название тега").WithSemiBold());
        var nameBox = new TextBox
        {
            Text = current?.Name ?? string.Empty, MaxLength = TemplateTagCatalog.MaxNameLength, Margin = new Thickness(0, 5, 0, 13),
            MinHeight = 34, Padding = new Thickness(8, 5, 8, 5)
        };
        AutomationProperties.SetName(nameBox, "Название тега");
        content.Children.Add(nameBox);
        var palette = new TemplateTagPalettePicker(current?.ColorId ?? TemplateTagPalette.Pick(existing));
        content.Children.Add(palette);
        var error = TemplateTagUi.Error();
        content.Children.Add(error);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 13, 0, 0) };
        actions.Children.Add(new Button { Content = "Отмена", IsCancel = true, MinWidth = 94 });
        var save = new Button { Content = current is null ? "Создать" : "Сохранить", IsDefault = true, MinWidth = 104, Margin = new Thickness(7, 0, 0, 0) };
        save.SetResourceReference(StyleProperty, "PrimaryButtonStyle");
        save.Click += (_, _) =>
        {
            try
            {
                var name = TemplateTagCatalog.NormalizeName(nameBox.Text);
                if (usedNames.Contains(name)) throw new ArgumentException("Тег с таким названием уже существует.");
                TagName = name;
                ColorId = palette.SelectedColorId;
                DialogResult = true;
            }
            catch (ArgumentException exception) { TemplateTagUi.SetError(error, exception.Message); }
        };
        actions.Children.Add(save);
        content.Children.Add(actions);
        Content = content;
        Loaded += (_, _) => { nameBox.Focus(); nameBox.SelectAll(); };
    }

    internal string TagName { get; private set; } = "";
    internal string ColorId { get; private set; } = "";
}
