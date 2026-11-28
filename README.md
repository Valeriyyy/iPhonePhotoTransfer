# iPhone Photo Transfer

Copies every photo (and optionally video) from your iPhone to a folder on your external hard drive, no matter which DCIM subfolder (100APPLE, 101APPLE, ...) it lives in. Runs on **Windows, macOS and Linux**.

## What it does
- Finds your iPhone over USB and scans all DCIM subfolders in one pass
- Copies to a folder you choose, optionally sorted into `Year/Month`
- Optionally copies only photos taken between a start and an end date (both days included; leave either empty for no limit)
- Optionally skips screenshots
- Skips files already copied (same name and size), so re-running only adds new photos
- Never overwrites: if a name clashes with a different file, it adds `_1`, `_2`, ...
- Writes each file as `.part` first and verifies the size before finalizing
- Cancel any time; the unfinished file is cleaned up

## Using it
1. Plug in the iPhone, unlock it, tap **Trust** (and **Allow** if asked to allow access to photos).
2. Plug in the external drive.
3. Open the app, pick the iPhone, choose a destination folder on the drive, press **Start transfer**.

---

## Building from source

### What you need

**On every OS:**
- The **.NET 11 SDK**: https://dotnet.microsoft.com/download/dotnet/11.0
  Check with `dotnet --list-sdks`; you need a line starting with `11.`. Older SDKs can't build this project.
- An internet connection the first time you build, so NuGet can download the packages (Avalonia for the UI, plus MediaDevices on Windows).

**To run the app on the machine you build on**, you also need the library that talks to the iPhone:

| OS | How the app reads the iPhone | Install |
|---|---|---|
| Windows 10/11 | Windows Portable Devices (the same as File Explorer) | nothing extra |
| macOS 14+ | [libimobiledevice](https://libimobiledevice.org) | `brew install libimobiledevice` (from [Homebrew](https://brew.sh)), or `sudo port install libimobiledevice` (MacPorts) |
| Linux | libimobiledevice and the `usbmuxd` service | Debian/Ubuntu: `sudo apt install libimobiledevice6 usbmuxd`<br>Fedora: `sudo dnf install libimobiledevice usbmuxd`<br>Arch: `sudo pacman -S libimobiledevice usbmuxd` |

Linux also needs the libraries the window is drawn with. Most desktop installs already have them; if the app fails to start, install `libx11-6 libice6 libsm6 libfontconfig1` (Debian/Ubuntu names).

You don't need these libraries just to *build*: the app loads them when it runs.

### Run it from source

Open a terminal in this folder:

```
dotnet run
```

The first run restores packages and compiles, which takes a minute; later runs are quicker. Building on Windows automatically includes the Windows device backend.

To check that the iPhone can be seen, without opening the window (macOS and Linux; on Windows the app has no console to print to):

```
dotnet run -- --list-devices
```

It prints the phone's name and ID, `No devices found.`, or what to install if libimobiledevice is missing.

### Make a standalone app to share

Pick the platform you want to build for:

| Build for | Command |
|---|---|
| Mac with Apple Silicon (M1 and newer) | `dotnet publish -c Release -r osx-arm64` |
| Intel Mac | `dotnet publish -c Release -r osx-x64` |
| Linux (x64) | `dotnet publish -c Release -r linux-x64` |
| Windows (x64) | `dotnet publish -c Release -r win-x64` |

The project file already sets up publishing, so no other flags are needed: .NET is bundled into the app (the people you share it with don't need .NET), unused code is trimmed away, and the result is compressed into a single file.

The output lands in `bin/Release/<framework>/<platform>/publish/`:

| Platform | You get | Size |
|---|---|---|
| macOS | `iPhone Photo Transfer.app`, plus `iPhonePhotoTransfer-osx-arm64.zip` (or `-osx-x64.zip`) to share | ~17 MB zip |
| Linux | one `iPhonePhotoTransfer` file | ~19 MB |
| Windows | one `iPhonePhotoTransfer.exe`, in `bin/Release/net11.0-windows/win-x64/publish/` | ~49 MB |

Notes on each platform:
- **macOS:** the publish step wraps the program in a `.app` (so it opens without a Terminal window and has its icon), signs it ad hoc and zips it with `ditto`. Signing and zipping use the built-in `codesign` and `ditto` tools, so **build Mac apps on a Mac**. Publishing for macOS on Windows or Linux still makes the `.app`, but unsigned, and Apple Silicon Macs refuse to open unsigned apps.
- **Windows:** you can build it on any OS. On macOS or Linux, add `-p:EnableWindowsTargeting=true`:
  ```
  dotnet publish -c Release -r win-x64 -p:EnableWindowsTargeting=true
  ```
  The Windows build isn't trimmed, which is why it's bigger: its device library uses COM interop, which trimming can break. A trimmed build (`-p:PublishTrimmed=true`, about 21 MB) compiles but hasn't been tested with a phone yet.
- **Linux:** you can build it on any OS. After copying the file to a Linux machine, run `chmod +x iPhonePhotoTransfer` once.

### What the people you share it with need

| | Windows | macOS | Linux |
|---|---|---|---|
| OS version | Windows 10 or 11 (x64) | macOS 14 or later, on the chip you built for | x64 desktop Linux |
| Extra install | nothing | libimobiledevice (see the table above) | libimobiledevice and usbmuxd (see the table above) |
| First launch | SmartScreen may warn about an unknown publisher: **More info** > **Run anyway** | macOS blocks apps not signed by a registered developer: open it once, then **System Settings > Privacy & Security > Open Anyway** | `chmod +x` the file once |

On macOS the device check also works on a published app:

```
"iPhone Photo Transfer.app/Contents/MacOS/iPhonePhotoTransfer" --list-devices
```

---

## Notes
- Keep the phone unlocked during the transfer.
- On Windows, if "Transfer to Mac or PC" is set to "Automatic" in iPhone Settings > Photos, HEIC/MOV may be converted to JPG on copy; choose "Keep Originals" to get the originals. On macOS and Linux the originals are always copied.
- Edited photos have a small `.AAE` sidecar file; that's off by default.
- "Skip screenshots" recognises screenshots by the "Screenshot" tag iOS writes into their metadata (only the first 64 KB of each new photo is read to check). Images saved from other apps or the web aren't tagged, so they are still copied.
- The date range and the `Year/Month` folders use the file's date on the phone (its creation date, or its modified date if that's missing), not the date stored inside the photo.
- Linux file systems can't store a file's creation date, so only the modified date is kept there.

## Code layout
- `Core/`: transfer logic, screenshot detection and the `IPhoneBackend` interface (no UI or OS code)
- `Devices/Wpd/`: Windows backend (compiled only into Windows builds)
- `Devices/Afc/`: macOS/Linux backend, a small binding to libimobiledevice
- `MainWindow.cs`, `Program.cs`: Avalonia UI
- `Assets/`: app icon (`AppIcon.ico` for the Windows exe, `AppIcon.png` for the window, `AppIcon-source.webp` is the original image)
- `Packaging/macOS/`: `Info.plist` and `AppIcon.icns` for the `.app` bundle
- `iPhonePhotoTransfer.csproj`: build and publish settings, including the step that makes the macOS `.app`
