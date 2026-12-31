using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WindowSFix;

// Normal (not maximized) outer dimensions. Never store the iconic rectangle or
// the oversized frame Windows uses when maximized.
internal readonly record struct SavedWindow(int Width, int Height, bool Maximized)
{
    public bool IsValid() => Width is > 1 and <= 65535 && Height is > 1 and <= 65535;

    public SavedWindow Scaled(double factor) =>
        new((int)Math.Round(Width * factor), (int)Math.Round(Height * factor), Maximized);

    // Converting between display scales can move a size by a few pixels.
    public bool SameSize(SavedWindow other) =>
        Math.Abs(Width - other.Width) <= 4 && Math.Abs(Height - other.Height) <= 4;

    // Within a factor of two in each direction.
    public bool IsSimilar(SavedWindow other) =>
        Width <= 2 * other.Width && other.Width <= 2 * Width &&
        Height <= 2 * other.Height && other.Height <= 2 * Height;
}

// One kind of window: the size its app opens it at and the size the user chose.
// Both use pixels at 100% scale, so a window shows the same content on every
// display. An opening size of zero is unknown.
internal readonly record struct KnownWindow(
    int OpenedWidth, int OpenedHeight, int Width, int Height, bool Maximized)
{
    internal SavedWindow Opened => new(OpenedWidth, OpenedHeight, false);
    internal SavedWindow Chosen => new(Width, Height, Maximized);

    public static KnownWindow From(SavedWindow opened, SavedWindow chosen) =>
        new(opened.Width, opened.Height, chosen.Width, chosen.Height, chosen.Maximized);
}

// Many apps use one class for all their windows, so the class cannot tell a main
// window from a small dialog. The size at which the app opens them can.
internal sealed class WindowHistory
{
    private const int MaxKinds = 16;

    private readonly string path;
    private readonly Dictionary<string, List<KnownWindow>> apps = new();
    private bool needsWrite;

    // Version 1.1.0 stored one size per class, in physical pixels. Its opening
    // size is unknown, so it only raises the first-use limit of the same app.
    public WindowHistory(string path, double legacyScale = 1)
    {
        this.path = path;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1024 * 1024)
                return;

            using var saved = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (JsonProperty app in saved.RootElement.EnumerateObject())
            {
                if (app.Name.Length != 64)
                    continue;
                KnownWindow[] kinds = app.Value.ValueKind == JsonValueKind.Array
                    ? app.Value.Deserialize<KnownWindow[]>()!
                    : [KnownWindow.From(default, app.Value.Deserialize<SavedWindow>().Scaled(1 / legacyScale))];
                var valid = kinds.Where(kind => kind.Chosen.IsValid()).Take(MaxKinds).ToList();
                if (valid.Count > 0)
                    apps[app.Name] = valid;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException)
        {
            // An unavailable or damaged preferences file must not prevent startup.
        }
    }

    // The title is part of the identity only for dialogs, such as "Save as". The
    // title of a main window usually names a document and changes all the time.
    public static string Key(string process, string windowClass, string? dialogTitle = null)
    {
        // WinForms and WPF add process-specific suffixes to their class names.
        // Do not use window handles or process IDs as identity.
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
        if (dialogTitle != null)
            identity += "\0" + dialogTitle.Trim();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    // Returns null for an unknown kind of window. Entries are newest first: an app
    // that restores its own size opens at the last one, and that must not be
    // replaced by what an older entry says.
    public SavedWindow? Find(string key, SavedWindow opened, bool dialog = false)
    {
        if (!apps.TryGetValue(key, out var kinds))
            return null;
        foreach (KnownWindow kind in kinds)
        {
            if (kind.Chosen.SameSize(opened))
                return opened with { Maximized = kind.Maximized };
            if (kind.Opened.SameSize(opened))
                return kind.Chosen;
        }
        // The same dialog can open at another size, for example because Windows
        // fitted it to a smaller display. Its title already identifies it.
        if (dialog)
        {
            foreach (KnownWindow kind in kinds)
            {
                if (kind.Chosen.IsSimilar(opened) || kind.Opened.IsSimilar(opened))
                    return kind.Chosen;
            }
        }
        return null;
    }

    // The limit for an unknown kind of window. If the user already chose a larger
    // size or maximized a window in the same app, do not go below that.
    public SavedWindow Limit(string key)
    {
        var limit = new SavedWindow(WindowPlacement.MaxWidth, WindowPlacement.MaxHeight, false);
        if (!apps.TryGetValue(key, out var kinds))
            return limit;
        foreach (KnownWindow kind in kinds)
        {
            limit = new SavedWindow(Math.Max(limit.Width, kind.Width),
                Math.Max(limit.Height, kind.Height), limit.Maximized || kind.Maximized);
        }
        return limit;
    }

    public void Remember(string key, SavedWindow opened, SavedWindow chosen)
    {
        if (!chosen.IsValid())
            return;
        var latest = KnownWindow.From(opened, chosen);
        if (!apps.TryGetValue(key, out var kinds))
            apps[key] = kinds = new List<KnownWindow>();
        else if (!needsWrite && kinds[0] == latest)
            return;

        kinds.RemoveAll(kind => kind.Opened.SameSize(latest.Opened));
        kinds.Insert(0, latest);
        if (kinds.Count > MaxKinds)
            kinds.RemoveRange(MaxKinds, kinds.Count - MaxKinds);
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
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(apps));
            File.Move(temporary, path, overwrite: true);
            needsWrite = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Retry on the next change or at shutdown, e.g. in a read-only folder.
        }
    }
}
