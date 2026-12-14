# ElementNote

얼불춤(A Dance of Fire and Ice)용 키뷰어입니다. 데스크톱 앱 **ElementNote**와, 앱을 게임과 함께 열어 주는 UMM 모드 **ElementNoteMod**가 함께 배포됩니다.

## 기능

- 손·발 키뷰어, 키 입력 횟수, 레이닝, 프리셋, 키음, 커스텀 CSS, JavaScript 플러그인
- 처음 실행하면 손 16K~4K, 발 0K~8K 키뷰어가 바로 준비되어 있습니다
- 키뷰어를 바탕화면 위, OBS 방송 화면에 따로 켜고 끕니다
- 게임을 켜면 ElementNote가 함께 열리고, 게임을 끄면 닫힙니다(모드 설정에서 끌 수 있음). 한 번 설치되면 Launchpad·시작 메뉴에서 따로 열 수도 있습니다. [자세히](docs/bundled-app.md)
- [Element](https://github.com/KGH1113/Element)가 있으면 Element 오버레이 편집 화면에서 게임 안 키뷰어를 놓고 크기를 바꿉니다. 손과 발을 함께 보려면 두 개를 추가하세요.

## 설치

**필요한 것:** A Dance of Fire and Ice · [UnityModManager](https://github.com/newman55/unity-mod-manager) 0.27 이상

압축을 푼 `ElementNoteMod` 폴더를 얼불춤의 `Mods` 폴더에 넣고 게임을 켭니다. 게임 안 키뷰어를 쓰려면 Element도 함께 설치합니다.

소스에서 빌드하려면 게임과 [Element](https://github.com/KGH1113/Element) 소스가 있는 Mac에서:

```bash
./scripts/run.sh app-deps   # npm 패키지와 Rust 크레이트
./scripts/run.sh package    # build/macos/ElementNoteMod 만들기
./install.sh                # Mods/ElementNoteMod에 설치
```

Element 소스가 `../impl-resourcepack`가 아니면 `ELEMENT_REPO`로 위치를 알려 줍니다. 명령 목록은 `./scripts/run.sh help`.

## 구조

```mermaid
flowchart LR
  app["ElementNote<br>app/"] <-->|"ADOFAI-IPC · element-note"| mod["ElementNoteMod<br>mod/"]
  mod -->|ElementKit| element["Element"]
  mod --> web["게임 안 웹 레이어<br>native/game-webview"]
```

| 폴더 | 내용 |
| --- | --- |
| `app/` | ElementNote 데스크톱 앱 (Tauri, React) |
| `mod/` | ElementNoteMod: 앱 설치·실행, IPC, 게임 안 키뷰어 |
| `native/game-webview/` | 게임 창 안에 키뷰어 페이지를 그리는 네이티브 레이어 (macOS, Windows) |
| `scripts/` | 빌드·검사·패키징 (`./scripts/run.sh`) |

## 플랫폼

| OS | 지원 |
| --- | --- |
| macOS 11 이상 | 지원 |
| Windows 10 이상 | 지원 · Microsoft Edge WebView2 런타임 필요 (Windows 11 기본 포함) |
| Linux | 미지원 |

## 라이선스

GPL-3.0-only ([`LICENSE`](LICENSE)). ElementNote는 DM Note v2.1.0을 바탕으로 합니다: [`app/UPSTREAM.md`](app/UPSTREAM.md), [`app/THIRD_PARTY_NOTICES.txt`](app/THIRD_PARTY_NOTICES.txt). 함께 들어 있는 ADOFAI-IPC 런타임은 MIT입니다([`vendor/adofai-ipc-runtime`](vendor/adofai-ipc-runtime)).
