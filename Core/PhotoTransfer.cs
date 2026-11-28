namespace iPhonePhotoTransfer.Core;

/// <param name="FromDate">Only copy files dated on or after this day. Null means no lower limit.</param>
/// <param name="ToDate">Only copy files dated on or before this day (the whole day counts). Null means no upper limit.</param>
/// <param name="SkipScreenshots">Leave out images that iOS marked as screenshots.</param>
public sealed record TransferOptions(
    string Destination, bool IncludeVideos, bool IncludeSidecars, bool OrganizeByDate,
    DateOnly? FromDate = null, DateOnly? ToDate = null, bool SkipScreenshots = false)
{
    public bool InDateRange(DateTime when)
    {
        var day = DateOnly.FromDateTime(when);
        return (FromDate is not { } from || day >= from) && (ToDate is not { } to || day <= to);
    }
}

/// <param name="Skipped">Files already in the destination.</param>
/// <param name="Screenshots">Screenshots left out because of <see cref="TransferOptions.SkipScreenshots"/>.</param>
public sealed record TransferResult(int Copied, int Skipped, int Failed, int Screenshots = 0);

public sealed record TransferProgress(string Status, int Percent);

/// <summary>Copies photos from a phone to a folder. Has no UI or OS dependencies.</summary>
public static class PhotoTransfer
{
    private static readonly HashSet<string> PhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".heic", ".jpg", ".jpeg", ".png", ".dng", ".gif", ".tiff", ".tif" };
    private static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mov", ".mp4", ".m4v" };
    // Sidecar files iPhones write next to edited photos / Live Photos.
    private static readonly HashSet<string> SidecarExt = new(StringComparer.OrdinalIgnoreCase)
        { ".aae" };

    public static TransferResult Run(
        IPhoneBackend backend, PhoneDevice device, TransferOptions options,
        IProgress<TransferProgress> progress, Action<string> log, CancellationToken ct)
    {
        if (options.FromDate is { } from && options.ToDate is { } to && from > to)
            throw new ArgumentException("The start date is after the end date.");

        string destRoot = options.Destination;
        Directory.CreateDirectory(destRoot);
        int copied = 0, skipped = 0, failed = 0, screenshots = 0;

        using var conn = backend.Connect(device);

        progress.Report(new("Scanning iPhone…", 0));
        log("Scanning DCIM …");
        var files = new List<PhoneFile>();
        int outOfRange = 0;
        foreach (var f in conn.EnumerateDcim(ct))
        {
            ct.ThrowIfCancellationRequested();
            string ext = Path.GetExtension(f.Name);
            if (!(PhotoExt.Contains(ext)
                  || (options.IncludeVideos && VideoExt.Contains(ext))
                  || (options.IncludeSidecars && SidecarExt.Contains(ext))))
                continue;
            if (!options.InDateRange(DateOf(f))) { outOfRange++; continue; }
            files.Add(f);
        }
        log(outOfRange > 0
            ? $"Found {files.Count} file(s) to consider ({outOfRange} outside the date range)."
            : $"Found {files.Count} file(s) to consider.");
        if (files.Count == 0) return new TransferResult(0, 0, 0);

        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var f = files[i];
            progress.Report(new($"({i + 1}/{files.Count}) {f.Name}", (int)(i * 100L / files.Count)));

            try
            {
                DateTime when = DateOf(f);
                string folder = options.OrganizeByDate
                    ? Path.Combine(destRoot, when.Year.ToString("0000"), when.Month.ToString("00"))
                    : destRoot;

                string? target = ChooseTarget(folder, f.Name, f.Length);
                if (target == null) { skipped++; continue; }

                // Checked only for files that would actually be copied, so re-runs don't re-read
                // every photo. Done before creating the folder so screenshot-only months leave no empty folder.
                if (options.SkipScreenshots && ScreenshotDetector.CanBeScreenshot(f.Name)
                    && ScreenshotDetector.IsScreenshot(conn.ReadStart(f, ScreenshotDetector.HeaderBytes)))
                {
                    screenshots++;
                    continue;
                }

                Directory.CreateDirectory(folder);

                string temp = target + ".part";
                try
                {
                    using (var fs = File.Create(temp))
                        conn.Download(f, fs, ct);
                    if (new FileInfo(temp).Length != f.Length)
                        throw new IOException("Size mismatch after copy.");
                    File.Move(temp, target);
                    SetTimestamps(target, when, f.Modified ?? when);
                    copied++;
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failed++;
                log($"FAILED {f.Path}: {ex.Message}");
            }
        }
        progress.Report(new("Finishing…", 100));
        if (screenshots > 0) log($"Left out {screenshots} screenshot(s).");
        return new TransferResult(copied, skipped, failed, screenshots);
    }

    /// <summary>The date used for both the date-range filter and the Year/Month folder.</summary>
    private static DateTime DateOf(PhoneFile f) => f.Created ?? f.Modified ?? DateTime.Now;

    private static void SetTimestamps(string path, DateTime created, DateTime modified)
    {
        // Linux file systems don't let you set a birth time; only try where it's supported.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            try { File.SetCreationTime(path, created); } catch { /* not fatal */ }
        }
        File.SetLastWriteTime(path, modified);
    }

    /// <summary>
    /// Returns the path to write to, or null if an identical file (same name and size) already exists.
    /// If the name exists with a different size (e.g. IMG_0001 reused after the counter rolled over),
    /// a numeric suffix is added so nothing is overwritten.
    /// </summary>
    public static string? ChooseTarget(string folder, string name, long size)
    {
        string path = Path.Combine(folder, name);
        if (!File.Exists(path)) return path;
        if (new FileInfo(path).Length == size) return null;

        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        for (int n = 1; n < 10000; n++)
        {
            string candidate = Path.Combine(folder, $"{stem}_{n}{ext}");
            if (!File.Exists(candidate)) return candidate;
            if (new FileInfo(candidate).Length == size) return null;
        }
        return null;
    }
}
