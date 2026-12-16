# WinHotKey

**Windows 11(x64)** 시스템 트레이에 상주하며, 등록해 둔 전역 단축키(키보드 또는 수식 키 + 마우스 측면·휠 버튼) 한 번으로 자주 쓰는 **폴더 · 앱 · 웹사이트(URL) · 화면 특정 위치 클릭**을 실행하는 초경량 오픈소스 유틸리티입니다.

> 백그라운드 네트워크 통신 및 원격 측정(Telemetry)을 전혀 수행하지 않습니다. (사용자가 직접 등록·실행하는 웹사이트 URL만 기본 브라우저로 열립니다.)

[![Download Latest Release](https://img.shields.io/github/v/release/korea-hkh/winhotkey?label=Download&style=flat-square)](https://github.com/korea-hkh/winhotkey/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg?style=flat-square)](./LICENSE.txt)
[![Support on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20the%20developer-FF5E5B?logo=ko-fi&logoColor=white&style=flat-square)](https://ko-fi.com/hankh855)

---

## 다운로드

👉 **[최신 릴리스 다운로드 페이지 (GitHub Releases)](https://github.com/korea-hkh/winhotkey/releases/latest)**

릴리스 페이지 하단 **Assets**에서 사용 환경에 맞는 배포본을 선택해 바로 내려받을 수 있습니다.

| 배포 형태 | 파일명 / 채널 | 추천 대상 | 특징 |
| :--- | :--- | :--- | :--- |
| **설치형 (권장)** | `WinHotKey-*-Setup.exe` | 일반 사용자 | 관리자 권한(UAC) 불필요 · 시작 메뉴/제거기 자동 구성 · `%APPDATA%\WinHotKey\config.json` 저장 |
| **포터블 (무설치)** | `WinHotKey-*-win-x64.zip` | USB·이동/테스트용 | 압축 해제 후 `WinHotKey.exe` 즉시 실행 · 실행 폴더(`portable.flag`)에 설정 보관 |
| **Microsoft Store (출시 준비 중)** | `v1.3.4` (`MSIX`) | 공식 서명·자동 업데이트 선호 사용자 | `스토어 모드` · Windows 공식 `StartupTask` 자동 실행 · SmartScreen 경고 없음 *(GitHub Releases 미게시, 스토어 심사 완료 후 링크 추가 예정)* |

- **지원 OS**: Windows 11 22H2 이상 (x64) *(Windows 10 2004 / 22H2 지원)* · 별도 .NET 런타임 설치 불필요
- **SmartScreen 안내**: GitHub 직접 배포본(`Setup.exe`·ZIP)은 코드 서명이 없는 개인 오픈소스 배포본입니다. 최초 실행 시 *"Windows의 PC 보호"* 창이 뜨면 **추가 정보 → 실행**을 눌러 진행할 수 있습니다.
- **전환 및 제거 안내**:
  - 기존 설치형(`Setup.exe`)에서 Microsoft Store 버전으로 전환할 때는 중복 실행·자동 실행 충돌을 막기 위해 **`⚙ → 설정 내보내기(JSON)`**으로 백업한 뒤 기존 설치형을 제거하고 스토어 버전을 설치하는 것을 권장합니다.
  - Microsoft Store 버전 제거 시 설정·가상화 로그가 Windows에 의해 함께 삭제되므로 필요 시 제거 전 백업해 주세요. *(진단 로그는 `%LOCALAPPDATA%\WinHotKey\logs`에 저장되며 7일 후 자동 삭제됩니다.)*

---

## 주요 기능

- **전역 단축키 실행 (키보드 + 마우스 측면·휠 버튼)**
  - `Ctrl` / `Alt` / `Shift` 조합 키보드 단축키 (`MOD_NOREPEAT` 적용, 위험 편집 키 자동 차단)
  - **v1.3**: `Ctrl` / `Alt` / `Shift` + `마우스 뒤로` / `마우스 앞으로` / `마우스 휠 클릭` 지원 (수식 키 없는 단독 클릭 차단으로 브라우저·탐색기 기본 동작 보호, 활성 마우스 항목이 없을 때 훅 자동 해제)
- **4종 대상 통합 지원**
  - **폴더**: 이미 열린 파일 탐색기 창 스마트 포커스 (Windows 11 활성 탭 우선)
  - **응용프로그램**: 설치된 앱 자동 감지(한글 초성 검색 지원) 및 포터블 `.exe`/`.lnk` 등록, 실행 중 앱 포커스↔최소화 토글
  - **웹사이트 (`http`/`https`)**: 주소창·`.url` 드래그 앤 드롭 등록, **v1.3.3** 긴 URL 1줄 말줄임 + 마우스 오버 시 전체 URL 줄바꿈 툴팁
  - **화면 특정 위치 클릭 (`⌖ 좌표클릭`)**: 멀티 모니터·이종 DPI 물리 픽셀 피커, 좌클릭·더블클릭·우클릭, 화면 절대 / 활성 창 상대 좌표, 클릭 후 커서 원위치 복귀
- **경량·안정 설계 및 편리한 관리**
  - 시스템 트레이 상주, 대기 메모리 ~23 MB, `--minimized` 로그인 시 자동 실행
  - **v1.3.2**: 드래그 앤 드롭 및 `Alt + ↑`/`↓` 목록 순서 변경, `Ctrl`/`Shift`/`Ctrl+A` 다중 선택 + `Delete`/`−` 일괄 삭제, `⚙` 설정 초기화
  - **v1.3.4**: Microsoft Store(`MSIX`) 대응 (`스토어 모드` 자동 감지, Windows 공식 `StartupTask` 자동 실행 + 확인 팝업·창 복귀 자동 동기화, 앱 내 외부 후원 UI 제거)
  - 한국어 / English 실시간 전환 (`⚙` 설정 팝업)
  - JSON 설정 내보내기 / 가져오기 (병합·덮어쓰기)
  - 활성 모니터 상단 중앙 OSD 피드백 배너 (On/Off)

---

## 빠른 사용법

1. 설치 후 실행하거나 포터블 폴더에서 `WinHotKey.exe`를 실행합니다.
2. 폴더·`.exe`/`.lnk`·`.url`을 창에 끌어다 놓거나 하단 **`+`**(폴더·앱·URL) / **`⌖ 좌표클릭`** 버튼으로 항목을 추가합니다.
3. 항목 우측 단축키 칸을 클릭하고 원하는 키 조합 또는 `Ctrl/Alt/Shift + 마우스 뒤로/앞으로/휠 클릭`을 입력합니다.
   - 마우스 버튼 단축키는 WinHotKey 창 내부에서 입력해 주세요.
   - 취소: `Esc` · 해제: `Backspace` / `Delete`
4. 창의 `X` 버튼은 트레이로 숨기기입니다. 완전 종료는 트레이 아이콘 우클릭 → **`종료`**를 사용하세요.

---

## 빌드 (개발자용)

요구 환경: `.NET 10 SDK` (Windows x64), 선택 사항 `Inno Setup 6` (설치형) / `Windows 11 SDK` (MSIX 패키징)

```powershell
# 단위 테스트 실행 (235개 케이스)
dotnet test WinHotKey.sln -c Release

# 포터블 ZIP + 설치형 Setup.exe 일괄 빌드
.\scripts\build-release.ps1

# Microsoft Store용 MSIX 패키지 빌드 (로컬 테스트 시 -DevSign 추가)
.\scripts\build-msix.ps1
```

---

## 개발자 응원하기

WinHotKey는 광고 없는 무료 오픈소스 프로젝트입니다. 작업이 편해지셨다면 커피 한 잔으로 개발을 응원해 주실 수 있습니다 ☕

👉 **https://ko-fi.com/hankh855**

---

## 라이선스 및 고지

- 본 프로젝트는 [MIT License](./LICENSE.txt)로 배포되며, *"있는 그대로(AS IS)"* 제공됩니다.
- 사용 중 발생하는 문제 및 외부 앱·서비스의 이용약관 준수 책임은 사용자에게 있습니다.
- 개인정보처리방침은 [PRIVACY.md](./PRIVACY.md), 포함된 오픈소스 구성요소 고지는 [THIRD-PARTY-NOTICES.txt](./THIRD-PARTY-NOTICES.txt)를 참고하세요.
