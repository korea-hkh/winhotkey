# WinHotKey v1.3.4 — Microsoft Store 제출 참고 가이드

이 문서는 **WinHotKey v1.3.4 (MSIX)**를 Microsoft Partner Center에 등록·심사 제출할 때 그대로 복사해 사용할 수 있는 **심사 사유서**, **한/영 스토어 설명**, **로컬 사전 검증(WACK) 체크리스트**를 정리한 문서입니다.

---

## 1. 심사관 전달 메모 (`Notes for Certification` — 영문 그대로 붙여넣기)

Microsoft Partner Center 제출 화면의 **Notes for certification** 칸에 아래 내용을 그대로 붙여 넣으세요.

```text
WinHotKey is a lightweight, 100% free, open-source (MIT) Windows 11 desktop productivity launcher that lets users open their frequently used folders, apps, websites, or trigger a single fixed UI button click using global shortcuts.

1. Why `runFullTrust` is required:
- WinHotKey is a native .NET 10 WPF Desktop Bridge application running strictly at standard user privilege (`asInvoker`, no UAC elevation).
- It uses standard Win32 desktop APIs (`RegisterHotKey`, `ShellExecute` to open user-selected folders/apps/URLs, COM `IShellWindows` to focus existing File Explorer tabs, `NotifyIcon` for system tray residence, and `Windows.ApplicationModel.StartupTask` for opt-in login startup).

2. Low-level mouse hook (`WH_MOUSE_LL`) usage:
- Used strictly to detect user-configured modifier + mouse button combinations (`Ctrl`/`Alt`/`Shift` + Mouse Middle/Back/Forward).
- Unmodified mouse clicks are blocked by design so browser/Explorer Back/Forward navigation is never disrupted.
- Zero-overhead lazy activation: when zero mouse shortcuts are active (or when paused), the hook and its dedicated thread are completely unloaded.
- No keylogging, no credential/clipboard inspection, and no background data capture.

3. Single-shot screen click shortcut (`SendInput`) usage:
- Strictly a single manual trigger = single click accessibility/productivity shortcut (e.g., clicking a fixed toolbar button).
- Not an auto-clicker or macro bot: no timers, no repeat loops, no multi-step sequences, no OCR/image recognition, and strictly respects Windows UIPI (`asInvoker`, cannot click elevated or security-protected windows).

4. Privacy & Store compliance:
- Zero background network communication, zero telemetry, zero ads, and zero external payment or donation links inside the application.
- Full public MIT source code: https://github.com/korea-hkh/winhotkey
- Privacy Policy: https://github.com/korea-hkh/winhotkey/blob/main/PRIVACY.md

5. How to test quickly:
- Launch WinHotKey -> click '+' (or drag & drop a folder) to add a folder -> click the shortcut box and press e.g. Ctrl+Alt+1 -> press Ctrl+Alt+1 from any app to open/focus that folder.
- Closing the main window minimizes to the system tray; right-click the tray icon -> Exit to close completely.
```

---

## 2. Microsoft Store 등록 정보 (메타데이터)

| 항목 | 입력 값 |
| :--- | :--- |
| **앱 이름 (App Name)** | `WinHotKey` *(이미 선점되어 있으면 `WinHotKey Launcher` 등 대체명 사용 → `build-msix.ps1 -DisplayName`으로 동기화)* |
| **카테고리** | `Utilities & tools` (유틸리티 및 도구) 또는 `Productivity` (생산성) |
| **가격** | 무료 (Free) — 앱 내 결제/광고 없음 |
| **연령 등급 (IARC)** | 전체 이용가 (3+ / Everyone) |
| **개인정보처리방침 URL** | `https://github.com/korea-hkh/winhotkey/blob/main/PRIVACY.md` |
| **지원 웹사이트 URL** | `https://github.com/korea-hkh/winhotkey` |
| **지원 아키텍처** | Windows 10 (버전 2004 / 19041 이상) · Windows 11 (22H2 이상 권장), x64 |

### 한국어 스토어 설명 (복사 붙여넣기용)
**짧은 설명:**
> 자주 쓰는 폴더·앱·웹사이트·화면 클릭을 단축키 한 번으로 여는 초경량 Windows 11 런처

**상세 설명:**
> WinHotKey는 Windows 11 시스템 트레이에 조용히 상주하면서, 자주 쓰는 폴더·응용프로그램·웹사이트·고정 화면 버튼 클릭을 전역 단축키 한 번으로 실행해 주는 초경량 유틸리티입니다.
>
> • 폴더·앱·웹사이트 즉시 실행: 폴더를 끌어다 놓거나 '+' 버튼으로 설치된 앱(한글 초성 검색 지원)·실행 파일(.exe/.lnk)·웹사이트(http/https)를 간편하게 등록할 수 있습니다.
> • 이미 열린 창 스마트 포커스: 같은 폴더 탐색기 창(Windows 11 활성 탭 우선)이나 실행 중인 앱이 열려 있으면 새 창을 쌓지 않고 바로 앞으로 전환합니다.
> • 키보드 및 마우스 측면·휠 버튼 조합 지원: Ctrl/Alt/Shift + 키 조합은 물론, 수식 키 + 마우스 뒤로/앞으로/휠 클릭 조합도 지원합니다(브라우저 기본 동작 보호를 위해 수식 키 필수, 마우스 항목이 없을 때는 훅 자동 해제).
> • 화면 특정 위치 1회 클릭 단축키: 고정된 툴바·버튼 위치를 지정해 단축키 1회로 정확하게 클릭할 수 있습니다(커서 원위치 복귀 지원, 반복 연사 기능 없음).
> • 쾌적한 목록 정리 및 백업: 드래그 앤 드롭 및 Alt+↑/↓ 순서 변경, 다중 선택 일괄 삭제, JSON 설정 내보내기/가져오기, 한국어/English 실시간 전환을 지원합니다.
> • 개인정보 보호: 백그라운드 네트워크 통신·원격 측정·광고가 전혀 없는 순수 무료 오픈소스 도구입니다.
>
> [참고] 기존 GitHub 설치형(Setup.exe)을 사용 중이라면, 중복 실행·자동 실행 충돌을 피하기 위해 기존 설치형을 제거한 뒤 Microsoft Store 버전을 설치하는 것을 권장합니다. (제거 전 '⚙ → 설정 내보내기(JSON)'로 설정을 백업해 두시면 스토어 버전에서 바로 불러올 수 있습니다.)

### English Store Listing (Copy & Paste)
**Short Description:**
> Lightweight Windows 11 global hotkey launcher for folders, apps, websites, and single screen clicks.

**Full Description:**
> WinHotKey lives quietly in the Windows 11 system tray and lets you open your frequently used folders, applications, websites, or trigger a single screen click from anywhere with one global shortcut.
>
> • Instant Folder, App & Website Launch: Drag and drop folders, apps (.exe/.lnk), or URLs, or click '+' to search installed apps and add websites.
> • Smart Focus for Existing Windows: Focuses an already-open File Explorer folder (prioritizing Windows 11 active tabs) or toggles running applications instead of cluttering your desktop.
> • Keyboard & Modifier + Mouse Shortcuts: Supports Ctrl/Alt/Shift keyboard combinations as well as Ctrl/Alt/Shift + Mouse Back, Forward, or Middle click (modifier required to protect normal browser navigation; zero mouse-hook overhead when unused).
> • Single Screen Click Shortcut: Pick a screen or active-window coordinate to trigger a single left, double, or right click with optional cursor restore (single manual click per trigger; no auto-clicker or macro loops).
> • Clean Organization & Backup: Reorder items with drag-and-drop or Alt+Up/Down, multi-select batch delete, export/import JSON backups, and switch between English and Korean instantly.
> • Private & Lightweight: Zero background network activity, zero telemetry, zero ads, and open-source under the MIT license.
>
> [Note] If you previously installed the GitHub Setup.exe version, we recommend exporting your settings (⚙ > Export settings) and uninstalling the old installer before installing the Microsoft Store version.

---

## 3. 스크린샷 촬영 가이드 (Partner Center 업로드용)
- 권장 해상도: **1920×1080 PNG** (최소 1366×768, 최대 10장 / 3~5장 권장)
- 추천 구성:
  1. **메인 화면 (라이트 모드)**: 폴더·웹사이트·앱·화면 클릭 단축키가 등록된 깔끔한 상태 (`스토어 모드` 배지 포함)
  2. **다크 모드 화면**: Windows 11 다크 테마에 자연스럽게 녹아든 Fluent UI
  3. **'+' 추가 팝업 또는 ⚙ 설정 팝업**: 설치된 앱 검색·언어 전환·JSON 내보내기/가져오기·초기화 메뉴
  4. **좌표 피커 / 상단 OSD 배너 동작 화면** (선택)
- 개인 업무 경로·계정명 등 민감한 폴더 이름이 화면에 노출되지 않도록 예시 폴더명으로 촬영하세요.

---

## 4. 로컬 사전 검증 (Windows 11 SDK + 사이드로드 + WACK) 체크리스트

### 1단계: 무료 Windows 11 SDK 설치 (최초 1회)
PowerShell에서 아래 명령으로 무료 Windows 11 SDK(WACK 포함)를 설치합니다:
```powershell
winget install Microsoft.WindowsSDK.10.0.26100
```

### 2단계: 로컬 테스트용 자체 서명 MSIX 빌드 (`-DevSign`)
```powershell
powershell -File scripts\build-msix.ps1 -DevSign
```
생성 파일:
- `dist\WinHotKey-1.3.4-x64-dev.msix`
- `dist\WinHotKey-DevCert.cer` (로컬 설치 테스트용 개발 인증서)

### 3단계: 로컬 사이드로드 설치 및 실기 검증 (`T-38`~`T-41`)
1. `dist\WinHotKey-DevCert.cer` 더블클릭 → **인증서 설치** → **로컬 컴퓨터** → **신뢰할 수 있는 사용자(Trusted People)**에 설치 (최초 1회).
2. `dist\WinHotKey-1.3.4-x64-dev.msix` 더블클릭 → **설치**.
3. 실기 체크:
   - [x] **T-38**: 앱 내 후원 버튼·외부 결제 링크 0개 / 좌측 `스토어 모드` 배지 표시 / 항목 추가 후 재시작 저장 복원
   - [ ] **T-39**: Windows 설정에서 시작 앱 끄기 → WinHotKey에서 체크 클릭 시 원복·확인 팝업(`예`) → `시작 프로그램 > 시작 앱` 열림 → 다시 켠 뒤 창 복귀 시 체크박스 자동 갱신 및 안내·하단 피드백 자동 정리 *(실기 확인 완료)* / 재로그인 시 창 없이 트레이 조용히 시작 및 `⚙ → 설정 초기화...` 시 시작 앱 해제 *(실기 검증 대기, 단위 테스트 통과)*
   - [x] **T-40**: 실행 중 다시 실행 시 기존 창 포커스 / 전역 키보드·마우스 단축키 / `F-16` 화면 클릭 정상 동작
   - [ ] **T-41**: **Windows App Certification Kit (WACK)** 실행 통과 *(실기 통과 완료: `OVERALL_RESULT=WARNING`, 22 PASS / 1 OPTIONAL / 1 WARNING / 필수 불합격 0건)* / Windows `설정 > 앱`에서 제거 시 가상화 설정·로그 정리 확인 *(정식 스토어 전환 시 최종 확인)*

### 4단계: Microsoft Store 제출용 최종 미서명 `.msix` 빌드
Partner Center에서 앱 이름 예약 후 발급받은 **패키지 ID(`Identity Name`)**와 **게시자(`Publisher CN`)**를 넣어 최종 제출용 파일(미서명)을 생성합니다:
```powershell
powershell -File scripts\build-msix.ps1 `
  -IdentityName "<PartnerCenter에서 발급된 Identity Name>" `
  -Publisher "<PartnerCenter에서 발급된 CN=...>" `
  -DisplayName "WinHotKey" `
  -PublisherDisplayName "<PartnerCenter 게시자 표시 이름>"
```
→ 생성된 `dist\WinHotKey-1.3.4-x64.msix`를 Partner Center 제출 패키지에 업로드합니다.
