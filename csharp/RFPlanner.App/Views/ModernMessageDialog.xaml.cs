using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.App.Helpers;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Views;

/// <summary>
/// Modern Light Liquid Glass modal dialog replacing legacy Win32 MessageBox.Show popups across RFPlanner.
/// Supports OK, OKCancel, YesNo, YesNoCancel, custom Chinese button labels, destructive primary styling,
/// and native Enter/Esc keyboard shortcuts.
/// </summary>
public partial class ModernMessageDialog : Window
{
    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;
    private MessageBoxResult _cancelResult = MessageBoxResult.Cancel;

    private ModernMessageDialog(
        string message,
        string title,
        MessageBoxButton buttons,
        MessageBoxImage icon,
        string? primaryText,
        string? secondaryText,
        string? cancelText,
        bool destructivePrimary)
    {
        InitializeComponent();
        MessageScrollViewer.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 200.0, 120.0, 360.0);
        Icon = AppIconHelper.CreateAppIcon(32);
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ApplyIcon(icon, destructivePrimary);
        BuildButtons(buttons, primaryText, secondaryText, cancelText, destructivePrimary);
    }

    public static MessageBoxResult Show(
        Window? owner,
        string message,
        string title,
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.Information,
        string? primaryText = null,
        string? secondaryText = null,
        string? cancelText = null,
        bool destructivePrimary = false)
    {
        var dlg = new ModernMessageDialog(message, title, buttons, icon, primaryText, secondaryText, cancelText, destructivePrimary);
        if (owner != null && owner.IsLoaded && owner.IsVisible)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else if (Application.Current?.MainWindow is Window mw && mw.IsLoaded && mw.IsVisible)
        {
            dlg.Owner = mw;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        dlg.ShowDialog();
        return dlg.Result;
    }

    private void ApplyIcon(MessageBoxImage icon, bool destructive)
    {
        if (destructive || icon == MessageBoxImage.Error)
        {
            IconBadge.SetResourceReference(Border.BackgroundProperty, "DangerSoftBrush");
            IconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "DangerBrush");
            IconPath.Data = Geometry.Parse("M 9,3 L 9,10.5 M 9,14.2 L 9,14.5");
        }
        else if (icon == MessageBoxImage.Warning)
        {
            IconBadge.SetResourceReference(Border.BackgroundProperty, "WarningSoftBrush");
            IconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "WarningBrush");
            IconPath.Data = Geometry.Parse("M 9,2.5 L 16.5,15.5 L 1.5,15.5 Z M 9,7.2 L 9,10.8 M 9,13.2 L 9,13.5");
        }
        else if (icon == MessageBoxImage.Question)
        {
            IconBadge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            IconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
            IconPath.Data = Geometry.Parse("M 6.2,6.5 A 3,3 0 1 1 11.2,8.8 C 10.2,9.7 9,10.2 9,11.6 M 9,14.6 L 9,14.9");
        }
        else
        {
            IconBadge.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            IconPath.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
            IconPath.Data = Geometry.Parse("M 9,4.2 L 9,4.5 M 9,7.8 L 9,14.5");
        }
    }

    private void BuildButtons(
        MessageBoxButton buttons,
        string? primaryText,
        string? secondaryText,
        string? cancelText,
        bool destructivePrimary)
    {
        var accentStyle = (Style)FindResource(destructivePrimary ? "DangerButton" : "AccentButton");
        var glassStyle = (Style)FindResource("GlassButton");

        Button MakeBtn(string text, Style style, MessageBoxResult res, bool isDefault = false, bool isCancel = false, bool addRightGap = false)
        {
            var b = new Button
            {
                Content = text,
                Style = style,
                MinWidth = 76,
                Height = 30,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 12,
                IsDefault = isDefault,
                IsCancel = isCancel,
                Margin = addRightGap ? new Thickness(0, 0, 8, 0) : new Thickness(0)
            };
            b.Click += (_, _) =>
            {
                Result = res;
                Close();
            };
            return b;
        }

        switch (buttons)
        {
            case MessageBoxButton.OK:
                _cancelResult = MessageBoxResult.OK;
                Result = MessageBoxResult.OK;
                ButtonsPanel.Children.Add(MakeBtn(primaryText ?? Loc.Get("Common.GotIt"), accentStyle, MessageBoxResult.OK, isDefault: true, isCancel: true));
                break;

            case MessageBoxButton.OKCancel:
                _cancelResult = MessageBoxResult.Cancel;
                Result = MessageBoxResult.Cancel;
                ButtonsPanel.Children.Add(MakeBtn(cancelText ?? Loc.Get("Common.Cancel"), glassStyle, MessageBoxResult.Cancel, isCancel: true, addRightGap: true));
                ButtonsPanel.Children.Add(MakeBtn(primaryText ?? Loc.Get("Common.Ok"), accentStyle, MessageBoxResult.OK, isDefault: true));
                break;

            case MessageBoxButton.YesNo:
                _cancelResult = MessageBoxResult.No;
                Result = MessageBoxResult.No;
                ButtonsPanel.Children.Add(MakeBtn(secondaryText ?? Loc.Get("Common.Cancel"), glassStyle, MessageBoxResult.No, isCancel: true, addRightGap: true));
                ButtonsPanel.Children.Add(MakeBtn(primaryText ?? Loc.Get("Common.Ok"), accentStyle, MessageBoxResult.Yes, isDefault: true));
                break;

            case MessageBoxButton.YesNoCancel:
                _cancelResult = MessageBoxResult.Cancel;
                Result = MessageBoxResult.Cancel;
                ButtonsPanel.Children.Add(MakeBtn(cancelText ?? Loc.Get("Common.Cancel"), glassStyle, MessageBoxResult.Cancel, isCancel: true, addRightGap: true));
                ButtonsPanel.Children.Add(MakeBtn(secondaryText ?? Loc.Get("Common.No"), glassStyle, MessageBoxResult.No, addRightGap: true));
                ButtonsPanel.Children.Add(MakeBtn(primaryText ?? Loc.Get("Common.Yes"), accentStyle, MessageBoxResult.Yes, isDefault: true));
                break;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed
            && Mouse.LeftButton == MouseButtonState.Pressed && e.ClickCount == 1)
            DragMove();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        Result = _cancelResult;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Result = _cancelResult;
            Close();
            e.Handled = true;
        }
    }
}
