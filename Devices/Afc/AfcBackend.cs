using System.Runtime.InteropServices;
using iPhonePhotoTransfer.Core;
using static iPhonePhotoTransfer.Devices.Afc.LibIMobileDevice;

namespace iPhonePhotoTransfer.Devices.Afc;

/// <summary>
/// Reads the iPhone over USB using Apple's AFC protocol via libimobiledevice. Works on macOS and Linux
/// (and on Windows when Apple Mobile Device Support and imobiledevice.dll are present).
/// AFC is rooted at the phone's media partition, so DCIM is at "/DCIM".
/// </summary>
public sealed class AfcBackend : IPhoneBackend
{
    private const string Label = "iPhonePhotoTransfer";

    public IReadOnlyList<PhoneDevice> ListDevices()
    {
        Load();
        if (idevice_get_device_list(out var list, out _) != 0)
        {
            // Non-zero here almost always means usbmuxd isn't reachable (or simply no devices on some versions).
            return Array.Empty<PhoneDevice>();
        }
        List<string> udids;
        try { udids = ReadStringArray(list); }
        finally { idevice_device_list_free(list); }

        return udids.Distinct().Select(u => new PhoneDevice(u, DeviceName(u))).ToList();
    }

    private static string DeviceName(string udid)
    {
        if (idevice_new(out var dev, udid) != 0) return udid;
        try
        {
            // Plain client (no pairing) is enough to read the name.
            if (lockdownd_client_new(dev, out var lockdown, Label) != LockdownSuccess) return udid;
            try
            {
                if (lockdownd_get_device_name(lockdown, out var namePtr) != LockdownSuccess || namePtr == IntPtr.Zero)
                    return udid;
                string? name = Marshal.PtrToStringUTF8(namePtr);
                Marshal.FreeHGlobal(namePtr); // malloc'd by the library; FreeHGlobal is free() on Unix.
                return string.IsNullOrWhiteSpace(name) ? udid : name;
            }
            finally { lockdownd_client_free(lockdown); }
        }
        finally { idevice_free(dev); }
    }

    public IPhoneConnection Connect(PhoneDevice device)
    {
        Load();
        if (idevice_new(out var dev, device.Id) != 0)
            throw new PhoneAccessException("The iPhone was disconnected. Plug it back in and press Refresh.");

        IntPtr lockdown = IntPtr.Zero, service = IntPtr.Zero;
        try
        {
            int err = lockdownd_client_new_with_handshake(dev, out lockdown, Label);
            if (err != LockdownSuccess) throw new PhoneAccessException(PairingMessage(err));

            err = lockdownd_start_service(lockdown, AfcServiceName, out service);
            if (err != LockdownSuccess)
                throw new PhoneAccessException($"Couldn't open the iPhone's photo storage (lockdown error {err}). Unlock the iPhone and try again.");

            int afcErr = afc_client_new(dev, service, out var afc);
            if (afcErr != AfcSuccess)
                throw new PhoneAccessException($"Couldn't open the iPhone's photo storage (AFC error {afcErr}).");

            var conn = new AfcConnection(dev, afc);
            dev = IntPtr.Zero; // owned by the connection now
            return conn;
        }
        finally
        {
            if (service != IntPtr.Zero) lockdownd_service_descriptor_free(service);
            if (lockdown != IntPtr.Zero) lockdownd_client_free(lockdown);
            if (dev != IntPtr.Zero) idevice_free(dev);
        }
    }

    private static string PairingMessage(int err) => err switch
    {
        LockdownPasswordProtected => "The iPhone is locked. Unlock it and try again.",
        LockdownPairingDialogPending => "Tap “Trust” on the iPhone (enter your passcode if asked), then try again.",
        LockdownUserDeniedPairing => "“Don't Trust” was chosen on the iPhone. Unplug it, plug it back in, and tap “Trust”.",
        LockdownInvalidHostId => "The iPhone no longer trusts this computer. Unplug it, plug it back in, and tap “Trust”.",
        _ => $"Couldn't pair with the iPhone (lockdown error {err}). Unlock it, tap “Trust”, and try again."
    };

    private static void Load()
    {
        try { EnsureLoaded(); }
        catch (DllNotFoundException ex) { throw new PhoneAccessException(ex.Message, ex); }
    }
}

internal sealed class AfcConnection : IPhoneConnection
{
    private IntPtr _device;
    private IntPtr _afc;

    public AfcConnection(IntPtr device, IntPtr afc)
    {
        _device = device;
        _afc = afc;
    }

    public IEnumerable<PhoneFile> EnumerateDcim(CancellationToken ct)
    {
        if (GetInfo("/DCIM") is not { IsDirectory: true })
            throw new PhoneAccessException("Couldn't find the DCIM folder. Unlock the iPhone and tap “Trust”, then try again.");

        var pending = new Stack<string>();
        pending.Push("/DCIM");
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = pending.Pop();
            foreach (var name in ReadDirectory(dir))
            {
                if (name is "." or "..") continue;
                string path = dir + "/" + name;
                var info = GetInfo(path);
                if (info == null) continue;
                if (info.IsDirectory) pending.Push(path);
                else yield return new PhoneFile(path, name, info.Size, info.Created, info.Modified);
            }
        }
    }

    public unsafe void Download(PhoneFile file, Stream destination, CancellationToken ct)
    {
        int err = afc_file_open(_afc, file.Path, AfcFopenReadOnly, out ulong handle);
        if (err != AfcSuccess) throw new IOException($"Couldn't open file on iPhone (AFC error {err}).");
        try
        {
            var buffer = new byte[256 * 1024];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                uint read;
                fixed (byte* p = buffer)
                    err = afc_file_read(_afc, handle, p, (uint)buffer.Length, out read);
                if (err != AfcSuccess) throw new IOException($"Read from iPhone failed (AFC error {err}).");
                if (read == 0) break;
                destination.Write(buffer, 0, (int)read);
            }
        }
        finally
        {
            afc_file_close(_afc, handle);
        }
    }

    public unsafe byte[] ReadStart(PhoneFile file, int maxBytes)
    {
        int err = afc_file_open(_afc, file.Path, AfcFopenReadOnly, out ulong handle);
        if (err != AfcSuccess) throw new IOException($"Couldn't open file on iPhone (AFC error {err}).");
        try
        {
            var buffer = new byte[Math.Min(maxBytes, Math.Max(file.Length, 0))];
            int total = 0;
            while (total < buffer.Length)
            {
                uint read;
                fixed (byte* p = &buffer[total])
                    err = afc_file_read(_afc, handle, p, (uint)(buffer.Length - total), out read);
                if (err != AfcSuccess) throw new IOException($"Read from iPhone failed (AFC error {err}).");
                if (read == 0) break;
                total += (int)read;
            }
            return total == buffer.Length ? buffer : buffer[..total];
        }
        finally
        {
            afc_file_close(_afc, handle);
        }
    }

    private List<string> ReadDirectory(string path)
    {
        if (afc_read_directory(_afc, path, out var list) != AfcSuccess) return new List<string>();
        try { return ReadStringArray(list); }
        finally { afc_dictionary_free(list); }
    }

    private sealed record AfcInfo(bool IsDirectory, long Size, DateTime? Created, DateTime? Modified);

    private AfcInfo? GetInfo(string path)
    {
        if (afc_get_file_info(_afc, path, out var raw) != AfcSuccess || raw == IntPtr.Zero) return null;
        List<string> kv;
        try { kv = ReadStringArray(raw); }
        finally { afc_dictionary_free(raw); }

        // Flat list of key, value, key, value, ...
        var d = new Dictionary<string, string>();
        for (int i = 0; i + 1 < kv.Count; i += 2) d[kv[i]] = kv[i + 1];

        long.TryParse(d.GetValueOrDefault("st_size"), out long size);
        return new AfcInfo(
            d.GetValueOrDefault("st_ifmt") == "S_IFDIR",
            size,
            FromNanos(d.GetValueOrDefault("st_birthtime")),
            FromNanos(d.GetValueOrDefault("st_mtime")));
    }

    private static DateTime? FromNanos(string? value) =>
        long.TryParse(value, out long ns) && ns > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(ns / 1_000_000).LocalDateTime
            : null;

    public void Dispose()
    {
        if (_afc != IntPtr.Zero) { afc_client_free(_afc); _afc = IntPtr.Zero; }
        if (_device != IntPtr.Zero) { idevice_free(_device); _device = IntPtr.Zero; }
    }
}
