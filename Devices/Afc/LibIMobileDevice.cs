using System.Reflection;
using System.Runtime.InteropServices;

namespace iPhonePhotoTransfer.Devices.Afc;

/// <summary>
/// Minimal P/Invoke binding to libimobiledevice (https://libimobiledevice.org): just enough to
/// list devices, pair through lockdownd, and read files over AFC (the phone's media partition).
/// </summary>
internal static class LibIMobileDevice
{
    private const string Lib = "imobiledevice-1.0";

    public const int LockdownSuccess = 0;
    public const int LockdownPasswordProtected = -17;
    public const int LockdownUserDeniedPairing = -18;
    public const int LockdownPairingDialogPending = -19;
    public const int LockdownInvalidHostId = -21;

    public const int AfcSuccess = 0;
    public const int AfcObjectNotFound = 8;
    public const int AfcFopenReadOnly = 1;

    public const string AfcServiceName = "com.apple.afc";

    private static readonly object InitLock = new();
    private static bool _initialized;

    /// <summary>
    /// Registers a resolver that looks in the usual install locations (Homebrew, MacPorts, distro packages),
    /// then loads the library once so a missing install is reported up front with install instructions.
    /// </summary>
    public static void EnsureLoaded()
    {
        lock (InitLock)
        {
            if (_initialized) return;
            NativeLibrary.SetDllImportResolver(typeof(LibIMobileDevice).Assembly, Resolve);
            if (Resolve(Lib, typeof(LibIMobileDevice).Assembly, null) == IntPtr.Zero)
                throw new DllNotFoundException(MissingLibraryMessage());
            _initialized = true;
        }
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        foreach (var candidate in Candidates())
            if (NativeLibrary.TryLoad(candidate, out var handle)) return handle;
        return IntPtr.Zero;
    }

    private static IEnumerable<string> Candidates()
    {
        string appDir = AppContext.BaseDirectory;
        if (OperatingSystem.IsMacOS())
        {
            foreach (var dir in new[] { appDir, "/opt/homebrew/lib", "/usr/local/lib", "/opt/local/lib" })
            {
                yield return Path.Combine(dir, "libimobiledevice-1.0.6.dylib");
                yield return Path.Combine(dir, "libimobiledevice-1.0.dylib");
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            yield return Path.Combine(appDir, "libimobiledevice-1.0.so.6");
            // Bare names go through the normal ld.so search (ldconfig cache, LD_LIBRARY_PATH).
            yield return "libimobiledevice-1.0.so.6";
            yield return "libimobiledevice-1.0.so";
        }
        else
        {
            yield return Path.Combine(appDir, "imobiledevice.dll");
            yield return "imobiledevice.dll";
        }
    }

    public static string MissingLibraryMessage() =>
        OperatingSystem.IsMacOS()
            ? "libimobiledevice is not installed. Install it with:  brew install libimobiledevice"
            : OperatingSystem.IsLinux()
                ? "libimobiledevice is not installed. Install it with your package manager, e.g.:  sudo apt install libimobiledevice6 usbmuxd"
                : "libimobiledevice (imobiledevice.dll) was not found next to the app.";

    // ---- device discovery ----
    [DllImport(Lib)] public static extern int idevice_get_device_list(out IntPtr devices, out int count);
    [DllImport(Lib)] public static extern int idevice_device_list_free(IntPtr devices);
    [DllImport(Lib)] public static extern int idevice_new(out IntPtr device, [MarshalAs(UnmanagedType.LPUTF8Str)] string udid);
    [DllImport(Lib)] public static extern int idevice_free(IntPtr device);

    // ---- lockdownd ----
    [DllImport(Lib)] public static extern int lockdownd_client_new(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Lib)] public static extern int lockdownd_client_new_with_handshake(IntPtr device, out IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);
    [DllImport(Lib)] public static extern int lockdownd_client_free(IntPtr client);
    [DllImport(Lib)] public static extern int lockdownd_get_device_name(IntPtr client, out IntPtr name);
    [DllImport(Lib)] public static extern int lockdownd_start_service(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string identifier, out IntPtr service);
    [DllImport(Lib)] public static extern int lockdownd_service_descriptor_free(IntPtr service);

    // ---- AFC ----
    [DllImport(Lib)] public static extern int afc_client_new(IntPtr device, IntPtr service, out IntPtr client);
    [DllImport(Lib)] public static extern int afc_client_free(IntPtr client);
    [DllImport(Lib)] public static extern int afc_read_directory(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr list);
    [DllImport(Lib)] public static extern int afc_get_file_info(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr info);
    [DllImport(Lib)] public static extern int afc_dictionary_free(IntPtr dictionary);
    [DllImport(Lib)] public static extern int afc_file_open(IntPtr client, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode, out ulong handle);
    [DllImport(Lib)] public static extern int afc_file_close(IntPtr client, ulong handle);
    [DllImport(Lib)] public static extern unsafe int afc_file_read(IntPtr client, ulong handle, byte* data, uint length, out uint bytesRead);

    /// <summary>Reads a NULL-terminated char** into strings (does not free it).</summary>
    public static List<string> ReadStringArray(IntPtr array)
    {
        var result = new List<string>();
        if (array == IntPtr.Zero) return result;
        for (int i = 0; ; i++)
        {
            IntPtr p = Marshal.ReadIntPtr(array, i * IntPtr.Size);
            if (p == IntPtr.Zero) break;
            result.Add(Marshal.PtrToStringUTF8(p) ?? "");
        }
        return result;
    }
}
