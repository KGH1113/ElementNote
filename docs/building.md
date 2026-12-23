# 빌드

게임과 [Element](https://github.com/KGH1113/Element) 소스가 있는 Mac에서 합니다.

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
  updates["런처 · 업데이터<br>updates/"] -->|시작 · 업데이트| mod
```

| 폴더 | 내용 |
| --- | --- |
| `app/` | ElementNote 데스크톱 앱 (Tauri, React) |
| `mod/` | ElementNoteMod: 앱 설치·실행, IPC, 게임 안 키뷰어 |
| `updates/` | ElementNoteMod를 시작하고 [업데이트하는](auto-update.md) 런처와 업데이터. 소스는 Element와 함께 씁니다 |
| `native/game-webview/` | 게임 창 안에 키뷰어 페이지를 그리는 네이티브 레이어 (macOS, Windows) |
| `scripts/` | 빌드·검사·패키징 (`./scripts/run.sh`) |

## 라이선스 고지

ElementNote는 [DM Note](https://github.com/DmNote-App/DmNote) v2.1.0을 고친 것입니다. 바뀐 점은 [`app/UPSTREAM.md`](../app/UPSTREAM.md), 함께 쓰는 라이브러리는 [`app/THIRD_PARTY_NOTICES.txt`](../app/THIRD_PARTY_NOTICES.txt)에 있습니다. 함께 들어 있는 ADOFAI-IPC 런타임은 MIT입니다([`vendor/adofai-ipc-runtime`](../vendor/adofai-ipc-runtime)).
