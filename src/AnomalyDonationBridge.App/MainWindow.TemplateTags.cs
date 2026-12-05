using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using AnomalyDonationBridge.App.Services;
using AnomalyDonationBridge.App.ViewModels;
using AnomalyDonationBridge.Persistence;

namespace AnomalyDonationBridge.App;

public partial class MainWindow
{
    private Popup? _templatePopup;

    internal void CloseTemplatePopup()
    {
        if (_templatePopup is { } popup) popup.IsOpen = false;
    }

    private void TemplateSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ActionBrowserViewModel browser } button) OpenTemplateSort(button, browser);
    }

    internal void OpenTemplateSort(FrameworkElement anchor, ActionBrowserViewModel browser)
    {
        if (!browser.SupportsTags) return;
        var root = new StackPanel();
        var close = AddPopupHeader(root, "Порядок карточек");
        Button? selected = null;
        foreach (var (order, label) in new (TemplatePriceOrder, string)[]
        {
            (TemplatePriceOrder.Ascending, "По возрастанию"), (TemplatePriceOrder.Descending, "По убыванию"),
            (TemplatePriceOrder.TagPriority, "По тегам"),
            (TemplatePriceOrder.AsListed, "Как в списке")
        })
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 0, 3), Padding = new Thickness(6, 4, 6, 4), MinHeight = 29 };
            ButtonVisual.SetContentHorizontalAlignment(button, HorizontalAlignment.Left);
            var active = order == browser.PriceOrder;
            button.SetResourceReference(StyleProperty, active ? "PresetPromotionButtonStyle" : "GhostButtonStyle");
            if (active)
            {
                selected = button;
                AutomationProperties.SetItemStatus(button, "Выбран");
            }
            button.Click += (_, _) =>
            {
                browser.PriceOrder = order;
                CloseTemplatePopup();
            };
            root.Children.Add(button);
        }
        OpenTemplatePopup(anchor, root, selected ?? close, width: 215);
    }

    private void TemplateTagView_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ActionBrowserViewModel browser } button) OpenTemplateTagView(button, browser);
    }

    internal void OpenTemplateTagView(FrameworkElement anchor, ActionBrowserViewModel browser)
    {
        if (!browser.SupportsTags) return;
        var root = new StackPanel();
        AddPopupHeader(root, "Вид тегов");
        var group = AddOption("Группировать карточки по тегам", browser.GroupByTags, value => browser.GroupByTags = value);
        AddOption("Показать теги в карточках", _viewModel.ShowTemplateTags, value => _viewModel.ShowTemplateTags = value);
        AddOption("Показать панель тегов", _viewModel.ShowTemplateTagPanel, value => _viewModel.ShowTemplateTagPanel = value);
        OpenTemplatePopup(anchor, root, group, width: 287);

        CheckBox AddOption(string caption, bool enabled, Action<bool> change)
        {
            var box = new CheckBox { Content = caption, IsChecked = enabled, Margin = new Thickness(0, 0, 0, 7) };
            box.Click += (_, _) => change(box.IsChecked == true);
            root.Children.Add(box);
            return box;
        }
    }

    internal void OpenPriceGroupTags(Button anchor, ActivePriceGroupViewModel group)
    {
        var root = new StackPanel();
        var close = AddPopupHeader(root, "Теги группы", group.DisplayName);
        var list = new StackPanel();
        foreach (var tag in group.TemplateTags)
        {
            var row = new DockPanel { Margin = new Thickness(3, 4, 3, 4) };
            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 8, Height = 8, Fill = TemplateTagBrushConverter.Dot(tag.ColorId),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
            });
            var name = TemplateTagUi.Caption(tag.Name);
            name.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(name);
            list.Children.Add(row);
        }
        root.Children.Add(TemplateTagUi.OptionsList(list));
        OpenTemplatePopup(anchor, root, close, width: 260);
    }

    internal void OpenTemplateTagPicker(FrameworkElement anchor, ActionViewModel card)
    {
        if (card.IsBuiltInPreset) return;
        var profileId = _viewModel.TemplateTagProfileId;
        var cardKey = MainViewModel.TagKeyFor(profileId, card);
        var root = new StackPanel();
        var close = AddPopupHeader(root, "Теги карточки", card.DisplayName);
        if (_viewModel.TemplateTagRows.Count == 0)
        {
            var hint = TemplateTagUi.Caption("Добавьте теги во вкладке «Теги».", "MutedBrush", 12);
            hint.TextWrapping = TextWrapping.Wrap;
            root.Children.Add(hint);
            var linkText = new TextBlock { Margin = new Thickness(0, 7, 0, 0), FontSize = 12 };
            var link = new Hyperlink(new Run("Открыть раздел «Теги»"));
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentForegroundBrush");
            link.Click += (_, _) =>
            {
                CloseTemplatePopup();
                _viewModel.SelectedSectionIndex = MainViewModel.TemplateTagsSectionIndex;
            };
            linkText.Inlines.Add(link);
            root.Children.Add(linkText);
            OpenTemplatePopup(anchor, root, link, keepOpenWhenAnchorChanges: true);
            return;
        }

        var headings = new DockPanel { Margin = new Thickness(0, 0, 0, 6), LastChildFill = true };
        var counts = TemplateTagUi.Caption("В этом профиле", "MutedBrush", 11);
        DockPanel.SetDock(counts, Dock.Right);
        headings.Children.Add(counts);
        headings.Children.Add(TemplateTagUi.Caption("Готовые теги").WithSemiBold());
        root.Children.Add(headings);
        var options = new WrapPanel();
        root.Children.Add(TemplateTagUi.OptionsList(options));
        var error = TemplateTagUi.Error();
        root.Children.Add(error);
        var chips = new Dictionary<string, (ToggleButton Button, TextBlock Count)>(StringComparer.Ordinal);
        var pending = new HashSet<string>(StringComparer.Ordinal);
        var selected = _viewModel.TagsForCard(profileId, cardKey);
        foreach (var row in _viewModel.TemplateTagRows)
        {
            var id = row.Tag.Id;
            var badge = TemplateTagUi.Caption(row.Count.ToString(CultureInfo.CurrentCulture), "MutedBrush", 11);
            var chip = TemplateTagUi.ChoiceChip(row.Tag, selected.Contains(id), badge);
            chip.Margin = new Thickness(0, 0, 5, 4);
            chips.Add(id, (chip, badge));
            chip.Click += async (_, _) => await ChangeAsync(id, chip);
            options.Children.Add(chip);
        }

        async Task ChangeAsync(string id, ToggleButton chip)
        {
            if (!pending.Add(id)) return;
            var included = chip.IsChecked == true;
            chip.IsEnabled = false;
            TemplateTagUi.SetError(error, null);
            try
            {
                await _viewModel.UpdateTemplateTagsAsync(profileId, tags => tags.SetMembership(cardKey, id, included));
            }
            catch (Exception exception)
            {
                TemplateTagUi.SetError(error, exception.Message);
            }
            finally
            {
                pending.Remove(id);
                if (_viewModel.TemplateTagProfileId == profileId)
                {
                    var assignments = _viewModel.TagsForCard(profileId, cardKey);
                    foreach (var row in _viewModel.TemplateTagRows)
                    {
                        if (!chips.TryGetValue(row.Tag.Id, out var item)) continue;
                        item.Count.Text = row.Count.ToString(CultureInfo.CurrentCulture);
                        if (!pending.Contains(row.Tag.Id)) item.Button.IsChecked = assignments.Contains(row.Tag.Id);
                    }
                }
                chip.IsEnabled = true;
            }
        }

        var focus = options.Children.OfType<ToggleButton>().FirstOrDefault();
        OpenTemplatePopup(anchor, root, (IInputElement?)focus ?? close, keepOpenWhenAnchorChanges: true);
    }

    private Button AddPopupHeader(Panel root, string title, string? subtitle = null)
    {
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 10), LastChildFill = true };
        var close = new Button { Content = "×", Width = 25, MinHeight = 24, Padding = new Thickness(0) };
        close.SetResourceReference(StyleProperty, "GhostButtonStyle");
        close.SetResourceReference(ContentControl.ContentTemplateProperty, "VectorSymbolContentTemplate");
        AutomationProperties.SetName(close, "Закрыть");
        close.Click += (_, _) => CloseTemplatePopup();
        DockPanel.SetDock(close, Dock.Right);
        heading.Children.Add(close);
        var captions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        captions.Children.Add(TemplateTagUi.Caption(title, size: 15).WithSemiBold());
        if (!string.IsNullOrEmpty(subtitle)) captions.Children.Add(TemplateTagUi.Caption(subtitle, "MutedBrush", 12));
        heading.Children.Add(captions);
        root.Children.Add(heading);
        return close;
    }

    private void OpenTemplatePopup(FrameworkElement anchor, FrameworkElement content, IInputElement focus,
        bool keepOpenWhenAnchorChanges = false, double width = 366)
    {
        CloseTemplatePopup();
        var surface = new Border
        {
            Width = width, Padding = new Thickness(12), BorderThickness = new Thickness(1), Child = content,
            UseLayoutRounding = true, SnapsToDevicePixels = true,
            LayoutTransform = new ScaleTransform(InterfaceScale, InterfaceScale)
        };
        surface.SetResourceReference(Border.BackgroundProperty, "FlyoutBrush");
        surface.SetResourceReference(Border.BorderBrushProperty, "BorderStrongBrush");
        surface.SetResourceReference(Border.CornerRadiusProperty, "PopupCornerRadius");
        surface.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        TextElement.SetFontFamily(surface, new FontFamily("Segoe UI"));
        TextElement.SetFontSize(surface, 13);
        InterfaceScaling.ConfigureRendering(surface, InterfaceScale);
        var popup = new Popup
        {
            PlacementTarget = keepOpenWhenAnchorChanges ? this : anchor,
            Placement = PlacementMode.Bottom, VerticalOffset = 5, StaysOpen = false,
            AllowsTransparency = true, Child = surface
        };
        // Applying a tag can recreate the chip, move the card or filter it out.
        // Use the opener's position on the window, not the lifetime of that button.
        if (keepOpenWhenAnchorChanges)
            popup.PlacementRectangle = new Rect(anchor.TranslatePoint(new Point(), this), anchor.RenderSize);
        RoutedEventHandler detached = (_, _) => popup.IsOpen = false;
        if (!keepOpenWhenAnchorChanges) anchor.Unloaded += detached;
        popup.Closed += (_, _) =>
        {
            if (!keepOpenWhenAnchorChanges) anchor.Unloaded -= detached;
            if (ReferenceEquals(_templatePopup, popup)) _templatePopup = null;
        };
        popup.Opened += (_, _) => Keyboard.Focus(focus);
        surface.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            popup.IsOpen = false;
            if (anchor.IsLoaded && anchor.IsVisible) anchor.Focus();
        };
        _templatePopup = popup;
        popup.IsOpen = true;
    }
}

internal static class TemplateTagCaptionExtensions
{
    internal static TextBlock WithSemiBold(this TextBlock label)
    {
        label.FontWeight = FontWeights.SemiBold;
        return label;
    }
}
