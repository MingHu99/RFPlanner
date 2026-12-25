using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Localization;

/// <summary>
/// WPF INotifyPropertyChanged binding source backing the {loc:Tr ...} markup extension.
/// Broadcasts indexer invalidation whenever AppLanguage.LanguageChanged fires so all
/// open windows, menus, tooltips, and controls re-localize live without restarting.
/// </summary>
public sealed class LocalizationSource : INotifyPropertyChanged
{
    public static LocalizationSource Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private LocalizationSource()
    {
        AppLanguage.LanguageChanged += _ => NotifyAllKeysChanged();
    }

    [IndexerName("Item")]
    public string this[string key] => Loc.Get(key);

    public void NotifyAllKeysChanged()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]")));
            return;
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}
