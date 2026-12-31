using Microsoft.Win32;

namespace Mirror.Desktop;

// 展開先の EXE を現在の Windows ユーザーだけに登録する。設定の読み取りでは変更しない。
internal static class LoginStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "tyonishi.Mirror.Desktop";

    internal static string Command(string exe)
    {
        string command = $"\"{exe}\" --login";
        if (!Path.IsPathFullyQualified(exe) || exe.Contains('"') || command.Length > 259)
            throw new ArgumentException("Invalid startup path.");
        return command;
    }

    internal static bool? Current()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(ValueName) as string, Command(Environment.ProcessPath!),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
    }

    internal static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            return Write(key, Environment.ProcessPath!, enabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return false;
        }
    }

    internal static bool Write(RegistryKey key, string path, bool enabled)
    {
        string command = Command(path);
        var current = key.GetValue(ValueName);
        if (enabled)
        {
            if (current is not null && (current is not string old ||
                !old.EndsWith("\\Mirror.Desktop.exe\" --login", StringComparison.OrdinalIgnoreCase))) return false;
            key.SetValue(ValueName, command, RegistryValueKind.String);
        }
        else if (string.Equals(current as string, command, StringComparison.OrdinalIgnoreCase))
        {
            key.DeleteValue(ValueName, false);
        }
        else if (current is not null) return false;
        return true;
    }
}
