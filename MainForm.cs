using MediaDevices;

namespace iPhonePhotoTransfer;

public sealed class MainForm : Form
{
    private static readonly HashSet<string> PhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".heic", ".jpg", ".jpeg", ".png", ".dng", ".gif", ".tiff", ".tif" };
    private static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mov", ".mp4", ".m4v" };
    // Sidecar files iPhones write next to edited photos / Live Photos.
    private static readonly HashSet<string> SidecarExt = new(StringComparer.OrdinalIgnoreCase)
        { ".aae" };

    private readonly ComboBox _deviceBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button _refreshBtn = new() { Text = "Refresh", AutoSize = true };
    private readonly TextBox _destBox = new() { Dock = DockStyle.Fill };
    private readonly Button _browseBtn = new() { Text = "Browse…", AutoSize = true };
    private readonly CheckBox _videosCheck = new() { Text = "Include videos", Checked = true, AutoSize = true };
    private readonly CheckBox _sidecarCheck = new() { Text = "Include .AAE edit files", Checked = false, AutoSize = true };
    private readonly CheckBox _byDateCheck = new() { Text = "Organize into Year\\Month folders", Checked = true, AutoSize = true };
    private readonly Button _startBtn = new() { Text = "Start transfer", AutoSize = true };
    private readonly Button _cancelBtn = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100 };
    private readonly Label _status = new() { Text = "Plug in your iPhone, unlock it, and tap “Trust”.", Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f) };

    private CancellationTokenSource? _cts;

    public MainForm()
    {
        Text = "iPhone Photo Transfer";
        MinimumSize = new Size(640, 480);
        Size = new Size(760, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 3, RowCount = 8
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // log
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(new Label { Text = "iPhone:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 8) }, 0, 0);
        root.Controls.Add(_deviceBox, 1, 0);
        root.Controls.Add(_refreshBtn, 2, 0);

        root.Controls.Add(new Label { Text = "Save to:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 8) }, 0, 1);
        root.Controls.Add(_destBox, 1, 1);
        root.Controls.Add(_browseBtn, 2, 1);

        var opts = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        opts.Controls.AddRange(new Control[] { _videosCheck, _sidecarCheck, _byDateCheck });
        root.Controls.Add(opts, 1, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.AddRange(new Control[] { _startBtn, _cancelBtn });
        root.Controls.Add(buttons, 1, 3);

        root.Controls.Add(_progress, 1, 4);
        root.Controls.Add(_status, 1, 5);
        root.Controls.Add(_log, 0, 6);
        root.SetColumnSpan(_log, 3);

        var hint = new Label
        {
            Text = "Already-copied files are skipped, so you can run this again any time to add only new photos.",
            AutoSize = true, ForeColor = SystemColors.GrayText
        };
        root.Controls.Add(hint, 0, 7);
        root.SetColumnSpan(hint, 3);

        Controls.Add(root);

        _refreshBtn.Click += (_, _) => LoadDevices();
        _browseBtn.Click += (_, _) => BrowseDestination();
        _startBtn.Click += async (_, _) => await StartAsync();
        _cancelBtn.Click += (_, _) => _cts?.Cancel();
        Shown += (_, _) => LoadDevices();
    }

    // ---------- UI helpers ----------

    private void LoadDevices()
    {
        _deviceBox.Items.Clear();
        try
        {
            var devices = MediaDevice.GetDevices().ToList();
            foreach (var d in devices)
            {
                string name = SafeName(d);
                _deviceBox.Items.Add(new DeviceItem(d, name));
            }
            if (_deviceBox.Items.Count > 0) _deviceBox.SelectedIndex = 0;
            _status.Text = devices.Count == 0
                ? "No device found. Plug in your iPhone, unlock it, tap “Trust”, then press Refresh."
                : $"Found {devices.Count} device(s).";
        }
        catch (Exception ex)
        {
            _status.Text = "Could not list devices: " + ex.Message;
        }
    }

    private static string SafeName(MediaDevice d)
    {
        try
        {
            d.Connect();
            string n = string.IsNullOrWhiteSpace(d.FriendlyName) ? d.Description : d.FriendlyName;
            d.Disconnect();
            return string.IsNullOrWhiteSpace(n) ? "Unknown device" : n;
        }
        catch
        {
            return string.IsNullOrWhiteSpace(d.Description) ? "Unknown device" : d.Description;
        }
    }

    private void BrowseDestination()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Choose a folder on your external hard drive",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) _destBox.Text = dlg.SelectedPath;
    }

    private void Log(string msg)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(msg)); return; }
        _log.AppendText(msg + Environment.NewLine);
    }

    private void SetBusy(bool busy)
    {
        _startBtn.Enabled = !busy;
        _cancelBtn.Enabled = busy;
        _deviceBox.Enabled = !busy;
        _refreshBtn.Enabled = !busy;
        _browseBtn.Enabled = !busy;
        _destBox.Enabled = !busy;
        _videosCheck.Enabled = _sidecarCheck.Enabled = _byDateCheck.Enabled = !busy;
    }

    // ---------- Transfer ----------

    private async Task StartAsync()
    {
        if (_deviceBox.SelectedItem is not DeviceItem item)
        {
            MessageBox.Show(this, "Select your iPhone first (press Refresh if it isn't listed).", Text);
            return;
        }
        string dest = _destBox.Text.Trim();
        if (string.IsNullOrEmpty(dest))
        {
            MessageBox.Show(this, "Choose a destination folder on your external drive.", Text);
            return;
        }

        bool videos = _videosCheck.Checked, sidecars = _sidecarCheck.Checked, byDate = _byDateCheck.Checked;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _log.Clear();
        _progress.Value = 0;
        SetBusy(true);

        try
        {
            var result = await Task.Run(() => Transfer(item.Device, dest, videos, sidecars, byDate, ct), ct);
            _status.Text = $"Done. Copied {result.Copied}, skipped {result.Skipped}, failed {result.Failed}.";
            Log(_status.Text);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Cancelled. Partial files were removed; run again to continue.";
            Log(_status.Text);
        }
        catch (Exception ex)
        {
            _status.Text = "Error: " + ex.Message;
            Log(ex.ToString());
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private record TransferResult(int Copied, int Skipped, int Failed);

    private TransferResult Transfer(MediaDevice device, string destRoot, bool videos, bool sidecars, bool byDate, CancellationToken ct)
    {
        Directory.CreateDirectory(destRoot);
        int copied = 0, skipped = 0, failed = 0;

        device.Connect();
        try
        {
            Report("Scanning iPhone…", 0);
            var files = new List<MediaFileInfo>();
            var dcim = FindDcim(device);
            if (dcim == null)
                throw new InvalidOperationException("Couldn't find the DCIM folder. Unlock the iPhone and tap “Trust”, then try again.");

            Log($"Scanning {dcim} …");
            foreach (var f in dcim.EnumerateFiles("*.*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                string ext = Path.GetExtension(f.Name);
                if (PhotoExt.Contains(ext) || (videos && VideoExt.Contains(ext)) || (sidecars && SidecarExt.Contains(ext)))
                    files.Add(f);
            }
            Log($"Found {files.Count} file(s) to consider.");
            if (files.Count == 0) return new TransferResult(0, 0, 0);

            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var f = files[i];
                Report($"({i + 1}/{files.Count}) {f.Name}", (int)((i * 100L) / files.Count));

                try
                {
                    DateTime when = f.CreationTime ?? f.LastWriteTime ?? DateTime.Now;
                    string folder = byDate
                        ? Path.Combine(destRoot, when.Year.ToString("0000"), when.Month.ToString("00"))
                        : destRoot;
                    Directory.CreateDirectory(folder);

                    string? target = ChooseTarget(folder, f.Name, (long)f.Length);
                    if (target == null) { skipped++; continue; }

                    string temp = target + ".part";
                    try
                    {
                        using (var fs = File.Create(temp))
                            device.DownloadFile(f.FullName, fs);
                        if (new FileInfo(temp).Length != (long)f.Length)
                            throw new IOException("Size mismatch after copy.");
                        File.Move(temp, target);
                        File.SetCreationTime(target, when);
                        File.SetLastWriteTime(target, f.LastWriteTime ?? when);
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
                    Log($"FAILED {f.FullName}: {ex.Message}");
                }
            }
            Report("Finishing…", 100);
        }
        finally
        {
            try { device.Disconnect(); } catch { /* ignore */ }
        }
        return new TransferResult(copied, skipped, failed);
    }

    /// <summary>
    /// Returns the path to write to, or null if an identical file (same name and size) already exists.
    /// If the name exists with a different size (e.g. IMG_0001 reused after the counter rolled over),
    /// a numeric suffix is added so nothing is overwritten.
    /// </summary>
    private static string? ChooseTarget(string folder, string name, long size)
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

    private static MediaDirectoryInfo? FindDcim(MediaDevice device)
    {
        // iPhones expose "Internal Storage\DCIM"; other devices may differ slightly.
        foreach (var path in new[] { @"\Internal Storage\DCIM", @"\DCIM" })
        {
            try
            {
                var d = device.GetDirectoryInfo(path);
                if (d != null) return d;
            }
            catch { /* try next */ }
        }
        try
        {
            foreach (var root in device.GetRootDirectory().EnumerateDirectories())
            {
                try
                {
                    var d = device.GetDirectoryInfo(root.FullName + @"\DCIM");
                    if (d != null) return d;
                }
                catch { /* keep looking */ }
            }
        }
        catch { /* fall through */ }
        return null;
    }

    private void Report(string text, int percent)
    {
        if (InvokeRequired) { BeginInvoke(() => Report(text, percent)); return; }
        _status.Text = text;
        _progress.Value = Math.Clamp(percent, 0, 100);
    }

    private sealed record DeviceItem(MediaDevice Device, string Name)
    {
        public override string ToString() => Name;
    }
}
