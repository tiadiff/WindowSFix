using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WindowSFix;

// Normal (not maximized) outer dimensions in physical pixels. Never store the
// iconic rectangle or the oversized frame Windows uses when maximized.
internal readonly record struct SavedWindow(int Width, int Height, bool Maximized)
{
    public bool IsValid() => Width is > 1 and <= 65535 && Height is > 1 and <= 65535;
}

internal sealed class WindowHistory
{
    private readonly string path;
    private readonly Dictionary<string, SavedWindow> sizes = new();
    private bool needsWrite;

    public WindowHistory(string path)
    {
        this.path = path;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1024 * 1024)
                return;

            var saved = JsonSerializer.Deserialize<Dictionary<string, SavedWindow>>(File.ReadAllBytes(path));
            if (saved == null)
                return;
            foreach (var (key, value) in saved)
            {
                if (key.Length == 64 && value.IsValid())
                    sizes[key] = value;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unavailable or damaged preferences file must not prevent startup.
        }
    }

    public static string Key(string process, string windowClass)
    {
        // WinForms and WPF add process-specific suffixes to their class names.
        // Do not use document titles, window handles or process IDs as identity.
        if (windowClass.StartsWith("WindowsForms", StringComparison.OrdinalIgnoreCase))
        {
            int suffix = windowClass.IndexOf(".app.", StringComparison.OrdinalIgnoreCase);
            if (suffix >= 0)
                windowClass = windowClass[..suffix];
        }
        else if (windowClass.StartsWith("HwndWrapper[", StringComparison.OrdinalIgnoreCase))
        {
            windowClass = "HwndWrapper";
        }

        string identity = (process + "\0" + windowClass).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    public SavedWindow? Find(string? key) =>
        key != null && sizes.TryGetValue(key, out var value) ? value : null;

    public void Remember(string key, SavedWindow value)
    {
        if (!value.IsValid() || (!needsWrite && Find(key) == value))
            return;

        sizes[key] = value;
        needsWrite = true;
        Flush();
    }

    public void Flush()
    {
        if (!needsWrite)
            return;

        try
        {
            // Replace on the same volume. A failed write leaves the last complete
            // file intact and the new sizes available for the current session.
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(sizes));
            File.Move(temporary, path, overwrite: true);
            needsWrite = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Retry on the next close or at shutdown, e.g. in a read-only folder.
        }
    }
}
