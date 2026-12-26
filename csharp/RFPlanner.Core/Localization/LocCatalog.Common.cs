namespace RFPlanner.Core.Localization;

public static partial class Loc
{
    private static void RegisterCommonCatalog()
    {
        // Common dialog / action labels
        Register("Common.Ok", "确定", "OK");
        Register("Common.Cancel", "取消", "Cancel");
        Register("Common.Apply", "应用", "Apply");
        Register("Common.Close", "关闭", "Close");
        Register("Common.Save", "保存", "Save");
        Register("Common.DontSave", "不保存", "Don't Save");
        Register("Common.Reset", "重置", "Reset");
        Register("Common.Delete", "删除", "Delete");
        Register("Common.GotIt", "知道了", "OK");
        Register("Common.Yes", "是", "Yes");
        Register("Common.No", "否", "No");

        // Appearance & Language menu (endonyms preserved so users can always find their language)
        Register("Menu.Theme.SwitchToDark", "外观：切换深色模式", "Appearance: Switch to Dark Mode");
        Register("Menu.Theme.SwitchToLight", "外观：切换浅色模式", "Appearance: Switch to Light Mode");
        Register("Menu.Language", "语言 / Language", "Language / 语言");
        Register("Menu.Language.System", "跟随系统", "Follow System");
        Register("Menu.Language.ZhHans", "简体中文", "简体中文");
        Register("Menu.Language.En", "English", "English");

        Register("Lang.DisplayName.ZhHans", "简体中文", "Simplified Chinese");
        Register("Lang.DisplayName.En", "English", "English");
        Register("Status.LanguageChanged.System", "界面语言已切换为跟随系统（当前：{0}）", "UI language set to Follow System (active: {0})");
        Register("Status.LanguageChanged.Manual", "界面语言已切换为 {0}", "UI language switched to {0}");

        // Application-level errors
        Register("App.UnhandledError.Title", "RFPlanner 异常提示", "RFPlanner Error");
        Register("App.UnhandledError.Message",
            "操作出现异常（已写入 exports\\rfplanner_error.log）：\n{0}",
            "An unexpected error occurred (logged to exports\\rfplanner_error.log):\n{0}");
    }
}
