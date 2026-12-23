# ElementNoteMod에 들어 있는 ElementNote

ElementNoteMod 패키지는 OS별로 나뉘고, 각 패키지에 그 OS용 ElementNote가 들어 있습니다. 게임을 한 번 켜면 앱이 PC에 설치되어 macOS는 Launchpad·Spotlight, Windows는 시작 메뉴에서 게임 없이도 열 수 있습니다. UMM 설정의 **게임과 함께 ElementNote 열고 닫기**(기본값 켜짐)를 켜 두면 게임을 켤 때 앱이 열리고, 게임을 끄면 앱도 닫힙니다.

| 패키지 | 들어 있는 것 |
|---|---|
| `ElementNoteMod-macos.zip` | `Info.json`, 런처, ADOFAI-IPC 런타임(`AdofaiIpc.*.dll`, `ipc/`). 버전 폴더(`Runtime/versions/<v>/`)에 모드와 업데이터, `native/libElementGameWebView.dylib`, `ElementNote/macos/ElementNote.app.zip` |
| `ElementNoteMod-windows.zip` | 같은 모드 파일. 버전 폴더에 `native/ElementGameWebView.dll`, `ElementNote/windows/` (포터블 앱) |

폴더 구조와 업데이트는 [자동 업데이트](auto-update.md)에 있습니다.

## 게임을 켤 때

`ElementNoteAppLauncher`가 게임 스레드 밖에서 처리합니다. 자동 열기/닫기를 꺼도 1·2·3은 모드가 켜질 때마다 한 번 합니다.

1. 이미 실행 중이면 아무것도 하지 않습니다. 실행 중인 앱은 바꿔 끼울 수 없어서, 업데이트는 앱이 닫힌 채로 게임을 켤 때 적용됩니다.
2. 켜진 버전 폴더의 앱을 고정된 위치에 설치합니다. 모드 빌드가 바뀌었거나 설치된 앱이 없을 때만 다시 복사합니다(`.stamp`의 크기·수정 시각 비교). stamp와 임시 폴더는 `io.github.kgh1113.elementnotemod` 폴더에 둡니다(macOS `~/Library/Application Support`, Windows `%LOCALAPPDATA%`).
   - macOS: `~/Applications/ElementNote.app`. `ditto -x -k --noqtn`으로 풀어 실행 권한과 서명이 유지됩니다.
   - Windows: `%LOCALAPPDATA%\io.github.kgh1113.element\ElementNote`. Element가 설치하던 자리 그대로라 방화벽 규칙과 시작 메뉴 바로 가기가 이어집니다.
3. Windows는 시작 메뉴에 `ElementNote` 바로 가기가 없으면 만듭니다(IShellLinkW, 잠깐 뜨는 PowerShell 프로세스).
4. 자동 열기/닫기가 켜져 있으면 `--launched-by-game`으로 실행합니다. macOS는 `open -g`라 게임이 앞에 남습니다. Windows Release는 관리자 권한을 요구하므로 UAC 확인 창이 뜹니다.

## 앱 쪽 동작

ElementNoteMod는 ADOFAI-IPC 이름공간 `element-note`를 엽니다(`mod/Ipc/ElementNoteIpcChannel.cs`, 앱은 `app/src/renderer/ipc/namespaces.ts`). `--launched-by-game`으로 실행된 앱은 이 이름공간에 한 번 연결된 뒤 5초 넘게 끊기면 스스로 종료합니다. 모드를 끄면 이름공간이 닫히므로 게임이 연 앱도 닫힙니다.

키 리미터도 `element-note`를 씁니다. ElementNoteMod가 `key-limiter.profile.set`을 받아 게임의 키 제한을 적용하고 연결이 끊기면 원래 설정으로 돌립니다. Element가 없어도 작동합니다. ElementKit의 `Kit.Current.Settings.KeyViewerOnlyInput`이 켜져 있으면 적용을 중지하고 `key-limiter.state.changed`와 명령 응답으로 앱에 알립니다. 스위치를 다시 쓸 수 있게 되면 앱이 마지막으로 선택한 탭의 키를 보냅니다.

## 패키징

```bash
./scripts/run.sh package                                   # macOS (Mac에서)
ELEMENTNOTE_PACKAGE_PLATFORMS="macos windows" \
ELEMENTNOTE_WINDOWS_ZIP=/path/ElementNote-v1.0.0-windows-x64-portable.zip \
  ./scripts/run.sh package
```

- macOS 앱은 앱 소스(커밋하지 않은 변경 포함)가 바뀐 뒤 처음 패키징할 때만 `npm run app:build:mac`으로 다시 빌드합니다.
- Windows 앱은 Windows PC에서 `scripts/windows/app.ps1`(또는 `npm run app:build:windows`)로 만든 포터블 zip을 `ELEMENTNOTE_WINDOWS_ZIP`으로 넘깁니다.
- `ELEMENTNOTE_SKIP_APP=1`이면 앱 없이 모드만 담습니다.
- 모드는 Element 소스의 ElementKit, 키 리미터, 런처와 업데이터 공용 코드를 사용합니다(`ELEMENT_REPO`, 기본 `../impl-resourcepack`). `./scripts/run.sh mod-test`로 실제 게임을 켜지 않고 키 매핑, 우선순위, 재연결을 검사할 수 있습니다.
- GitHub 릴리스는 CD가 빌드한 두 앱으로 `./scripts/run.sh release`가 만듭니다: [릴리스](releasing.md).
