using Microsoft.Win32;
using Mirror.Desktop;
using Mirror.Probe;

internal static class StartupSelfTest
{
    internal static void Run()
    {
        var policy = new ConnectionPolicy();
        if (policy.NeedsTray || !(policy with { StartInTray = true }).NeedsTray ||
            !(policy with { TrayAfterDisconnect = true }).NeedsTray)
            throw new InvalidDataException("Invalid tray defaults.");

        // 実際の Run キーには触れず、使い捨てのテストキーで登録と解除を検証する。
        string path = @"Software\Mirror.Tests." + Guid.NewGuid().ToString("N");
        const string exe = @"C:\Test Folder\Mirror.Desktop.exe";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue("Unrelated", "keep");
            if (!LoginStartup.Write(key, exe, true) ||
                key.GetValue(LoginStartup.ValueName) as string != $"\"{exe}\" --login" ||
                LoginStartup.Write(key, @"C:\Other\Mirror.Desktop.exe", false) ||
                !LoginStartup.Write(key, exe, false) || key.GetValue(LoginStartup.ValueName) is not null ||
                key.GetValue("Unrelated") as string != "keep")
                throw new InvalidDataException("Login registration failed.");
            key.SetValue(LoginStartup.ValueName, "Other");
            if (LoginStartup.Write(key, exe, true)) throw new InvalidDataException("Unrelated command replaced.");
        }
        finally { Registry.CurrentUser.DeleteSubKey(path, false); }
        Console.WriteLine("PASS: login startup opt-in, quoting, isolated registration and removal");
    }
}
