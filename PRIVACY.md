# WinHotKey 개인정보처리방침 / Privacy Policy

**시행일 / Effective Date:** 2026-12-16  
**적용 대상 / Applies To:** WinHotKey (Windows 11 데스크톱 앱 — Microsoft Store · 설치형 · 포터블)

---

## 한국어 (Korean)

### 1. 개인정보 수집 및 전송 없음
**WinHotKey는 어떠한 개인정보도 수집, 저장(외부 서버), 판매, 공유 또는 전송하지 않습니다.**
- 백그라운드 네트워크 통신, 원격 측정(Telemetry), 사용 통계 분석 SDK, 광고 모듈이 전혀 포함되어 있지 않습니다.
- 계정 로그인이나 클라우드 동기화 서버를 사용하지 않습니다.

### 2. 기기(로컬)에 저장되는 데이터
WinHotKey는 앱 동작에 필요한 설정과 진단 로그만 **사용자의 PC 내부에만** 저장합니다.
- **설정 파일 (`config.json`)**: 사용자가 직접 등록한 단축키 조합, 폴더·앱 경로, 웹사이트 URL, 화면 클릭 좌표, UI 언어 및 창 위치·크기
  - Microsoft Store 버전: Windows MSIX 가상화 앱 데이터 폴더 (`%APPDATA%\WinHotKey\config.json`)
  - 일반 설치형: `%APPDATA%\WinHotKey\config.json`
  - 포터블 버전: 실행 폴더 내 `config.json`
- **로컬 진단 로그 (`winhotkey-yyyyMMdd.log`)**: 오류 원인 확인용 로컬 로그(`%LOCALAPPDATA%\WinHotKey\logs`)이며, 등록된 폴더 경로가 기록될 수 있습니다. 로그는 외부로 전송되지 않으며 앱 시작 시 **7일이 지난 파일은 자동으로 삭제**됩니다.

### 3. 외부 프로그램 및 브라우저 실행
- 사용자가 직접 등록한 웹사이트(`http://`, `https://`) 단축키를 실행할 때에만 Windows 기본 웹 브라우저로 해당 주소를 엽니다.
- 사용자가 시작 앱 설정 확인 팝업에서 **`예`**를 선택할 때에만 Windows `시작 프로그램 > 시작 앱` 설정(`ms-settings:startupapps`)을 엽니다.

### 4. 입력 장치 접근 범위 (단축키 감지)
- WinHotKey는 사용자가 등록한 키보드 단축키(`RegisterHotKey`) 및 `Ctrl`/`Alt`/`Shift` 수식 키와 조합된 마우스 측면·휠 버튼(`WH_MOUSE_LL`)만 감지합니다.
- 키 입력 내용을 기록(키로깅)하거나 비밀번호·클립보드·문서 내용을 읽거나 외부로 전송하지 않습니다.
- 활성화된 마우스 단축키 항목이 0개이면 마우스 감지 훅은 즉시 해제됩니다.

### 5. 데이터 삭제 방법
- **Microsoft Store 버전**: Windows `설정 > 앱 > 설치된 앱`에서 WinHotKey를 제거하면 저장된 설정과 가상화 로그가 Windows에 의해 자동으로 삭제됩니다.
- 앱 내 `⚙ → 설정 초기화...`를 통해 언제든 등록된 모든 단축키와 옵션을 초기화할 수 있습니다.

### 6. 문의처
개인정보처리방침이나 앱 동작에 대한 문의는 오픈소스 GitHub 저장소 이슈 페이지를 통해 접수할 수 있습니다.
- GitHub Issues: https://github.com/korea-hkh/winhotkey/issues

---

## English

### 1. No Personal Data Collection or Transmission
**WinHotKey does not collect, transmit, sell, or share any personal information.**
- WinHotKey performs **zero background network communication**, includes **no telemetry or analytics SDKs**, and displays **no advertisements**.
- No user account or cloud server is required or used.

### 2. Data Stored Locally on Your Device
WinHotKey stores only the configuration and diagnostic logs needed for normal operation **locally on your PC**:
- **Configuration file (`config.json`)**: Shortcuts, folder/application paths, website URLs, screen click coordinates, UI language, and window position/size that you explicitly register.
  - Microsoft Store (MSIX): Windows MSIX virtualized app data folder (`%APPDATA%\WinHotKey\config.json`)
  - Standard Installer: `%APPDATA%\WinHotKey\config.json`
  - Portable Edition: `config.json` inside the app folder
- **Local diagnostic logs (`winhotkey-yyyyMMdd.log`)**: Stored locally in `%LOCALAPPDATA%\WinHotKey\logs` for troubleshooting. Logs may include folder paths you registered, never leave your device, and are **automatically deleted after 7 days**.

### 3. User-Initiated External Actions Only
- WinHotKey launches your default web browser only when you explicitly trigger a website (`http://` or `https://`) shortcut you registered.
- WinHotKey opens Windows Startup settings (`ms-settings:startupapps`) only when you confirm **Yes** in the startup settings prompt.

### 4. Input Handling Scope (Hotkeys)
- WinHotKey listens only for keyboard shortcuts you register (`RegisterHotKey`) and modifier-combined (`Ctrl`/`Alt`/`Shift`) mouse side/middle-button shortcuts (`WH_MOUSE_LL`).
- It never performs keylogging, never inspects passwords, clipboard contents, or document text, and never sends input data anywhere.
- When zero mouse shortcuts are active, the mouse hook is immediately uninstalled.

### 5. Data Deletion
- **Microsoft Store Edition**: Uninstalling WinHotKey from Windows **Settings > Apps > Installed apps** automatically removes packaged settings and virtualized logs.
- You can also clear all registered shortcuts and options anytime via **⚙ > Reset settings...** inside the app.

### 6. Contact
If you have any questions about this Privacy Policy, please open an issue on our public open-source GitHub repository:
- GitHub Issues: https://github.com/korea-hkh/winhotkey/issues
