# Third-party software

Camelot View 101 is released under the MIT license (`LICENSE`). The package that can be
downloaded also contains the software listed here, each under its own license. None of it
is modified: the files are the ones published by their authors.

| Component | Version | License | Where it is in the package |
|---|---|---|---|
| .NET runtime and WPF (Microsoft) | 10 | MIT | inside `CamelotView.exe`, and the `*_cor3.dll` files |
| CommunityToolkit.Mvvm (.NET Foundation) | 8.4.2 | MIT | inside `CamelotView.exe` |
| LibVLCSharp and LibVLCSharp.WPF (VideoLAN) | 3.10.2 | LGPL 2.1 or later | inside `CamelotView.exe` |
| LibVLC (VideoLAN): `libvlc.dll`, `libvlccore.dll` and plugins | 3.0.24 | LGPL 2.1 or later | `libvlc\win-x64` |

## LibVLC and its plugins

The package holds only the LibVLC plugins the program uses; the list is in
`CamelotView/CamelotView/CamelotView.csproj`. Every plugin states its own license: all the
ones in the package state the LGPL, version 2.1 or later. The plugins that state the GPL are
left out.

Some plugins are built together with other libraries. Looking inside the files of the
package, these are present:

| Library | License | In the plugins for |
|---|---|---|
| FFmpeg (libavcodec, libavutil, libswscale) | LGPL 2.1 or later | decoding, image conversion |
| LIVE555 Streaming Media | LGPL | RTSP |
| libdvbpsi | LGPL 2.1 or later | MPEG-TS |
| aribb24 | LGPL 3 | MPEG-TS |
| LAME | LGPL 2 or later | decoding |
| OpenJPEG | BSD 2-Clause | decoding |
| FriBidi | LGPL 2.1 or later | text over the video |
| FreeType | FreeType License | text over the video |
| HarfBuzz | MIT | text over the video |
| libpng | libpng license | snapshots, MPEG-TS |
| zlib | zlib license | several |
| libjpeg-turbo | IJG and BSD 3-Clause | snapshots |
| SpeexDSP | BSD 3-Clause | audio |

This table comes from inspecting the binary files, not from their build scripts: it may be
incomplete. The authoritative list is the one of the libraries VLC is built with, in the
`contrib` folder of its source code.

## Texts and source code

The texts of the GNU licenses are in the `licenses` folder: `LGPL-2.1.txt`, `LGPL-3.0.txt`
and `GPL-3.0.txt` (the LGPL 3 is written as a set of permissions added to the GPL 3). The
other licenses are short and travel with the source code of each project.

Source code:

- LibVLC and its plugins: <https://www.videolan.org/vlc/download-sources.html> (version 3.0.24;
  the binaries are those of the NuGet package `VideoLAN.LibVLC.Windows`)
- LibVLCSharp: <https://code.videolan.org/videolan/LibVLCSharp>
- .NET: <https://github.com/dotnet/runtime> and <https://github.com/dotnet/wpf>
- CommunityToolkit.Mvvm: <https://github.com/CommunityToolkit/dotnet>

The LGPL asks that whoever receives the program can replace the library with another
version of it. LibVLC is a folder of separate files and can be replaced as it is. For
LibVLCSharp, which is inside the executable, the way is to build the program again: its
source code is public and the build needs nothing but the .NET SDK.
