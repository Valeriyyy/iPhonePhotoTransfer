#if WINDOWS
using iPhonePhotoTransfer.Core;
using MediaDevices;

namespace iPhonePhotoTransfer.Devices.Wpd;

/// <summary>
/// Reads the iPhone through Windows Portable Devices (the same route File Explorer uses).
/// Needs no extra software on Windows. Only compiled into Windows builds.
/// </summary>
public sealed class WpdBackend : IPhoneBackend
{
    public IReadOnlyList<PhoneDevice> ListDevices() =>
        MediaDevice.GetDevices().Select(d => new PhoneDevice(d.DeviceId, SafeName(d))).ToList();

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

    public IPhoneConnection Connect(PhoneDevice device)
    {
        var d = MediaDevice.GetDevices().FirstOrDefault(x => x.DeviceId == device.Id)
            ?? throw new PhoneAccessException("The iPhone was disconnected. Plug it back in and press Refresh.");
        d.Connect();
        return new WpdConnection(d);
    }
}

internal sealed class WpdConnection(MediaDevice device) : IPhoneConnection
{
    public IEnumerable<PhoneFile> EnumerateDcim(CancellationToken ct)
    {
        var dcim = FindDcim()
            ?? throw new PhoneAccessException("Couldn't find the DCIM folder. Unlock the iPhone and tap “Trust”, then try again.");
        foreach (var f in dcim.EnumerateFiles("*.*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            yield return new PhoneFile(f.FullName, f.Name, (long)f.Length, f.CreationTime, f.LastWriteTime);
        }
    }

    public void Download(PhoneFile file, Stream destination, CancellationToken ct) =>
        device.DownloadFile(file.Path, destination);

    public byte[] ReadStart(PhoneFile file, int maxBytes)
    {
        using var stream = device.GetFileInfo(file.Path).OpenRead();
        var buffer = new byte[Math.Min(maxBytes, Math.Max(file.Length, 0))];
        int total = 0, read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            total += read;
        return total == buffer.Length ? buffer : buffer[..total];
    }

    private MediaDirectoryInfo? FindDcim()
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

    public void Dispose()
    {
        try { device.Disconnect(); } catch { /* ignore */ }
    }
}
#endif
