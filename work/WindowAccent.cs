using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

// Mirror Windows' current-user preference. An application that draws its own
// title bar or sets its own DWM colors stays in control of those colors.
internal static class WindowAccent {
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM";
    const string ValueName = "ColorPrevalence";

    internal static bool? ReadEnabled() {
        try {
            object value = Registry.GetValue(Key, ValueName, 0);
            if (value == null || Equals(value, 0)) return false;
            if (Equals(value, 1)) return true;
            return null;
        } catch (UnauthorizedAccessException) { return null; }
          catch (SecurityException) { return null; }
          catch (IOException) { return null; }
    }

    internal static bool SetEnabled(bool enabled) {
        bool? current = ReadEnabled();
        if (!current.HasValue)
            throw new InvalidOperationException("请打开 Windows 设置 → 个性化 → 颜色，调整标题栏和窗口边框的强调色。");
        if (current.Value == enabled) return false;

        Registry.SetValue(Key, ValueName, enabled ? 1 : 0, RegistryValueKind.DWord);
        return true;
    }
}
