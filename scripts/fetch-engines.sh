#!/bin/bash
# Puts the compression engines CliPeg runs into Resources/bin, ready for
# build-app.sh to copy into the app. Apple silicon only.
#
#   pngquant, oxipng, jpegoptim, ssimulacra2, cwebp, gifsicle, qpdf  from Homebrew
#                     (brew install pngquant oxipng jpegoptim jpeg-xl webp gifsicle qpdf)
#   cjpegli           built from source (github.com/google/jpegli)
#   ffmpeg            built from source with only what CliPeg needs:
#                     H.264 (x264) and AAC out, the usual recording formats in
#
# Anything a binary links outside macOS is copied next to it into
# Resources/bin/lib and pointed at with @loader_path, so the app runs on a
# Mac without Homebrew. Sources build in .engines/ (not in the repository).
#
#   JPEGLI_BUILD=/path/to/jpegli/build  reuse a jpegli build already made
#   FFMPEG_VERSION=n9.1  X264_REF=stable  pick other versions
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$(pwd)
BIN="$ROOT/Resources/bin"
SRC="$ROOT/.engines"
FFMPEG_VERSION="${FFMPEG_VERSION:-n9.1}"
X264_REF="${X264_REF:-stable}"
JOBS=$(sysctl -n hw.ncpu)
mkdir -p "$BIN/lib" "$SRC"

# Copies a binary or library's non-system libraries into lib/ and rewrites
# its references to them, then does the same for each copied library.
bundle_libs() {
    # origin: the folder the file came from, for @loader_path in its rpaths.
    local file="$1" from_bin="$2" origin="${3:-}"
    local prefix="@loader_path/lib"
    [ "$from_bin" = 1 ] || prefix="@loader_path"
    otool -L "$file" | tail -n +2 | awk '{print $1}' | while read -r dep; do
        case "$dep" in /usr/lib/*|/System/*) continue ;; esac
        local name real
        name=$(basename "$dep")
        [ "$name" = "$(basename "$file")" ] && continue
        if [[ "$dep" == @rpath/* ]]; then
            real=""
            for dir in $(otool -l "$file" | awk '/LC_RPATH/{getline; getline; print $2}'); do
                dir="${dir/@loader_path/$origin}"
                dir="${dir/@executable_path/$origin}"
                [ -f "$dir/$name" ] && real="$dir/$name" && break
            done
            [ -n "$real" ] || { echo "cannot find $dep for $file" >&2; exit 1; }
        else
            real="$dep"
        fi
        install_name_tool -change "$dep" "$prefix/$name" "$file" 2>/dev/null
        if [ ! -f "$BIN/lib/$name" ]; then
            cp -L "$real" "$BIN/lib/$name"
            chmod u+w "$BIN/lib/$name"
            install_name_tool -id "@loader_path/$name" "$BIN/lib/$name" 2>/dev/null
            bundle_libs "$BIN/lib/$name" 0 "$(dirname "$real")"
        fi
    done
}

# Homebrew engines
# ssimulacra2 (from jpeg-xl) scores a compressed picture against the
# original, for the quality guard.
for tool in pngquant oxipng jpegoptim ssimulacra2 cwebp gifsicle qpdf; do
    path=$(command -v "$tool") || { echo "brew install $tool (ssimulacra2 comes with jpeg-xl)" >&2; exit 1; }
    real=$(python3 -c 'import os,sys; print(os.path.realpath(sys.argv[1]))' "$path")
    cp -L "$path" "$BIN/$tool"
    chmod u+w "$BIN/$tool"
    bundle_libs "$BIN/$tool" 1 "$(dirname "$real")"
done

# jpegli
if [ -z "${JPEGLI_BUILD:-}" ]; then
    if [ ! -x "$SRC/jpegli/build/tools/cjpegli" ]; then
        [ -d "$SRC/jpegli" ] || git clone --depth 1 --recursive --shallow-submodules https://github.com/google/jpegli.git "$SRC/jpegli"
        cmake -S "$SRC/jpegli" -B "$SRC/jpegli/build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=OFF
        cmake --build "$SRC/jpegli/build" --target cjpegli
    fi
    JPEGLI_BUILD="$SRC/jpegli/build"
fi
cp -L "$JPEGLI_BUILD/tools/cjpegli" "$BIN/cjpegli"
chmod u+w "$BIN/cjpegli"
bundle_libs "$BIN/cjpegli" 1
# Its build folder stays out of the app.
for dir in $(otool -l "$BIN/cjpegli" | awk '/LC_RPATH/{getline; getline; print $2}'); do
    install_name_tool -delete_rpath "$dir" "$BIN/cjpegli"
done

# x264 and ffmpeg, static
PREFIX="$SRC/prefix"
if [ ! -f "$PREFIX/lib/libx264.a" ]; then
    [ -d "$SRC/x264" ] || git clone --depth 1 -b "$X264_REF" https://code.videolan.org/videolan/x264.git "$SRC/x264"
    (cd "$SRC/x264" && ./configure --prefix="$PREFIX" --enable-static --enable-pic --disable-cli \
        && make -j"$JOBS" && make install)
fi
if [ ! -x "$SRC/ffmpeg/ffmpeg" ]; then
    [ -d "$SRC/ffmpeg" ] || git clone --depth 1 -b "$FFMPEG_VERSION" https://git.ffmpeg.org/ffmpeg.git "$SRC/ffmpeg"
    # ffmpeg finds x264 through pkg-config. Without it installed, a stand-in
    # answers for x264 alone.
    PKGCONF=$(command -v pkg-config || true)
    if [ -z "$PKGCONF" ]; then
        PKGCONF="$SRC/pkg-config"
        cat > "$PKGCONF" <<EOF
#!/bin/bash
for a in "\$@"; do case "\$a" in
  --cflags) echo "-I$PREFIX/include" ;;
  --libs) echo "-L$PREFIX/lib -lx264 -lpthread -lm" ;;
  --modversion) echo "0.165" ;;
  --version) echo "0.29" ;;
esac; done
case " \$* " in *" x264 "*|*" x264"|*--version*) exit 0 ;; esac
exit 1
EOF
        chmod +x "$PKGCONF"
    fi
    (cd "$SRC/ffmpeg" && PKG_CONFIG_PATH="$PREFIX/lib/pkgconfig" ./configure --pkg-config="$PKGCONF" \
        --disable-everything --disable-autodetect --disable-doc --disable-network \
        --disable-ffplay --disable-ffprobe --disable-shared --enable-static \
        --enable-gpl --enable-libx264 --enable-zlib --enable-videotoolbox \
        --extra-cflags="-I$PREFIX/include" --extra-ldflags="-L$PREFIX/lib" \
        --enable-protocol=file,pipe \
        --enable-demuxer=mov,matroska,avi,gif,image2 \
        --enable-muxer=mp4,mov \
        --enable-decoder=h264,hevc,prores,mpeg4,vp8,vp9,av1,mjpeg,png,gif,aac,alac,mp3,opus,vorbis,pcm_s16le,pcm_s24le,pcm_f32le \
        --enable-encoder=libx264,aac \
        --enable-parser=h264,hevc,aac,vp9,av1,mjpeg,png \
        --enable-bsf=aac_adtstoasc,h264_mp4toannexb \
        --enable-filter=scale,format,fps,aresample,aformat,null,anull,copy,pad,setsar,crop \
        && make -j"$JOBS")
fi
cp "$SRC/ffmpeg/ffmpeg" "$BIN/ffmpeg"
chmod u+w "$BIN/ffmpeg"
bundle_libs "$BIN/ffmpeg" 1

strip -x "$BIN"/* 2>/dev/null || true
# Every binary changed above must be signed again, or macOS kills it.
for f in "$BIN"/lib/* "$BIN"/*; do [ -f "$f" ] && codesign --force --sign - "$f"; done
echo "engines in $BIN:"
du -sh "$BIN"/* | sed "s#$BIN/##"
