using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RFPlanner.App.Helpers;
using static RFPlanner.Core.Localization.AppLanguage;

namespace RFPlanner.App.Views;

public partial class ShortcutsDialog : Window
{
    public ShortcutsDialog()
    {
        InitializeComponent();
        MicaBackdropHelper.ApplyModernDialogChrome(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Enter or Key.F1) { Close(); e.Handled = true; }
        };

        var groups = new (string Header, (string Key, string Desc)[] Items)[]
        {
            (Pick("工程与全局", "Project & Global"),
            [
                ("Ctrl + N", Pick("新建空白链路（从需求开始）", "New blank chain from requirements")),
                ("Ctrl + Shift + N", Pick("打开可视化预置模板画廊", "Open visual Template Gallery")),
                ("Ctrl + O / S / Shift+S", Pick("打开 / 保存 / 另存为工程", "Open / Save / Save As project")),
                ("Ctrl + Z / Y", Pick("撤销 / 重做", "Undo / Redo")),
                ("Ctrl + L", Pick("打开或关闭器件库抽屉（自动聚焦搜索）", "Toggle Component Library drawer (auto-focus search)")),
                ("Ctrl + B", Pick("折叠 / 展开左侧工作点栏", "Collapse / Expand left operating-point rail")),
                ("Ctrl + 1 ~ 9", Pick("快速切换 9 个主功能工作台（含验证决策中心）", "Jump across all 9 workspaces (incl. Verify & Trade)")),
                ("F1", Pick("打开快捷键速查", "Show Keyboard Shortcuts"))
            ]),
            (Pick("级联链路与器件编辑", "Cascade & Stage Editor"),
            [
                ("F2 / 双击卡片", Pick("编辑当前选中器件", "Edit selected stage")),
                ("Alt + ← / →", Pick("器件移动排序 / 编辑窗内切换上·下一级", "Reorder stage / Step Prev·Next inside Stage Editor")),
                ("Space", Pick("旁路 / 恢复当前选中器件", "Bypass / Restore selected stage")),
                ("Ctrl + D / Delete", Pick("复制 / 删除当前选中器件", "Duplicate / Delete selected stage")),
                ("Ctrl + Enter", Pick("在弹窗中快速保存修改", "Quick-save inside editor dialog"))
            ]),
            (Pick("原理框图与器件库", "Diagrams & Library"),
            [
                ("双击框图器件", Pick("详细原理框图中直接编辑对应级", "Edit stage directly from Detailed Block Diagram")),
                ("Ctrl + F", Pick("在器件库抽屉中聚焦搜索框", "Focus search box in Component Library"))
            ])
        };

        foreach (var (header, items) in groups)
        {
            var hdr = new TextBlock
            {
                Text = header,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, ListPanel.Children.Count == 0 ? 0 : 10, 0, 5)
            };
            hdr.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            ListPanel.Children.Add(hdr);

            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 6, 10, 6)
            };
            card.SetResourceReference(Border.BackgroundProperty, "GlassCardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "HairlineBrush");
            var sp = new StackPanel();
            foreach (var (k, desc) in items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var kbd = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(7, 1.5, 7, 1.5),
                    MinWidth = 112
                };
                kbd.SetResourceReference(Border.BackgroundProperty, "GlassSubtleBrush");
                kbd.SetResourceReference(Border.BorderBrushProperty, "HairlineStrongBrush");
                var kTb = new TextBlock
                {
                    Text = k,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                kTb.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
                kbd.Child = kTb;
                DockPanel.SetDock(kbd, Dock.Left);
                row.Children.Add(kbd);

                var dTb = new TextBlock
                {
                    Text = desc,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0),
                    TextWrapping = TextWrapping.Wrap
                };
                dTb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
                row.Children.Add(dTb);
                sp.Children.Add(row);
            }
            card.Child = sp;
            ListPanel.Children.Add(card);
        }
    }

    private void Close_Click(object s, RoutedEventArgs e) => Close();
}
