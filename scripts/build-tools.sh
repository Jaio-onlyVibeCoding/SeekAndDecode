#!/bin/bash
# Builds FFmpeg (with the NotchLC alpha patch) and mpv from source, sharing one set of FFmpeg DLLs. Run through build-tools.ps1, in the UCRT64 shell of MSYS2.
# Arguments: <folder for the work> <folder with the patches> <folder for the result>
# Result: a flat folder with ffmpeg.exe, ffprobe.exe, mpv.exe, every DLL they need and the licenses, and packages.txt with the MSYS2 versions used.
set -euo pipefail

work="$1"; patches="$2"; out="$3"
FFMPEG_VERSION=9.0.2
FFMPEG_SHA256=8c3850283eb25fa026482078a04051e0be17347b09ef81a0849bec15a96e002e
MPV_VERSION=0.42.0
MPV_SHA256=bcfebbfa2b65a6d88dc97ea18117831072373e38b5785a2afb874ed4df5070dd

packages=(gcc nasm pkgconf meson ninja zlib bzip2 xz libx264 x265 libvpx lame opus dav1d snappy libwebp openjpeg2 libjxl
          ffnvcodec-headers amf-headers libvpl
          libass libplacebo shaderc spirv-cross lcms2 lua51 uchardet libjpeg-turbo vulkan-headers)
pacman --noconfirm -S --needed make diffutils patch tar xz curl "${packages[@]/#/mingw-w64-ucrt-x86_64-}" | tail -3

prefix="$work/prefix"
mkdir -p "$work" "$out"
cd "$work"

fetch() { # url, file, sha256 (empty: only print it)
    if [ ! -f "$2" ]; then curl -fsSL -o "$2.part" "$1"; mv "$2.part" "$2"; fi
    local actual; actual=$(sha256sum "$2" | cut -d' ' -f1)
    echo "$2 sha256 $actual"
    if [ -n "$3" ] && [ "$actual" != "$3" ]; then echo "SHA-256 mismatch for $2"; exit 1; fi
}

fetch "https://ffmpeg.org/releases/ffmpeg-$FFMPEG_VERSION.tar.xz" "ffmpeg-$FFMPEG_VERSION.tar.xz" "$FFMPEG_SHA256"
fetch "https://github.com/mpv-player/mpv/archive/refs/tags/v$MPV_VERSION.tar.gz" "mpv-$MPV_VERSION.tar.gz" "$MPV_SHA256"

# --- FFmpeg. Built again when this script or a patch changes.
stamp=$( { cat "$0" "$patches"/ffmpeg-*.patch; pacman -Q; } | tr -d '\r' | sha256sum | cut -d' ' -f1)
if [ ! -f "$prefix/bin/mpv.exe" ] || [ "$(cat "$prefix/stamp.txt" 2>/dev/null)" != "$stamp" ]; then
rm -rf "ffmpeg-$FFMPEG_VERSION" "$prefix"
tar xf "ffmpeg-$FFMPEG_VERSION.tar.xz"
cd "ffmpeg-$FFMPEG_VERSION"
for p in "$patches"/ffmpeg-*.patch; do tr -d '\r' < "$p" | patch -p1; done
./configure --prefix="$prefix" --enable-shared --disable-static --enable-gpl --enable-version3 --disable-doc --disable-debug --disable-autodetect \
    --enable-w32threads --enable-d3d11va --enable-dxva2 --enable-d3d12va --enable-mediafoundation --enable-ffnvcodec --enable-nvenc --enable-nvdec --enable-cuvid --enable-amf --enable-libvpl --enable-zlib --enable-bzlib --enable-lzma \
    --enable-libx264 --enable-libx265 --enable-libvpx --enable-libmp3lame --enable-libopus --enable-libdav1d --enable-libsnappy \
    --enable-libwebp --enable-libopenjpeg --enable-libjxl > configure.txt 2>&1 || { tail -20 configure.txt; exit 1; }
make -j"$(nproc)" > make.txt 2>&1 || { tail -30 make.txt; exit 1; }
make install > install.txt 2>&1
cp LICENSE.md COPYING.GPLv3 "$prefix/"
cd "$work"
echo "FFmpeg built"

# --- mpv, on that FFmpeg
rm -rf "mpv-$MPV_VERSION"
tar xf "mpv-$MPV_VERSION.tar.gz"
cd "mpv-$MPV_VERSION"
PKG_CONFIG_PATH="$prefix/lib/pkgconfig:${PKG_CONFIG_PATH:-}" meson setup build --prefix="$prefix" --buildtype=release --wrap-mode=nodownload \
    -Dcplayer=true -Dlibmpv=false -Dgpl=true -Dlua=lua5.1 -Djavascript=disabled -Dlibarchive=disabled -Dlibbluray=disabled -Ddvdnav=disabled -Dcdda=disabled \
    -Drubberband=disabled -Dvapoursynth=disabled -Dzimg=disabled -Dsdl2-audio=disabled -Dsdl2-video=disabled -Dsdl2-gamepad=disabled \
    -Dd3d11=enabled -Dshaderc=enabled -Dspirv-cross=enabled -Dmanpage-build=disabled -Dhtml-build=disabled -Dpdf-build=disabled > meson.txt 2>&1 || { tail -30 meson.txt; exit 1; }
ninja -C build > ninja.txt 2>&1 || { tail -30 ninja.txt; exit 1; }
cp build/mpv.exe "$prefix/bin/"
cp LICENSE.GPL "$prefix/mpv-LICENSE.txt"
cd "$work"
echo "mpv built"
echo "$stamp" > "$prefix/stamp.txt"
fi

# --- One flat folder: the programs, the DLLs they load, the licenses
rm -rf "$out"/*
cp "$prefix"/bin/{ffmpeg,ffprobe,mpv}.exe "$prefix"/bin/*.dll "$out/"
cp "$prefix/LICENSE.md" "$out/LICENSE.txt"
cp "$prefix/COPYING.GPLv3" "$out/COPYING.GPLv3"
cp "$prefix/mpv-LICENSE.txt" "$out/"
missing=$(for f in "$out"/*.exe "$out"/*.dll; do ldd "$f"; done | grep 'not found' | sort -u || true)
if [ -n "$missing" ]; then echo "DLLs not found:"; echo "$missing"; exit 1; fi
for i in 1 2 3 4; do
    for f in "$out"/*.exe "$out"/*.dll; do
        ldd "$f" | awk '/\/ucrt64\/bin\//{print $3}'
    done | sort -u | while read -r dll; do [ -f "$out/$(basename "$dll")" ] || cp "$dll" "$out/"; done
done
for f in "$out"/*.exe "$out"/*.dll; do strip --strip-unneeded "$f"; done

# The GPL asks for what was changed and for the licenses of what is shipped
cp "$patches"/ffmpeg-*.patch "$out/"
for dll in "$out"/*.dll; do
    owner=$(pacman -Qoq "/ucrt64/bin/$(basename "$dll")" 2>/dev/null || true)
    if [ -n "$owner" ]; then echo "${owner#mingw-w64-ucrt-x86_64-}"; fi
done | sort -u > "$work/owners.txt"
: > "$out/THIRD-PARTY-LICENSES.txt"
# Some packages have their license under another name, some have none: those are in scripts/licenses, taken from their projects. A DLL with no license stops the build.
licenses="$(dirname "$patches")/licenses"
while read -r owner; do
    folder="/ucrt64/share/licenses/$owner"
    [ "$owner" = openjpeg2 ] && folder=/ucrt64/share/licenses/openjpeg
    found=0
    for license in $(find "$folder" -type f 2>/dev/null | sort) "$licenses/$owner".txt "$licenses/$owner"-*.txt; do
        [ -f "$license" ] || continue
        { echo "===== $owner: $(basename "$license") ====="; tr -d '\r' < "$license"; echo; } >> "$out/THIRD-PARTY-LICENSES.txt"
        found=1
    done
    if [ "$found" = 0 ]; then echo "No license text for $owner"; exit 1; fi
done < "$work/owners.txt"

{
    echo "FFmpeg $FFMPEG_VERSION with: $(ls "$patches" | tr '\n' ' ')"
    echo "mpv $MPV_VERSION"
    pacman -Q | grep '^mingw-w64-ucrt-x86_64-'
} > "$out/packages.txt"
echo "Files: $(ls "$out" | wc -l), $(du -sm "$out" | cut -f1) MB"
