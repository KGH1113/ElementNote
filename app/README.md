# ElementNote

ElementNote는 리듬 게임용 키 입력 시각화 데스크톱 앱입니다. DM Note v2.1.0을 기반으로 기존 v1 키뷰어 스타일을 유지합니다. 게임과는 ElementNoteMod(`../mod`)를 거쳐 연결되고, Element가 있으면 Element의 키 리미터 프로필을 동기화합니다.

## 주요 기능

- 손·발 오버레이와 키 입력 횟수 표시
- 설정 검색, 너비를 바꿀 수 있는 편집 사이드바, 창 크기 조절 ([사용법](../docs/ux.md))
- 처음 실행하면 손 16K·12K·10K·8K·4K, 발 0K·2K·4K·6K·8K 키뷰어가 준비되어 있음
- 레이닝 효과와 게임 화면 안 키뷰어는 기본으로 켜져 있음
- 프리셋, 키음, 커스텀 CSS, 신뢰된 JavaScript 플러그인
- 키뷰어를 보여 줄 곳 세 곳(얼불춤 안, 바탕화면 위, OBS 방송 화면)을 따로 켜고 끔
- 노래 제목, 녹화 모드, 판정 표시 설정
- Windows ASIO 출력과 macOS Dock helper
- TUFReplay 리플레이 영상에 들어가는 손·발 키뷰어
- 게임 화면 안 손·발 키뷰어(ElementNoteMod)

## 게임 화면 키뷰어

macOS 11 이상에서 게임 안 키뷰어를 내주던 Element 모드 대신 ElementNoteMod가 이 일을 맡습니다(준비 중, `../mod/Viewer`). 지금까지의 동작: Element 모드와 ElementNote를 함께 실행하면 앱 설정 **보여 줄 곳**의 **얼불춤 안**(기본으로 켜짐)에 따라 게임 플레이 중 손·발 키뷰어가 게임 창 양쪽 아래에 표시됩니다. 모드의 **Show hand and foot viewers in game**은 기본으로 켜져 있으며 **Show viewer preview**로 메뉴에서도 확인할 수 있습니다. OBS 방송 화면은 켜지 않아도 됩니다. 각 뷰어에서 선택한 탭을 따로 사용하고 최대 430×270포인트에 맞춰 배치합니다.

게임 창 안의 웹뷰(macOS는 WKWebView, Windows는 WebView2)가 앱이 내주는 키뷰어 페이지를 직접 렌더링합니다. 프레임 캡처·임시 파일 전송·Unity 텍스처 업로드와 기존 이미지 미러는 제거했습니다. Linux의 게임 내 키뷰어는 아직 지원하지 않습니다. 리플레이 렌더링 중에는 게임 내 뷰어를 잠시 숨기고, 끝나면 페이지를 다시 불러오지 않고 표시합니다. macOS의 Discord·OBS와 Windows OBS 윈도우 캡처의 **Windows 10 (1903 이상)** 방식에서는 얼불춤 창만 선택해도 키뷰어가 함께 캡처됩니다. 앱은 키뷰어 페이지 서버·토큰·포트나 리플레이 렌더링 상태가 바뀔 때만 게임에 키뷰어 정보를 보냅니다(`mirror.native.changed`·`mirror.native.unavailable`).

`./scripts/run.sh app-bundle`로 만든 Release 앱을 사용하세요. Debug 앱은 키뷰어 페이지를 Vite 개발 서버로 리다이렉트하므로 독립 실행 검증에 적합하지 않습니다. [게임·Discord·OBS 검증 절차](../docs/game-webview.md)를 참고하세요.

## 리플레이 렌더링

TUFReplay가 OrbitRender로 기록을 영상으로 만들 때 Element가 ElementNote에 렌더 세션을 요청합니다. ElementNote는 현재 프리셋, 손·발 탭, CSS, JavaScript 플러그인을 한 번 고정하고, 숨겨진 전용 화면에서 기록된 키를 재생해 손·발 키뷰어를 각각 투명 영상으로 그립니다. 게임은 키뷰어를 기다리지 않고, 두 키뷰어도 서로 따로 동시에 그려집니다. 렌더가 끝나면 OrbitRender가 이 영상을 완성된 영상 위에 겹칩니다. 메시지 형식은 [OrbitRender 렌더 문서](https://github.com/KGH1113/Element/blob/main/docs/features/orbitrender.md)를 참고하세요.

렌더 세션 동안 실제 키보드·마우스·HID 입력과 전역 단축키는 키뷰어 입력 경로에서 제외됩니다. 기록된 키는 숨겨진 전용 화면에서만 재생하며 앱의 누적 카운터나 플러그인 저장소에는 저장하지 않습니다. 카운터는 Element가 보낸 기준값(기록 당시 또는 현재 누적값)에서 이어집니다. 종료·취소 시 실제 입력으로 돌아오며, 연결이 끊어지면 최대 15초 안에 앱 자체의 실시간 감시가 세션을 정리합니다. 세션 경계에서는 눌림 표시를 해제하여 키가 계속 눌린 채 남지 않게 합니다.

macOS는 WKWebView 스냅샷의 RGBA 픽셀을, Windows는 WebView2 캡처의 PNG를 TUFReplay가 OrbitRender와 함께 쓰는 FFmpeg에 넘겨 QuickTime Animation 영상으로 저장합니다. 키·글자·카운터·통계·DOM 플러그인과 WebGL 노트가 함께 출력됩니다. 정상적인 플러그인 키/통계 API와 타이머는 렌더 시간에 맞춰 실행되며, 별도 Worker 시계나 외부 프로그램, 새 네트워크 데이터에 의존하는 플러그인은 별도 재생 계약이 필요합니다.

개발 및 검증은 저장소 루트에서 실행합니다. 다음 명령은 게임에 설치하지 않습니다.

```bash
./scripts/run.sh app-check
./scripts/run.sh app-render-test
./scripts/run.sh app-build
./scripts/run.sh app-bundle
```

`app-render-test`는 배포용 프론트엔드를 빌드한 뒤 macOS의 격리된 비영구 WKWebView에서 합성 입력만 사용합니다. Tauri와 동일하게 읽기 전용 전역 속성을 설치하여 네이티브 연결을 보존하는지 확인합니다. 패키지에서 Tauri가 적용하는 CSP nonce 조건까지 재현하여 전역·탭 custom CSS와 고정한 로컬 폰트가 첫 프레임부터 적용되는지 검사합니다. 기존 앱이나 사용자 데이터, 입력 장치를 열지 않습니다. `app-bundle`은 macOS Release 앱(`src-tauri/target/release/bundle/macos/ElementNote.app`)을 만들고, 앱 소스가 바뀌지 않았으면 다시 만들지 않습니다.

## 개발

저장소 루트에서 Node.js 22와 stable Rust를 준비한 뒤 실행합니다.

```bash
npm ci
npm run app:dev
npm run app:check
cd app/src-tauri
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
```

현재 운영체제의 릴리스 빌드는 `npm run app:build`로 만들 수 있습니다. 명시적인 플랫폼 명령은 `app:build:mac`과 `app:build:windows`입니다. Windows 공식 산출물은 `ElementNote-v<version>-windows-x64-portable.zip`이며 법적 고지를 포함합니다. WebView2는 시스템에 설치된 Evergreen 런타임을 사용합니다.

## 데이터와 호환성

- Windows: `%APPDATA%/io.github.kgh1113.elementnote/store.json`
- macOS: `~/Library/Application Support/io.github.kgh1113.elementnote/store.json`

기존 프리셋을 위한 `dmn` 플러그인 API와 `dmnote-local-*` URI는 공개 호환 인터페이스로 유지됩니다. 이전 설정 파일의 알 수 없는 필드는 무시됩니다.

## 원본 DM Note와의 차이

기준 원본과 ElementNote 사이의 제품·배포·보안 차이는 [`DIFFERENCES.md`](DIFFERENCES.md)에 한곳으로 정리되어 있습니다. 정확한 원본 태그와 커밋, 저작권 정보는 [`UPSTREAM.md`](UPSTREAM.md)를 확인하세요.

## 보안

외부 링크는 `https`, `http`, `mailto` 스킴만 열 수 있습니다. 커스텀 JavaScript 플러그인은 샌드박스되지 않고 현재 사용자 권한으로 실행되므로, 내용을 검토한 신뢰할 수 있는 플러그인만 설치하세요. 키뷰어 페이지를 내주는 로컬 서버는 세션 토큰을 쓰고, OBS 방송 화면을 켰을 때만 같은 네트워크에 열립니다.

## 라이선스와 원본

ElementNote는 GPL-3.0-only입니다. GPL 전문은 [`LICENSE`](LICENSE), 포함 자산과 SDK 고지는 [`THIRD_PARTY_NOTICES.txt`](THIRD_PARTY_NOTICES.txt) 및 [`THIRD_PARTY_LICENSES.txt`](THIRD_PARTY_LICENSES.txt)를 확인하세요.

Copyright (C) 2024 lee-sihun and DM Note contributors. 2026 ElementNote modifications Copyright (C) 2026 KGH1113.
