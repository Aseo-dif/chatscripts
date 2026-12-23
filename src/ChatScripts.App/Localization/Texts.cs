using ChatScripts.App.Native;
using ChatScripts.App.Services;
using ChatScripts.Core.Hotkeys;
using ChatScripts.Core.ImportExport;

namespace ChatScripts.App.Localization;

/// <summary>Человекочитаемые описания кодов ошибок и предупреждений.</summary>
public static class Texts
{
    public static string RegistrationError(int code) => code switch
    {
        NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED => Loc.Get("Hotkey_ErrorTaken"),
        _ => Loc.Format("Hotkey_ErrorCode", code),
    };

    public static string Issue(HotkeyIssue issue) => issue.Code switch
    {
        HotkeyIssueCode.Malformed => Loc.Get("Issue_Malformed"),
        HotkeyIssueCode.UnsupportedKey => Loc.Get("Issue_UnsupportedKey"),
        HotkeyIssueCode.ReservedBySystem => Loc.Get("Issue_ReservedBySystem"),
        HotkeyIssueCode.ReservedForDebugger => Loc.Get("Issue_ReservedForDebugger"),
        HotkeyIssueCode.EssentialKeyWithoutModifier => Loc.Get("Issue_EssentialKey"),
        HotkeyIssueCode.PasteShortcut => Loc.Get("Issue_PasteShortcut"),
        HotkeyIssueCode.TypingKeyWithoutModifier => Loc.Get("Issue_TypingKey"),
        HotkeyIssueCode.ShiftOnlyTypingKey => Loc.Get("Issue_ShiftOnly"),
        HotkeyIssueCode.AltGrConflict => Loc.Get("Issue_AltGr"),
        HotkeyIssueCode.ShiftNumPad => Loc.Get("Issue_ShiftNumPad"),
        HotkeyIssueCode.KnownShortcut => Loc.Format("Issue_KnownShortcut", Loc.Get("Shortcut_" + issue.Detail)),
        HotkeyIssueCode.WinKeyOftenReserved => Loc.Get("Issue_WinKey"),
        _ => issue.Code.ToString(),
    };

    public static string SaveError(SaveResult result) => result.Error switch
    {
        Services.SaveError.EmptyName => Loc.Get("Save_EmptyName"),
        Services.SaveError.NameTooLong => Loc.Get("Save_NameTooLong"),
        Services.SaveError.EmptyContent => Loc.Get("Save_EmptyContent"),
        Services.SaveError.ContentTooLong => Loc.Get("Save_ContentTooLong"),
        Services.SaveError.InvalidHotkey => Loc.Get("Save_InvalidHotkey"),
        Services.SaveError.DuplicateHotkey => result.ConflictingTemplate is { } c
            ? Loc.Format("Save_DuplicateHotkey", c.Name)
            : Loc.Get("Save_DuplicateHotkeyUnknown"),
        Services.SaveError.PaletteConflict => Loc.Get("Save_PaletteConflict"),
        Services.SaveError.RegistrationFailed => Loc.Format("Save_RegistrationFailed", RegistrationError(result.Win32Error)),
        Services.SaveError.NotFound => Loc.Get("Save_NotFound"),
        Services.SaveError.Database => Loc.Get("Save_Database"),
        _ => string.Empty,
    };

    public static string CategoryError(CategoryError error) => error switch
    {
        Services.CategoryError.EmptyName => Loc.Get("Category_EmptyName"),
        Services.CategoryError.NameTooLong => Loc.Get("Category_NameTooLong"),
        Services.CategoryError.DuplicateName => Loc.Get("Category_DuplicateName"),
        Services.CategoryError.Database => Loc.Get("Save_Database"),
        _ => string.Empty,
    };

    public static string ImportFormat(ImportFormatException ex) => ex.Error switch
    {
        ImportFormatError.FileEmpty => Loc.Get("Import_FileEmpty"),
        ImportFormatError.TooLarge => Loc.Get("Import_TooLarge"),
        ImportFormatError.NotJson => Loc.Get("Import_NotJson"),
        ImportFormatError.NotChatScriptsFile => Loc.Get("Import_NotOurFile"),
        ImportFormatError.UnsupportedVersion => Loc.Format("Import_UnsupportedVersion", ex.Detail),
        ImportFormatError.MissingTemplates => Loc.Get("Import_MissingTemplates"),
        _ => ex.Error.ToString(),
    };

    public static string InvalidReason(ImportInvalidReason reason) => Loc.Get("ImportInvalid_" + reason);
}
