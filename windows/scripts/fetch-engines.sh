#!/bin/bash
# Puts the Windows engines (x64) in windows/engines, for CliPeg.csproj to pack into the exe.
# Run in an MSYS2 UCRT64 shell (the GitHub workflow does), with these packages:
#   pacman -S make git unzip p7zip mingw-w64-ucrt-x86_64-{gcc,cmake,ninja,nasm,pkgconf,zlib,pngquant,jpegoptim,oxipng,libwebp,qpdf}
#
#   pngquant, jpegoptim, oxipng, cwebp, dwebp, qpdf  MSYS2 packages, with the DLLs they need
#   ssimulacra2   from libjxl's own Windows release (one static exe)
#   cjpegli       built from source (github.com/google/jpegli), static
#   gifsicle      built from source (lcdf.org), static
#   ffmpeg        built from source with only what CliPeg needs (x264 + AAC out), static
# The same engines and versions as the Mac app's scripts/fetch-engines.sh where they exist for Windows.
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="$(pwd)/engines"
SRC="$(pwd)/.engines"
JXL_VERSION="${JXL_VERSION:-v0.13.0}"
GIFSICLE_VERSION="${GIFSICLE_VERSION:-1.96}"
FFMPEG_VERSION="${FFMPEG_VERSION:-n9.1}"
X264_REF="${X264_REF:-stable}"
JOBS=$(nproc)
mkdir -p "$OUT" "$SRC"
trap 'echo "stopped at line $LINENO: $BASH_COMMAND" >&2' ERR

# Copies an exe and every DLL it loads from MSYS2 (not from Windows) next to it.
with_dlls() {
    local exe="$1"
    cp "$exe" "$OUT/"
    echo "== $exe"
    { ldd "$exe" || true; } | awk '{print $3}' | { grep -i '/ucrt64/' || true; } | while read -r dll; do
        [ -f "$OUT/$(basename "$dll")" ] || cp "$dll" "$OUT/"
    done
}

# MSYS2 packages
for tool in pngquant jpegoptim oxipng cwebp dwebp qpdf; do
    with_dlls "/ucrt64/bin/$tool.exe"
done
# DLLs that load DLLs (qpdf's, libwebp's): once more over what was copied.
for dll in "$OUT"/*.dll; do
    { ldd "$dll" || true; } | awk '{print $3}' | { grep -i '/ucrt64/' || true; } | while read -r dep; do
        [ -f "$OUT/$(basename "$dep")" ] || cp "$dep" "$OUT/"
    done
done

# ssimulacra2 from libjxl's release
if [ ! -f "$OUT/ssimulacra2.exe" ]; then
    curl -fsSL -o "$SRC/jxl.zip" "https://github.com/libjxl/libjxl/releases/download/$JXL_VERSION/jxl-x64-windows-static.zip"
    # The zip uses Deflate64, which unzip cannot read; 7z can.
    7z e -y -o"$OUT" "$SRC/jxl.zip" 'ssimulacra2.exe' -r >/dev/null
    [ -f "$OUT/ssimulacra2.exe" ]
fi

# jpegli
if [ ! -f "$OUT/cjpegli.exe" ]; then
    [ -d "$SRC/jpegli" ] || git clone --depth 1 --recursive --shallow-submodules https://github.com/google/jpegli.git "$SRC/jpegli"
    cmake -S "$SRC/jpegli" -B "$SRC/jpegli/build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF \
        -DBUILD_SHARED_LIBS=OFF -DCMAKE_EXE_LINKER_FLAGS="-static -static-libgcc -static-libstdc++"
    cmake --build "$SRC/jpegli/build" --target cjpegli
    with_dlls "$(find "$SRC/jpegli/build" -name cjpegli.exe | head -1)"
fi

# gifsicle
if [ ! -f "$OUT/gifsicle.exe" ]; then
    curl -fsSL -o "$SRC/gifsicle.tar.gz" "https://www.lcdf.org/gifsicle/gifsicle-$GIFSICLE_VERSION.tar.gz"
    tar -xzf "$SRC/gifsicle.tar.gz" -C "$SRC"
    (cd "$SRC/gifsicle-$GIFSICLE_VERSION" && ./configure --disable-gifview --disable-gifdiff LDFLAGS="-static" && make -j"$JOBS")
    with_dlls "$SRC/gifsicle-$GIFSICLE_VERSION/src/gifsicle.exe"
fi

# x264 and ffmpeg, static
PREFIX="$SRC/prefix"
if [ ! -f "$OUT/ffmpeg.exe" ]; then
    if [ ! -f "$PREFIX/lib/libx264.a" ]; then
        [ -d "$SRC/x264" ] || git clone --depth 1 -b "$X264_REF" https://code.videolan.org/videolan/x264.git "$SRC/x264"
        (cd "$SRC/x264" && ./configure --prefix="$PREFIX" --enable-static --disable-cli && make -j"$JOBS" && make install)
    fi
    [ -d "$SRC/ffmpeg" ] || git clone --depth 1 -b "$FFMPEG_VERSION" https://git.ffmpeg.org/ffmpeg.git "$SRC/ffmpeg"
    (cd "$SRC/ffmpeg" && PKG_CONFIG_PATH="$PREFIX/lib/pkgconfig" ./configure \
        --pkg-config-flags=--static \
        --disable-everything --disable-autodetect --disable-doc --disable-network \
        --disable-ffplay --disable-ffprobe --disable-shared --enable-static \
        --enable-gpl --enable-libx264 --enable-zlib \
        --extra-cflags="-I$PREFIX/include" --extra-ldflags="-L$PREFIX/lib -static" \
        --enable-protocol=file,pipe \
        --enable-demuxer=mov,matroska,avi,gif,image2 \
        --enable-muxer=mp4,mov \
        --enable-decoder=h264,hevc,prores,mpeg4,vp8,vp9,av1,mjpeg,png,gif,aac,alac,mp3,opus,vorbis,pcm_s16le,pcm_s24le,pcm_f32le \
        --enable-encoder=libx264,aac \
        --enable-parser=h264,hevc,aac,vp9,av1,mjpeg,png \
        --enable-bsf=aac_adtstoasc,h264_mp4toannexb \
        --enable-filter=scale,format,fps,aresample,aformat,null,anull,copy,pad,setsar,crop \
        && make -j"$JOBS")
    with_dlls "$SRC/ffmpeg/ffmpeg.exe"
fi

strip "$OUT"/*.exe 2>/dev/null || true
echo "engines in $OUT:"
ls -la "$OUT"
du -sh "$OUT"
