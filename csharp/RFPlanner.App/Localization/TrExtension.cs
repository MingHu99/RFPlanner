using System.Windows.Data;
using System.Windows.Markup;
using RFPlanner.Core.Localization;

namespace RFPlanner.App.Localization;

/// <summary>
/// XAML markup extension for live bilingual localization:
///   Text="{loc:Tr Menu.Language}"
///   Header="{loc:Tr Menu.Language.System}"
/// Binds OneWay to LocalizationSource.Instance[Key], working cleanly in visual trees,
/// detached ContextMenus, Popups, ToolTips, DataTemplates, and Style Setters.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension() { }

    public TrExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
            return "";
        if (serviceProvider == null)
            return Loc.Get(Key);

        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationSource.Instance,
            Mode = BindingMode.OneWay
        };
        return binding.ProvideValue(serviceProvider);
    }
}
