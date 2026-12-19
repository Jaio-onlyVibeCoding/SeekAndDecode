# Source of the programs inside the exe

Everything below is what `scripts/build-tools.sh` used to build tools package `9.0.2-sad4`, pinned in `scripts/ffmpeg.lock.json`. Update this file with every new package.

| Program | Version | Source | SHA-256 of the archive | License |
|---|---|---|---|---|
| FFmpeg, with `scripts/patches/ffmpeg-notchlc-alpha.patch` | 9.0.2 | https://ffmpeg.org/releases/ffmpeg-9.0.2.tar.xz | `8c3850283eb25fa026482078a04051e0be17347b09ef81a0849bec15a96e002e` | GPL version 3 or later as configured (`--enable-gpl --enable-version3`, no `--enable-nonfree`) |
| mpv | 0.42.0 | https://github.com/mpv-player/mpv/archive/refs/tags/v0.42.0.tar.gz | `bcfebbfa2b65a6d88dc97ea18117831072373e38b5785a2afb874ed4df5070dd` | GPL |
| MediaInfo (official portable build, unchanged) | 26.10 | https://mediaarea.net/MediaInfo | | BSD 2-Clause |

The change to FFmpeg is the patch above, which reads the alpha of NotchLC files. The exact build options are in `scripts/build-tools.sh`.

## Libraries linked into FFmpeg and mpv
They come from the UCRT64 packages of MSYS2, at the versions in `scripts/tools-packages.txt` (this list also has the compilers and build tools). The source of each package version is at https://repo.msys2.org/mingw/sources/. The license texts of the libraries that are shipped are in `THIRD-PARTY-LICENSES.txt`, in the folder where the app extracts its tools (`%LOCALAPPDATA%\SeekAndDecode\bin`).

To rebuild everything: `scripts/build-tools.ps1` (see `README.md`).
