# 함께 넣은 프로그램과 라이선스

CliPeg 코드는 MIT 라이선스입니다([LICENSE](LICENSE)). 줄이는 일은 앱에 함께 들어 있는 아래 공개 프로그램이 맡습니다. 각 프로그램은 앱 안 `Contents/Resources/bin`에 따로 실행 파일로 들어 있으며, CliPeg은 이를 별도 프로세스로 실행합니다. 각 프로그램에는 아래 라이선스가 그대로 적용됩니다. GPL 프로그램의 소스는 아래 주소에서 받을 수 있고, `scripts/fetch-engines.sh`가 같은 판을 다시 만듭니다.

## 가랜드

| 프로그램 | 라이선스 | 소스 |
|---|---|---|
| Tendedero (CliPeg이 출발한 앱, 261217 판 e22a63f) | MIT | https://github.com/alejandrobujan/tendedero |

## 압축 엔진 (Resources/bin)

| 프로그램 | 판 | 쓰는 곳 | 라이선스 | 소스 |
|---|---|---|---|---|
| pngquant (libimagequant 포함) | 3.0.3 | PNG 색 줄이기 | GPL-3.0-or-later | https://github.com/kornelski/pngquant |
| oxipng | 10.2.1 | PNG 무손실 | MIT | https://github.com/oxipng/oxipng |
| jpegli (cjpegli) | c7d342c (2026-11-18) | JPEG, HEIC를 JPEG로 | BSD-3-Clause | https://github.com/google/jpegli |
| jpegoptim | 1.5.7 | JPEG 무손실 | GPL-3.0-or-later | https://github.com/tjko/jpegoptim |
| FFmpeg (x264와 정적 링크, `--enable-gpl`) | n9.1 | 화면 녹화를 H.264 MP4로 | GPL-2.0-or-later | https://git.ffmpeg.org/ffmpeg.git |
| x264 | stable b35605a | H.264 인코더(FFmpeg 안) | GPL-2.0-or-later | https://code.videolan.org/videolan/x264 |
| gifsicle | 1.100 | GIF | GPL-2.0 | https://github.com/kohler/gifsicle |
| qpdf | 12.4.4 | PDF 무손실 | Apache-2.0 | https://github.com/qpdf/qpdf |
| cwebp (libwebp) | 1.6.0 | WebP로 바꾸기 | BSD-3-Clause | https://chromium.googlesource.com/webm/libwebp |
| ssimulacra2 (libjxl) | 0.13.0 | 화질 지킴: 원본과 비교한 점수 | BSD-3-Clause | https://github.com/libjxl/libjxl |

## 엔진이 쓰는 라이브러리 (Resources/bin/lib)

| 라이브러리 | 라이선스 |
|---|---|
| libpng | libpng License (PNG Reference Library License v2) |
| libjpeg-turbo | IJG License, BSD-3-Clause, zlib License |
| Little CMS (lcms2) | MIT |
| giflib | MIT |
| libtiff | libtiff License (BSD 형) |
| libwebp, libsharpyuv, libwebpdemux | BSD-3-Clause |
| libjxl, Highway (libhwy) | BSD-3-Clause, Apache-2.0 |
| Brotli | MIT |
| OpenEXR, Imath, OpenJPH | BSD-3-Clause |
| libdeflate | MIT |
| zstd | BSD-3-Clause |
| xz (liblzma) | 0BSD |
| OpenSSL (libcrypto, qpdf가 씀) | Apache-2.0 |
| qpdf (libqpdf) | Apache-2.0 |

## GPL 프로그램에 대해

pngquant, jpegoptim, gifsicle, FFmpeg(x264 포함)은 GPL 프로그램입니다. CliPeg은 이들을 자기 코드에 링크하지 않고 별도 프로그램으로 실행하므로 CliPeg 코드의 라이선스(MIT)는 바뀌지 않습니다. CliPeg을 다시 배포하는 경우에는 이 파일과 함께 위 소스 주소(또는 소스 자체)를 전달해야 합니다.

ghostscript와 gifski는 AGPL이어서 넣지 않았습니다.
