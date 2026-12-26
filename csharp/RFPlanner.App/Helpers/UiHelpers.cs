using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RFPlanner.Core.Models;

namespace RFPlanner.App.Helpers;

/// <summary>
/// Shared UI utility helpers: frozen brushes, theme-safe resource resolution,
/// standardized MixerMode combo mapping, and invariant numeric parsing.
/// </summary>
public static class UiHelpers
{
    public static SolidColorBrush FreezeBrush(Color color)
    {
        var br = new SolidColorBrush(color);
        br.Freeze();
        return br;
    }

    public static SolidColorBrush FreezeBrush(byte r, byte g, byte b) =>
        FreezeBrush(Color.FromRgb(r, g, b));

    public static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b) =>
        FreezeBrush(Color.FromArgb(a, r, g, b));

    public static Brush ResolveBrush(FrameworkElement? fe, string resourceKey, Brush fallback)
    {
        if (fe != null && fe.TryFindResource(resourceKey) is Brush b)
            return b;
        if (Application.Current?.TryFindResource(resourceKey) is Brush appB)
            return appB;
        return fallback;
    }

    public static int MixerModeToIndex(MixerMode mode) => mode switch
    {
        MixerMode.LowSideDown => 1,
        MixerMode.UpConvert => 2,
        MixerMode.UpConvertDiff => 3,
        _ => 0
    };

    public static MixerMode IndexToMixerMode(int index) => index switch
    {
        1 => MixerMode.LowSideDown,
        2 => MixerMode.UpConvert,
        3 => MixerMode.UpConvertDiff,
        _ => MixerMode.HighSideDown
    };

    public static bool TryParseDouble(string? text, out double value)
    {
        value = 0.0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    /// <summary>
    /// Flushes any active DataGrid cell/row edit or focused TextBox/ComboBox input
    /// so LostKeyboardFocus / CellEditEnding handlers commit synchronously before Save, Close, or Export.
    /// </summary>
    public static void CommitFocusedUiEdits(Window? window)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is not DependencyObject focused)
            return;

        DependencyObject? cur = focused;
        while (cur != null)
        {
            if (cur is System.Windows.Controls.DataGrid dg)
            {
                dg.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true);
                dg.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
                break;
            }
            cur = (cur is Visual || cur is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(cur)
                : null) ?? LogicalTreeHelper.GetParent(cur);
        }

        if (focused is System.Windows.Controls.Primitives.TextBoxBase or System.Windows.Controls.ComboBox)
        {
            if (window != null)
                System.Windows.Input.FocusManager.SetFocusedElement(window, window);
            System.Windows.Input.Keyboard.ClearFocus();
        }
    }

    private sealed class PopupToggleGuardState
    {
        public bool SuppressNextClick;
        public long ClosedTickMs;
        public FrameworkElement? ActiveTrigger;
        public EventHandler? ClosedHandler;
        public MouseEventHandler? LeaveHandler;
    }

    private static readonly ConditionalWeakTable<Popup, PopupToggleGuardState> PopupGuards = new();

    /// <summary>
    /// Prevents a StaysOpen="False" Popup from immediately reopening when the user clicks its toggle trigger
    /// to dismiss it (since mouse-down dismisses the Popup before Button.Click fires on mouse-up).
    /// </summary>
    public static void AttachPopupToggleGuard(Popup popup, FrameworkElement trigger)
    {
        var state = PopupGuards.GetOrCreateValue(popup);
        if (state.ClosedHandler != null) popup.Closed -= state.ClosedHandler;
        if (state.ActiveTrigger != null && state.LeaveHandler != null)
            state.ActiveTrigger.MouseLeave -= state.LeaveHandler;

        state.ActiveTrigger = trigger;
        state.ClosedHandler = (_, _) =>
        {
            if (state.ActiveTrigger is not FrameworkElement fe) return;
            if (Mouse.LeftButton == MouseButtonState.Pressed && fe.ActualWidth > 0 && fe.ActualHeight > 0)
            {
                Point p = Mouse.GetPosition(fe);
                if (p.X >= 0 && p.Y >= 0 && p.X <= fe.ActualWidth && p.Y <= fe.ActualHeight)
                {
                    state.SuppressNextClick = true;
                    state.ClosedTickMs = Environment.TickCount64;
                    return;
                }
            }
            state.SuppressNextClick = false;
        };
        state.LeaveHandler = (_, _) => state.SuppressNextClick = false;

        popup.Closed += state.ClosedHandler;
        trigger.MouseLeave += state.LeaveHandler;
    }

    /// <summary>
    /// Call at the start of a Popup trigger's Click handler. Returns true when this click closed (or just dismissed)
    /// the popup so the caller should return without reopening it.
    /// </summary>
    public static bool ConsumePopupToggleClose(Popup popup, FrameworkElement trigger)
    {
        var state = PopupGuards.GetOrCreateValue(popup);
        state.ActiveTrigger = trigger;
        if (popup.IsOpen)
        {
            state.SuppressNextClick = false;
            popup.IsOpen = false;
            return true;
        }
        if (state.SuppressNextClick)
        {
            state.SuppressNextClick = false;
            if (Environment.TickCount64 - state.ClosedTickMs < 1500)
                return true;
        }
        return false;
    }
}
