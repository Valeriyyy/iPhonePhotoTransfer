namespace iPhonePhotoTransfer.Core;

/// <summary>A phone that is plugged in. <see cref="Id"/> is backend-specific (a UDID or a WPD device id).</summary>
public sealed record PhoneDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A photo or video file on the phone.</summary>
/// <param name="Path">Backend-specific full path, passed back to <see cref="IPhoneConnection.Download"/>.</param>
public sealed record PhoneFile(string Path, string Name, long Length, DateTime? Created, DateTime? Modified);

/// <summary>A way of talking to iPhones on the current OS.</summary>
public interface IPhoneBackend
{
    IReadOnlyList<PhoneDevice> ListDevices();

    /// <summary>Opens the device. Throws <see cref="PhoneAccessException"/> with a user-facing message on failure.</summary>
    IPhoneConnection Connect(PhoneDevice device);
}

public interface IPhoneConnection : IDisposable
{
    /// <summary>Every file under the phone's DCIM folder, all subfolders included.</summary>
    IEnumerable<PhoneFile> EnumerateDcim(CancellationToken ct);

    void Download(PhoneFile file, Stream destination, CancellationToken ct);

    /// <summary>Reads up to <paramref name="maxBytes"/> from the start of the file (for checking metadata).</summary>
    byte[] ReadStart(PhoneFile file, int maxBytes);
}

/// <summary>An error whose message is meant to be shown to the user as-is.</summary>
public sealed class PhoneAccessException(string message, Exception? inner = null) : Exception(message, inner);

public static class PhoneBackends
{
    /// <summary>Picks the backend for this OS: Windows Portable Devices on Windows builds, libimobiledevice elsewhere.</summary>
    public static IPhoneBackend CreateDefault()
    {
#if WINDOWS
        return new Devices.Wpd.WpdBackend();
#else
        return new Devices.Afc.AfcBackend();
#endif
    }
}
