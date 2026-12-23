# 릴리스

```mermaid
flowchart LR
    dev["dev에서 개발"] -->|PR| ci["CI<br/>코드 검사"]
    ci -->|merge| main
    main -->|CD| builds["ElementNote macOS · Windows<br/>Windows 게임 안 웹 레이어"]
    builds --> local["게임이 있는 Mac<br/>./scripts/run.sh release"]
    local -->|모드 빌드 · 패키징| gh["GitHub Release vX.Y.Z"]
    gh -->|ElementNoteMod.update.json| players["설치된 ElementNoteMod가 스스로 업데이트<br/>없으면 Element가 설치"]
```

- **CI**(`.github/workflows/ci.yml`): main으로 가는 모든 PR을 검사하고 아무것도
  남기지 않습니다. 버전 일치, DM Note 흔적과 Markdown 링크(`./scripts/run.sh audit`),
  셸·PowerShell 스크립트, ElementNote의 프론트엔드·Rust 검사와 의존성 감사, 키뷰어
  스크린샷, Windows 게임 안 웹 레이어의 MSVC 빌드와 스모크 테스트를 돌립니다.
- **CD**(`.github/workflows/cd.yml`): main에 merge될 때마다 릴리스에 들어갈 것을
  빌드해 아티팩트로 올립니다. `element-note-macos-app`,
  `element-note-windows-portable`, 스모크 테스트를 통과한
  `element-game-webview-windows`(`ElementGameWebView.dll`)입니다.
- ElementNoteMod는 게임 DLL과 Element의 ElementKit을 참조하므로 GitHub에서 빌드하지
  않습니다. 모드 빌드와 패키징·게시는 게임과 Element 소스(`ELEMENT_REPO`)가 있는
  Mac에서 합니다.

## 순서

1. **dev에서 버전 올리기.** 앱과 모드는 같은 버전을 씁니다.

   ```bash
   ./scripts/run.sh version set 1.1.0   # 모드 Info.json·csproj, 앱 package.json·tauri.conf.json·Cargo.toml/lock 등
   ./scripts/run.sh version             # 모두 같은지 확인
   ```

   릴리스 노트를 직접 쓰려면 `docs/releases/1.1.0.md`를 추가합니다. 없으면
   GitHub이 PR 목록으로 만듭니다.

2. **dev에서 main으로 PR.** CI가 통과하면 merge합니다.

3. **CD를 기다립니다.** merge가 CD를 시작합니다.

4. **게시.**

   ```bash
   git switch main && git pull --ff-only
   ./scripts/run.sh release
   ```

   - origin이 `KGH1113/ElementNote`인지, main이 origin/main과 같고 작업 트리가
     깨끗한지, `vX.Y.Z` 태그와 릴리스가 아직 없는지, Element의 ElementKit과 공용 코드(키 리미터, 런처,
     업데이터)에 커밋하지 않은 변경이 없는지 확인합니다.
   - 이 커밋의 성공한 CD 실행에서 앱 두 개와 웹 레이어 DLL을 받습니다. 실행 중이면
     끝날 때까지 기다립니다.
   - 모드를 Release로 빌드해 `ElementNoteMod-macos.zip`,
     `ElementNoteMod-windows.zip`, `ElementNoteMod.update.json`을 만듭니다.
   - 초안 릴리스로 올리고 크기를 확인한 뒤, 게시할지 묻습니다(`--yes`로
     생략). 게시 후 `releases/latest/download/ElementNoteMod.update.json`이 새
     버전을 가리키는지 확인합니다.

   대답하지 않고 초안으로 남겼다면 GitHub에서 확인한 뒤
   `gh release edit vX.Y.Z --draft=false --latest`로 게시합니다.

## 매니페스트만 확인하기

GitHub 없이 패키지와 매니페스트를 확인합니다. 업데이터와 Element가 설치 전에 하는
검사(폴더 하나, `Info.json`의 Id·버전, 온전한 버전 폴더, 필요한 파일, 크기)를 같이 합니다.
런처를 바꿨다면 `./scripts/run.sh update-check`도 실행합니다([자동 업데이트](auto-update.md)).

```bash
./scripts/run.sh release-assets                          # build/ElementNoteMod-<os>.zip
./scripts/run.sh release-assets windows=/path/ElementNoteMod-windows.zip
```

## 플레이어가 받는 것

설치된 ElementNoteMod는 게임을 켤 때마다
`https://github.com/KGH1113/ElementNote/releases/latest/download/ElementNoteMod.update.json`을
읽고, `v<version>/ElementNoteMod-<os>.zip`을 받아 크기와 SHA-256을 확인합니다. Element도
ElementNoteMod가 없는 플레이어에게 설치를 권하거나 업데이터가 없는 1.0.0을 바꿀 때
같은 파일을 읽습니다. 프리릴리스(`1.1.0-beta.1`)는 `--prerelease`로 게시되어 아무도 자동으로
받지 않습니다.

ElementNoteMod는 빌드할 때 쓴 ElementKit(`Kit.ApiVersion`)보다 오래된 Element 옆에서는
켜지지 않고, 모드 설정에 "Element를 업데이트하면 켜져요."를 보입니다. 업데이터는 그런
버전을 받지 않고 Element가 업데이트되기를 기다리고, 오래된 Element의 설치 창도 그런
버전은 설치하지 않습니다. 그래서 새 ElementKit이 필요한 ElementNote는 그 ElementKit을
담은 Element를 게시한 다음에 게시합니다. ElementKit은 기능이 더해질 때만 올라가므로 이전
ElementNoteMod는 새 Element 옆에서도 그대로 켜집니다.

## 문제가 생기면

| 메시지 | 할 일 |
|---|---|
| No CD run of … on main has downloadable builds | 아티팩트가 만료됐거나(90일) CD가 실패했습니다. `gh workflow run cd.yml --ref main` 후 다시 실행합니다. |
| CD run N failed | `gh run view N --log-failed`로 원인을 보고 dev에서 고쳐 다시 merge합니다. |
| vX.Y.Z already exists | 이미 낸 버전입니다. dev에서 버전을 올려 다시 merge합니다. |
| ElementKit, ElementUI, the shared key limiter or the shared updater has uncommitted changes | Element 쪽 변경을 커밋하거나 stash한 뒤 다시 실행합니다. |

게시한 릴리스에 문제가 있으면 지우지 말고 고친 버전을 더 높은 번호로 냅니다.
그 전까지는 이전 릴리스를 `gh release edit vX.Y.Z --latest`로 되돌려 두면 아직 받지
않은 플레이어는 이전 버전을 씁니다. 이미 받은 플레이어는 내려가지 않습니다.
