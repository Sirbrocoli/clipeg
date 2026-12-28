# 기여 안내

## 빌드

Apple silicon 맥, macOS 14 이상, Xcode 명령줄 도구, Homebrew가 필요합니다.

```bash
brew install pngquant oxipng jpegoptim jpeg-xl webp gifsicle qpdf cmake ninja
bash scripts/fetch-engines.sh   # 엔진을 Resources/bin에 (jpegli·x264·FFmpeg는 처음에 소스로 빌드, 10분 안팎)
bash scripts/build-app.sh       # build/CliPeg.app
bash scripts/make-dmg.sh        # build/CliPeg-<판>.dmg
```

## 시험

```bash
bash scripts/test-optimiser.sh   # 압축·화질 지킴·되돌리기·표시 (엔진 필요)
bash scripts/test-inbox.sh       # 스크린샷 폴더 바꾸기와 되돌리기
bash scripts/test-reveal.sh
bash scripts/test-selection.sh
swift scripts/check-strings.swift  # 모든 언어에 빠진 문구가 없는지
```

## 언어 더하기

화면 문구는 `L("영어 문장")`으로 찾고, 번역은 `Sources/CliPeg/Resources/<언어>.lproj/Localizable.strings`에 있습니다. 앱에는 15개 언어가 들어 있고, 맥의 언어 설정을 따릅니다. 앱에 없는 언어로 설정된 맥에서는 영어로 나옵니다.

- 한국어·영어 밖의 13개 언어는 Tendedero의 번역에 CliPeg이 더한 문구(파일 끝 `/* CliPeg: … machine translated */` 아래)를 기계 번역으로 채운 것입니다. 어색한 번역을 고쳐 주시면 반갑게 받겠습니다.
- 새 언어는 `en.lproj`를 복사해 `<언어>.lproj`로 만들고 `Localizable.strings`·`InfoPlist.strings`·`ServicesMenu.strings`를 번역합니다.
- `swift scripts/check-strings.swift`로 빠진 문구가 없는지 확인합니다. 빌드할 때 넣을 언어를 고르려면 `APP_LANGUAGES="ko en" bash scripts/build-app.sh`처럼 지정합니다.

## 코드 구조

Tendedero의 파일은 되도록 고치지 않고, CliPeg이 더한 것은 새 파일에 둡니다.

| 파일 | 하는 일 |
|---|---|
| `Optimiser.swift` | 파일 하나를 줄임: 형식 판별, 엔진 실행, 화질 지킴, 원본 보관(7일), 다시 줄이지 않도록 표시 |
| `LineOptimise.swift` | 줄에 걸린 스크린샷·복사한 이미지를 백그라운드에서 줄이고, 클립보드에 줄인 이미지를 다시 넣음 |
| `OptimiseMenu.swift` | 사진 오른쪽 클릭 메뉴, 메뉴 막대 「줄이기」, 사진 귀퉁이의 「−81%」 표 |
| `Batch.swift`, `AppDelegateBatch.swift` | 가진 파일·폴더 일괄 줄이기(Finder 서비스, 메뉴 막대 아이콘에 끌어 놓기) |

Tendedero에서 고친 곳: `Line.swift`(사진의 파일을 바꿔 끼우는 `replaceFile`), `AppDelegate.swift`(걸린 뒤 줄이기 한 줄, 메뉴와 일괄 줄이기 연결), `GrabArea.swift`(메뉴 한 줄), `PeggedView.swift`(표 한 덩어리).
