using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Disposable off-screen workload. It never activates a window or touches another process.
internal static class Fixture
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateWindowExW(uint ex, string type, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

    public static int Main(string[] args)
    {
        if (args.Length != 1 || args[0] != "offscreen") return 1;
        using (var watchdog = new Timer(state => Environment.Exit(8), null, 25000, Timeout.Infinite))
        {
            byte[] allocation = new byte[66 * 1024 * 1024];
            for (int i = 0; i < allocation.Length; i += 4096) allocation[i] = 17;
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
            // One pixel, outside the desktop, WS_EX_NOACTIVATE, SW_SHOWNOACTIVATE.
            IntPtr window = CreateWindowExW(0x08000000, "STATIC", "QingXi fixture", 0x80000000,
                -28000, -28000, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero) return 3;
            ShowWindow(window, 4);
            if (!IsWindowVisible(window)) ShowWindow(window, 4);
            if (IsIconic(window) || !IsWindowVisible(window)) return 4;
            Console.WriteLine("ready");
            while (true)
            {
                string command = Console.ReadLine();
                if (String.IsNullOrEmpty(command) || command == "quit") break;
                if (command == "verify")
                {
                    for (int i = 0; i < allocation.Length; i += 4096) if (allocation[i] != 17) return 5;
                    Console.WriteLine("intact");
                }
            }
            DestroyWindow(window);
            GC.KeepAlive(allocation);
            return 0;
        }
    }
}
