using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using iPhonePhotoTransfer.Core;

namespace iPhonePhotoTransfer;

public sealed class MainWindow : Window
{
    private readonly IPhoneBackend _backend = PhoneBackends.CreateDefault();

    private readonly ComboBox _deviceBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _refreshBtn = new() { Content = "Refresh" };
    private readonly TextBox _destBox = new() { Watermark = "Folder on your external drive" };
    private readonly Button _browseBtn = new() { Content = "Browse…" };
    private readonly CalendarDatePicker _fromDate = new() { Watermark = "Any date", Width = 150 };
    private readonly CalendarDatePicker _toDate = new() { Watermark = "Any date", Width = 150 };
    private readonly Button _clearDatesBtn = new() { Content = "All dates" };
    private readonly CheckBox _videosCheck = new() { Content = "Include videos", IsChecked = true };
    private readonly CheckBox _sidecarCheck = new() { Content = "Include .AAE edit files", IsChecked = false };
    private readonly CheckBox _skipScreenshotsCheck = new() { Content = "Skip screenshots", IsChecked = false };
    private readonly CheckBox _byDateCheck = new() { Content = $"Organize into Year{Path.DirectorySeparatorChar}Month folders", IsChecked = true };
    private readonly Button _startBtn = new() { Content = "Start transfer" };
    private readonly Button _cancelBtn = new() { Content = "Cancel", IsEnabled = false };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, Height = 8 };
    private readonly TextBlock _status = new() { Text = "Plug in your iPhone, unlock it, and tap “Trust”.", TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Menlo, Consolas, DejaVu Sans Mono, monospace"), FontSize = 12
    };

    private CancellationTokenSource? _cts;

    public MainWindow()
    {
        Title = "iPhone Photo Transfer";
        MinWidth = 640;
        MinHeight = 480;
        Width = 760;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (typeof(MainWindow).Assembly.GetManifestResourceStream("AppIcon.png") is { } iconStream)
            Icon = new WindowIcon(iconStream);

        var root = new Grid
        {
            Margin = new Thickness(16),
            ColumnDefinitions = new ColumnDefinitions("90,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,*,Auto"),
            RowSpacing = 8,
            ColumnSpacing = 8
        };

        Place(root, Label("iPhone:"), 0, 0);
        Place(root, _deviceBox, 0, 1);
        Place(root, _refreshBtn, 0, 2);

        Place(root, Label("Save to:"), 1, 0);
        Place(root, _destBox, 1, 1);
        Place(root, _browseBtn, 1, 2);

        Place(root, Label("Taken:"), 2, 0);
        Place(root, new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Label("from"), _fromDate, Label("to"), _toDate, _clearDatesBtn }
        }, 2, 1, colSpan: 2);

        Place(root, new StackPanel { Children = { _videosCheck, _sidecarCheck, _skipScreenshotsCheck, _byDateCheck } }, 3, 1);
        Place(root, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _startBtn, _cancelBtn } }, 4, 1);
        Place(root, _progress, 5, 1);
        Place(root, _status, 6, 1);
        Place(root, _log, 7, 0, colSpan: 3);
        Place(root, new TextBlock
        {
            Text = "Already-copied files are skipped, so you can run this again any time to add only new photos.",
            Opacity = 0.6, TextWrapping = TextWrapping.Wrap
        }, 8, 0, colSpan: 3);

        Content = root;

        _refreshBtn.Click += async (_, _) => await LoadDevicesAsync();
        _browseBtn.Click += async (_, _) => await BrowseDestinationAsync();
        _startBtn.Click += async (_, _) => await StartAsync();
        _cancelBtn.Click += (_, _) => _cts?.Cancel();
        _clearDatesBtn.Click += (_, _) => _fromDate.SelectedDate = _toDate.SelectedDate = null;
        Opened += async (_, _) => await LoadDevicesAsync();
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private static void Place(Grid grid, Control c, int row, int col, int colSpan = 1)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
        Grid.SetColumnSpan(c, colSpan);
        grid.Children.Add(c);
    }

    // ---------- UI helpers ----------

    private async Task LoadDevicesAsync()
    {
        _refreshBtn.IsEnabled = false;
        _status.Text = "Looking for devices…";
        try
        {
            // Device discovery talks to USB and can take a moment; keep the UI responsive.
            var devices = await Task.Run(() => _backend.ListDevices());
            _deviceBox.ItemsSource = devices;
            _deviceBox.SelectedIndex = devices.Count > 0 ? 0 : -1;
            _status.Text = devices.Count == 0
                ? "No device found. Plug in your iPhone, unlock it, tap “Trust”, then press Refresh."
                : $"Found {devices.Count} device(s).";
        }
        catch (Exception ex)
        {
            _deviceBox.ItemsSource = null;
            _status.Text = "Could not list devices: " + ex.Message;
        }
        finally
        {
            _refreshBtn.IsEnabled = _cts == null;
        }
    }

    private async Task BrowseDestinationAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder on your external hard drive",
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            _destBox.Text = path;
    }

    private void Log(string msg) =>
        Dispatcher.UIThread.Post(() =>
        {
            _log.Text += msg + Environment.NewLine;
            _log.CaretIndex = _log.Text.Length;
        });

    private void SetBusy(bool busy)
    {
        _startBtn.IsEnabled = !busy;
        _cancelBtn.IsEnabled = busy;
        _deviceBox.IsEnabled = !busy;
        _refreshBtn.IsEnabled = !busy;
        _browseBtn.IsEnabled = !busy;
        _destBox.IsEnabled = !busy;
        _fromDate.IsEnabled = _toDate.IsEnabled = _clearDatesBtn.IsEnabled = !busy;
        _videosCheck.IsEnabled = _sidecarCheck.IsEnabled = _skipScreenshotsCheck.IsEnabled = _byDateCheck.IsEnabled = !busy;
    }

    // ---------- Transfer ----------

    private async Task StartAsync()
    {
        if (_deviceBox.SelectedItem is not PhoneDevice device)
        {
            _status.Text = "Select your iPhone first (press Refresh if it isn't listed).";
            return;
        }
        string dest = _destBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(dest))
        {
            _status.Text = "Choose a destination folder on your external drive.";
            return;
        }

        DateOnly? from = _fromDate.SelectedDate is { } f ? DateOnly.FromDateTime(f) : null;
        DateOnly? to = _toDate.SelectedDate is { } t ? DateOnly.FromDateTime(t) : null;
        if (from > to)
        {
            _status.Text = "The start date is after the end date.";
            return;
        }

        var options = new TransferOptions(dest, _videosCheck.IsChecked == true, _sidecarCheck.IsChecked == true, _byDateCheck.IsChecked == true, from, to,
            SkipScreenshots: _skipScreenshotsCheck.IsChecked == true);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _log.Text = "";
        _progress.Value = 0;
        SetBusy(true);

        // Progress<T> captures the UI SynchronizationContext, so reports land on the UI thread.
        var progress = new Progress<TransferProgress>(p =>
        {
            _status.Text = p.Status;
            _progress.Value = Math.Clamp(p.Percent, 0, 100);
        });

        try
        {
            var result = await Task.Run(() => PhotoTransfer.Run(_backend, device, options, progress, Log, ct), ct);
            string shots = result.Screenshots > 0 ? $", left out {result.Screenshots} screenshot(s)" : "";
            Finish($"Done. Copied {result.Copied}, skipped {result.Skipped} already copied{shots}, failed {result.Failed}.");
        }
        catch (OperationCanceledException)
        {
            Finish("Cancelled. Partial files were removed; run again to continue.");
        }
        catch (PhoneAccessException ex)
        {
            Finish(ex.Message);
        }
        catch (Exception ex)
        {
            Finish("Error: " + ex.Message);
            Log(ex.ToString());
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetBusy(false);
        }
    }

    private void Finish(string message)
    {
        // Post after any queued progress updates so the final message isn't overwritten.
        Dispatcher.UIThread.Post(() => _status.Text = message);
        Log(message);
    }
}
