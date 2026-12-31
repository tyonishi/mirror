using Mirror.Desktop;

internal static class DisplayTextSelfTest
{
    internal static void Run()
    {
        var stable = new Version(1, 2, 3, 0);
        if (DisplayText.FormatVersion("1.2.3-alpha.2+abcdef", stable) != "1.2.3-alpha.2" ||
            DisplayText.FormatVersion("1.2.3", stable) != "1.2.3" ||
            DisplayText.FormatVersion(null, stable) != "1.2.3")
        {
            throw new InvalidOperationException("Version display mismatch.");
        }

        var stopped = DisplayText.Waiting(false, false, false, "Test");
        var ready = DisplayText.Waiting(true, true, false, "Test");
        if (stopped.Heading != "受信停止中" || !stopped.Second.Contains("受信開始") ||
            DisplayText.Waiting(false, true, false, "Test").Heading != "受信準備中" ||
            ready.Heading != "接続待機中" || !ready.Second.Contains("Test") ||
            DisplayText.Waiting(false, false, true, "Test").Heading != "受信開始に失敗")
        {
            throw new InvalidOperationException("Receiver display mismatch.");
        }
        Console.WriteLine("PASS: release version and receiver state labels");
    }
}
