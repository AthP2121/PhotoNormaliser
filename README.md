# Photo Normaliser

A small Windows desktop app that takes a batch of photos — of any common
format and any size — and turns them into a consistent set of JPGs or PNGs
that each fit under a file size you choose.

Point it at a folder of phone photos, screenshots, or scans, pick a target
size like "2 MB", and it converts and compresses everything to fit, without
you having to touch each file by hand.

![Screenshot of Photo Normaliser](docs/screenshot.png)

## Features

- **Add photos your way** — pick individual files, pick a whole folder
  (optionally including subfolders), or just drag and drop onto the window.
- **Converts anything into JPG or PNG** — including HEIC/HEIF, WEBP, BMP,
  TIFF and GIF. EXIF rotation is respected, so photos come out the right
  way up.
- **Hits a target file size** — set it with the slider or type an exact
  value (e.g. `500 KB` or `2 MB`). The app searches for the highest JPEG
  quality / PNG color depth that fits, and only downscales the image
  resolution as a last resort if compression alone can't get there.
- **Never touches your originals** — output is written to a `Normalised`
  subfolder next to the source files (name configurable), with automatic
  renaming if two files would otherwise collide.
- **Fast** — processes your batch in parallel across CPU cores, with live
  per-file progress and status.
- **Modern UI** — Fluent-styled, follows your Windows light/dark theme
  automatically.

## Download

Grab the latest build from the [Releases page](../../releases/latest):

| Your PC                                   | Download              |
|--------------------------------------------|------------------------|
| Most Windows PCs (Intel / AMD)              | `PhotoNormaliser-win-x64.exe`   |
| ARM64 Windows (Snapdragon / Copilot+ PCs)   | `PhotoNormaliser-win-arm64.exe` |

Both are self-contained, single-file executables — no need to install
.NET or anything else first. Just download and double-click.

> Windows may show a SmartScreen warning on first run because the app
> isn't code-signed. Click **More info → Run anyway** to proceed.

## Using it

1. Add photos with **Add photos**, **Add folder**, or by dragging them
   onto the window.
2. Choose **JPG** or **PNG** as the output format.
3. Set your target size per photo with the slider, or type an exact
   value into the box next to it.
4. (Optional) Change the output subfolder name, or tick **Include
   subfolders** if you added a folder and want it scanned recursively.
5. Click **Start**. Progress and per-file results appear in the list.
6. Click **Open output folder** when it's done.

## How the sizing works

- **JPG** — binary-searches JPEG quality (1–95) for the highest quality
  that still fits under the target size. If even the lowest quality is
  still too big, it downscales the image and searches again, repeating
  until it fits.
- **PNG** — PNG is lossless, so instead of a quality slider it steps
  down the color palette (from full color to 256, 128, 64, 32, then 16
  colors) and, if that's still not enough, downscales the image too.
- Whenever downscaling or palette reduction was needed to hit the
  target, a short note appears next to that file explaining what was
  done.

## HEIC/HEIF support

HEIC decoding uses Windows' own photo codec rather than a bundled
library, so it adds no extra weight to the app. This only matters if
you actually have a `.heic`/`.heif` file in your batch — everything
else works with zero extra dependencies. If your Windows install
doesn't already have HEIC support (most do, since it's used for iPhone
photos), install the free **HEIF Image Extensions** from the Microsoft
Store and try again.

## Building from source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```
git clone https://github.com/AthP2121/PhotoNormaliser.git
cd PhotoNormaliser
dotnet build src/PhotoNormaliser/PhotoNormaliser.csproj
```

To produce a self-contained single-file executable like the ones in
Releases:

```
dotnet publish src/PhotoNormaliser/PhotoNormaliser.csproj -c Release -r win-x64   --self-contained true -p:PublishSingleFile=true -o publish/win-x64
dotnet publish src/PhotoNormaliser/PhotoNormaliser.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -o publish/win-arm64
```

## Built with

- [.NET 8](https://dotnet.microsoft.com/) / WPF
- [WPF-UI](https://github.com/lepoco/wpfui) for the Fluent Design interface
- [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) (v3, free
  under the [Six Labors Split License](https://sixlabors.com/pricing/)) for
  image decoding, encoding and resizing
- Windows Imaging Component (WIC), used only as a fallback for formats
  ImageSharp can't decode itself (namely HEIC/HEIF)
