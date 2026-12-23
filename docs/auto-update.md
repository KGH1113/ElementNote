# 자동 업데이트

게임을 켤 때 ElementNoteMod가 GitHub의 최신 릴리스를 확인하고, 새 버전을 받아 그
실행에서 바로 적용합니다. ElementNote 앱도 모드에 들어 있으므로 함께 바뀝니다.
UMM 설정의 **자동 업데이트**에서 끌 수 있고, 그 아래에 이번 실행의 결과가 나옵니다.

Element와 같은 런처와 업데이터를 씁니다. 소스는 Element 저장소의 `Element.Launcher`,
`Element.Updater`이고, 여기에는 ElementNoteMod의 이름과 주소만 있습니다
(`updates/ModIdentity.cs`).

## 설치된 폴더

```text
Mods/ElementNoteMod/
  Info.json                     UMM 진입점: 현재 버전의 런처
  Settings.xml                  모드 설정 (업데이트해도 그대로)
  UpdateSettings.json           자동 업데이트 설정 (없으면 켜짐)
  Profiles/                     프로필별 키뷰어와 백업 (업데이트해도 그대로)
  AdofaiIpc.*.dll, ipc/         ADOFAI-IPC가 찾는 런타임
  Runtime/state.json            Current · Previous · Trial · Failed
  Runtime/launchers/<v>/        ElementNoteMod.Launcher.dll
  Runtime/versions/<v>/         모드, 업데이터, 게임 안 웹 레이어, ElementNote 앱
```

버전마다 폴더가 따로 있어 실행 중인 파일을 덮어쓰지 않습니다.

## 게임을 켤 때

1. UMM이 런처를 불러옵니다. 런처는 지난 실행에서 끝나지 않은 버전을 실패로 기록하고,
   망가진 버전은 이전 버전으로 되돌립니다.
2. 현재 버전의 업데이터가 `releases/latest/download/ElementNoteMod.update.json`을
   받습니다(5초 제한). 새 버전이면 zip을 받아 크기와 SHA-256을 확인합니다.
3. 20초 안에 끝나면 그 버전으로 시작합니다. 넘으면 지금 버전으로 시작하고
   백그라운드에서 마저 받아 다음 실행에 적용합니다.
4. 새 버전이 시작하지 못하면 지우고, 다음 실행부터 이전 버전을 씁니다. 실패한 버전은
   다시 받지 않습니다.

Element가 아닌 모드라서 더 필요한 동작도 있습니다.

- **더 새 Element가 필요한 버전은 기다립니다.** 매니페스트의 `elementKit`이 실행 중인
  Element의 ElementKit보다 높으면 받지 않습니다. 받으면 모드가 꺼지기 때문입니다.
- **Element가 방금 GitHub에 닿지 못했으면 다시 묻지 않습니다.** 같은 제한 시간만큼
  게임 시작이 또 늦어지지 않게 합니다.
- **런처 뒤의 모드를 Element에 알려 줍니다.** Element는 UMM이 불러온 DLL에서 키뷰어를
  찾는데, 그 DLL이 런처이기 때문입니다(`mod/Updates/ModEntryAssembly.cs`).

## 1.0.0에서 올 때

1.0.0에는 업데이터가 없습니다. Element가 이런 설치를 찾으면 업데이터가 있는 최신
릴리스를 백그라운드에서 받아 옆에 넣고, `Info.json`을 마지막에 바꿉니다. 다음 실행부터
새 버전이 켜지고, 그 뒤로는 스스로 업데이트합니다. 플레이어에게는 아무것도 알리지
않습니다. 직접 받은 zip을 폴더 위에 덮어써도 결과는 같습니다. 1.0.0의 파일은 새
런처가 처음 켜질 때 지우고, 설정과 프로필은 건드리지 않습니다.

## 바꾸지 않는 약속

업데이트는 항상 **이전 버전의 런처와 업데이터**가 합니다. 그래서 아래는 바꾸지 않습니다.

- 매니페스트의 이름과 `schemaVersion: 1` 형식, 패키지 안의
  `ElementNoteMod/Runtime/versions/<v>/` 위치.
- 버전 폴더 `Info.json`의 `AssemblyName`과 `EntryMethod`.
- 패키지 맨 위의 `AdofaiIpc.*.dll`과 `ipc/`. Element 2.0의 설치 창은 이 파일이 없는
  패키지를 거절합니다.

## 확인하기

```bash
./scripts/run.sh update-check             # 전부 (30초쯤)
./scripts/run.sh update-check rolled      # 이름에 rolled가 들어간 것만
```

게임을 켜지 않고, 진짜 UnityModManager와 게임이 쓰는 Mono로 모드를 여러 번 켜 봅니다.
로컬 서버가 GitHub을 대신하며 업데이트, 롤백, 끊긴 네트워크, 느린 다운로드, 1.0.0 위에
덮어쓴 설치를 확인합니다. 런처는 배포한 뒤 되돌릴 수 없으므로 런처를 바꾼 릴리스
전에는 꼭 실행합니다.

게임에서 직접 보려면:

1. `ELEMENTNOTE_INSTALL_UPDATABLE=1 ./install.sh`로 설치합니다. `install.sh`로 설치한
   버전은 원래 `.development` 표시가 붙어 스스로 업데이트하지 않습니다.
2. 버전을 올려 패키지를 만들고 버전을 되돌립니다.
3. GitHub과 같은 경로로 로컬 서버를 엽니다:
   `<root>/releases/latest/download/ElementNoteMod.update.json`,
   `<root>/releases/download/v<version>/ElementNoteMod-macos.zip`.
4. 설치된 폴더의 `UpdateSettings.json`에
   `"Source": "http://127.0.0.1:<port>/releases/"`를 넣고 게임을 켭니다. 루프백 HTTP
   주소만 받습니다.
5. 끝나면 `UpdateSettings.json`을 지우고 `./install.sh`로 되돌립니다.
