# iPhone Photo Transfer

Copies every photo (and optionally video) from your iPhone to a folder on your external hard drive, no matter which DCIM subfolder (100APPLE, 101APPLE, ...) it lives in.

## What it does
- Finds your iPhone over USB and scans all DCIM subfolders in one pass
- Copies to a folder you choose, optionally sorted into `Year\Month`
- Skips files already copied (same name and size), so re-running only adds new photos
- Never overwrites: if a name clashes with a different file, it adds `_1`, `_2`, ...
- Writes each file as `.part` first and verifies the size before finalizing
- Cancel any time; the unfinished file is cleaned up

## Build and run (Windows)
1. Install the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
2. Open a terminal in this folder and run:

       dotnet run -c Release

   Or make a standalone exe:

       dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true

   The exe is in `bin\Release\net8.0-windows\win-x64\publish\`.

## Using it
1. Plug in the iPhone, unlock it, tap **Trust** (and **Allow** if asked to allow access to photos).
2. Plug in the external drive.
3. Open the app, pick the iPhone, choose a destination folder on the drive, press **Start transfer**.

## Notes
- Keep the phone unlocked during the transfer.
- iPhone shows HEIC photos and MOV videos; if "Transfer to Mac or PC" is set to "Automatic" in iPhone Settings > Photos, it may convert to JPG on copy. Choose "Keep Originals" to get the originals.
- Edited photos have a small `.AAE` sidecar file; that's off by default.
