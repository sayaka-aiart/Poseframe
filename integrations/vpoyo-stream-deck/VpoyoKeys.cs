using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed class VpoyoKeys : IDisposable
{
    private const uint Activate = 0x0006, SetFocus = 0x0007, KillFocus = 0x0008;
    private const uint KeyDown = 0x0100, KeyUp = 0x0101;
    private readonly Dictionary<string, int> presses = new Dictionary<string, int>();
    private Target target;
    private bool delegatedFocus;

    public static int KeyCode(string key)
    {
        string name = key?.Trim().ToUpperInvariant();
        if (name?.Length == 1 && ((name[0] >= '0' && name[0] <= '9') || (name[0] >= 'A' && name[0] <= 'Z')))
            return name[0];
        if (name != null && name.Length > 1 && name[0] == 'F'
            && int.TryParse(name.Substring(1), out int number) && number >= 1 && number <= 24)
            return 0x70 + number - 1;
        throw new ArgumentException("Vpoyoのキーは 0〜9、A〜Z、F1〜F24 から選んでください。");
    }

    public void Down(string context, int code)
    {
        if (presses.ContainsKey(context)) return;
        if (target == null || !target.IsCurrent)
        {
            RestoreFocus();
            presses.Clear();
            target = Target.Find();
        }
        if (IsIconic(target.Root))
            throw new InvalidOperationException("Vpoyoの最小化を解除してください。ウィンドウは他のアプリの背面で使えます。");
        if (presses.ContainsValue(code))
        {
            presses.Add(context, code);
            return;
        }
        try
        {
            IntPtr foreground = GetForegroundWindow();
            if (!delegatedFocus && foreground != target.Root)
            {
                if (foreground == IntPtr.Zero) throw new InvalidOperationException("操作できるデスクトップが見つかりません。");
                // Chromium consumes the key through the top-level HWND after its renderer gets focus.
                // These messages go only to Vpoyo and do not change the desktop's foreground window.
                delegatedFocus = true;
                Post(target.Root, Activate, new IntPtr(1), foreground);
                Post(target.Renderer, SetFocus, foreground, IntPtr.Zero);
                Thread.Sleep(35);
            }
            SendKey(code, true);
            presses.Add(context, code);
        }
        catch
        {
            if (presses.Count == 0) RestoreFocus();
            throw;
        }
    }

    public void Up(string context)
    {
        if (!presses.TryGetValue(context, out int code)) return;
        presses.Remove(context);
        try
        {
            if (!presses.ContainsValue(code) && target.IsCurrent) SendKey(code, false);
        }
        finally
        {
            if (presses.Count == 0) RestoreFocus();
        }
    }

    public void Dispose()
    {
        foreach (string context in presses.Keys.ToArray())
        {
            try { Up(context); }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException) { }
        }
        RestoreFocus();
    }

    private void RestoreFocus()
    {
        bool restore = delegatedFocus && target != null && target.IsCurrent;
        delegatedFocus = false;
        IntPtr foreground = GetForegroundWindow();
        if (!restore || foreground == target.Root) return;
        PostMessage(target.Renderer, KillFocus, foreground, IntPtr.Zero);
        PostMessage(target.Root, Activate, IntPtr.Zero, foreground);
    }

    private void SendKey(int code, bool down)
    {
        if (!target.IsCurrent) throw new InvalidOperationException("Vpoyoのウィンドウが閉じました。");
        uint data = 1 | (MapVirtualKey((uint)code, 0) << 16);
        if (!down) data |= 0xc0000000;
        Post(target.Root, down ? KeyDown : KeyUp, new IntPtr(code), new IntPtr(unchecked((int)data)));
    }

    private static void Post(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (!PostMessage(window, message, wParam, lParam))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private sealed class Target
    {
        public readonly IntPtr Root, Renderer;
        private readonly uint processId;
        private Target(IntPtr root, IntPtr renderer, uint id) { Root = root; Renderer = renderer; processId = id; }

        public bool IsCurrent => GetWindowThreadProcessId(Root, out uint id) != 0 && id == processId
            && GetAncestor(Renderer, 2) == Root && IsVpoyoWindow(Root);

        public static Target Find()
        {
            var candidates = new List<Target>();
            foreach (var process in Process.GetProcessesByName("VPOYO"))
            {
                using (process)
                {
                    IntPtr root = process.MainWindowHandle;
                    if (root == IntPtr.Zero || !IsVpoyoWindow(root)) continue;
                    IntPtr renderer = IntPtr.Zero;
                    EnumChildWindows(root, (window, _) =>
                    {
                        var name = new StringBuilder(96);
                        GetClassName(window, name, name.Capacity);
                        if (name.ToString() != "Chrome_RenderWidgetHostHWND") return true;
                        renderer = window;
                        return false;
                    }, IntPtr.Zero);
                    if (renderer != IntPtr.Zero) candidates.Add(new Target(root, renderer, (uint)process.Id));
                }
            }
            if (candidates.Count != 1)
                throw new InvalidOperationException("Vpoyoのメインウィンドウを1つ開いてください。");
            return candidates[0];
        }

        private static bool IsVpoyoWindow(IntPtr window)
        {
            var title = new StringBuilder(80);
            GetWindowText(window, title, title.Capacity);
            return title.ToString().Equals("VPOYO", StringComparison.OrdinalIgnoreCase);
        }
    }

    private delegate bool WindowCallback(IntPtr window, IntPtr unused);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32")] private static extern bool EnumChildWindows(IntPtr window, WindowCallback callback, IntPtr unused);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    [DllImport("user32", SetLastError = true)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32")] private static extern uint MapVirtualKey(uint code, uint mapType);
}
