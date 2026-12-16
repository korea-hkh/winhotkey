# TRD: WinHotKey — 기술 요구사항 정의서

| 항목 | 내용 |
| :--- | :--- |
| 문서 버전 | **Rev 1.13 (v1.3.4 `F-22` 구현·로컬 실기 검증 완료 현행화)** |
| 대상 제품 버전 | v1.0~v1.3.3 (GitHub 구현 완료) / **v1.3.4 (구현·실기·WACK 통과 완료: Microsoft Store 전용 MSIX, Partner Center 제출 대기)** |
| 작성일 | 2026-12-16 |
| 관련 문서 | 제품 요구사항: [PRD.md](./PRD.md) (Rev 1.21) |

> [!NOTE]
> 이 문서는 PRD의 요구사항을 **어떻게** 구현할지 정의합니다. 요구사항 ID(F-xx)는 [PRD.md](./PRD.md)를 따릅니다. PRD와 이 문서가 충돌하면 **PRD가 우선**이며, 이 문서는 구현 중 실측 결과에 따라 갱신합니다.

---

## 1. 범위와 원칙

- **핫패스 비차단**: 단축키 수신 스레드(UI 스레드)에서는 파일 시스템·네트워크·셸 호출을 절대 하지 않는다.
- **순수 로직 분리**: 유효성 검사, 키 캡처 매핑, 키 표시 포맷팅, 경로 정규화, 설정 직렬화, 자동 실행 판단, 드롭 분류, 녹화 상태 머신은 Win32·WPF에 의존하지 않는 순수 코드(`Core/`)로 작성해 단위 테스트한다.
- **외부 의존성 최소화**: 런타임 NuGet 패키지는 `CommunityToolkit.Mvvm` 하나만 사용한다.
- **실측 우선**: §12의 위험 항목(`R-1`~`R-13`)은 해당 Phase 스파이크로 먼저 실측해 이 문서를 확정·갱신한다.

---

## 2. 기술 스택

| 영역 | 선택 | 비고 |
| :--- | :--- | :--- |
| 언어 / 런타임 | C# 14 / **.NET 10 LTS** (`net10.0-windows`, **(v1.3.4 MSIX 빌드 조건부** `net10.0-windows10.0.19041.0`)) | 지원 종료 2028-11 · 비패키지 배포 용량 증가 `0 MB` 격리 |
| UI | **WPF** + 내장 Fluent 테마 (`ThemeMode="System"`) | 실험적 API 경고 `WPF0001` 억제 |
| MVVM | `CommunityToolkit.Mvvm` | 소스 생성기로 보일러플레이트 제거 |
| 트레이 | `System.Windows.Forms.NotifyIcon` | `UseWindowsForms=true` |
| 전역 단축키 | Win32 `RegisterHotKey` / `UnregisterHotKey` (키보드, `MOD_NOREPEAT`) + **(v1.3)** 지연 활성화 전용 스레드 `WH_MOUSE_LL` (마우스 측면·휠 버튼) | 마우스 항목 0개 시 훅 미설치(Zero-Overhead) |
| 직렬화 | `System.Text.Json` + **Source Generation** (`AppJsonSerializerContext`) | 콜드 스타트·메모리 최적화 + `[JsonExtensionData]` 호환 |
| 자동 실행 / 패키지 감지 | `Microsoft.Win32.Registry` (비패키지 HKCU) + **(v1.3.4)** `GetCurrentPackageFullName` P/Invoke & 조건부 WinRT `StartupTask` (MSIX) | `IStartupService` 추상화로 환경별 전략 분리 |
| 테스트 | xUnit (`WinHotKey.Tests`) | |
| DI | 사용 안 함 — `App.xaml.cs`에서 수동 구성 | 서비스 10개 내외 |

### 2.1 프로젝트 설정 (`src/WinHotKey/WinHotKey.csproj`)
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <!-- v1.3.4 F-22: MSIX 빌드(-p:IsMsixBuild=true)에서만 WinRT StartupTask/AppInstance 투영 활성화 (비패키지 용량 증가 0 MB) -->
    <IsMsixBuild Condition="'$(IsMsixBuild)' == ''">false</IsMsixBuild>
    <TargetFramework Condition="'$(IsMsixBuild)' != 'true'">net10.0-windows</TargetFramework>
    <TargetFramework Condition="'$(IsMsixBuild)' == 'true'">net10.0-windows10.0.19041.0</TargetFramework>
    <TargetPlatformMinVersion Condition="'$(IsMsixBuild)' == 'true'">10.0.19041.0</TargetPlatformMinVersion>
    <DefineConstants Condition="'$(IsMsixBuild)' == 'true'">$(DefineConstants);MSIX_PACKAGED</DefineConstants>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <ApplicationIcon>Assets\app.ico</ApplicationIcon>
    <!-- WPF ThemeMode는 .NET 10에서 [Experimental("WPF0001")], WPF 앱의 manifest DPI 설정에 대한 WFO0003 억제 -->
    <NoWarn>$(NoWarn);WPF0001;WFO0003</NoWarn>
    <AssemblyName>WinHotKey</AssemblyName>
    <RootNamespace>WinHotKey</RootNamespace>
    <SatelliteResourceLanguages>ko;en</SatelliteResourceLanguages>
    <Version>1.3.4</Version> <!-- 단일 출처: 런타임 UI·로그 버전은 어셈블리 메타데이터에서 자동 조회 (MSIX는 4자리 1.3.4.0 자동 생성) -->
  </PropertyGroup>
  <ItemGroup>
    <!-- WPF와 이름 충돌 방지 (Application, MessageBox, Point, Color, Brush 등) -->
    <Using Remove="System.Windows.Forms" />
    <Using Remove="System.Drawing" />
    <Using Include="System.IO" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="WinHotKey.Tests" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
  </ItemGroup>
</Project>
```
- **비패키지 빌드(`IsMsixBuild=false`, 기본값)**: `net10.0-windows`를 그대로 유지하므로 `WinHotKey.Tests`(`net10.0-windows`)와 100% 호환되며, 기존 포터블 ZIP·설치형 `Setup.exe`에 `WinRT.Runtime.dll`·`Microsoft.Windows.SDK.NET.dll`이 포함되지 않아 배포 크기 증가(`0 MB`)가 없다.
- **MSIX 빌드(`-p:IsMsixBuild=true`)**: `net10.0-windows10.0.19041.0` + `MSIX_PACKAGED` 상수가 활성화되어 `MsixStartupService`와 `ActivationKind.StartupTask` 분기가 컴파일된다.

### 2.2 애플리케이션 매니페스트 (`src/WinHotKey/app.manifest`)
```xml
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="asInvoker" uiAccess="false" />
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <!-- Windows 10 / Windows 11 -->
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" />
    </application>
  </compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
</assembly>
```
- 앱은 **항상 일반 권한(`asInvoker`)**으로 실행한다. 관리자 권한으로 실행하면 탐색기에서의 드래그 앤 드롭이 UIPI에 막힌다.

---

## 3. 아키텍처

### 3.1 모듈 구성
```mermaid
flowchart TB
    subgraph UI ["UI 스레드 (WPF Dispatcher / Main STA)"]
        APP["App 구성 루트<br/>(Lazy MainWindow + Exit/SessionEnding)"]
        MW["MainWindow + ViewModels (지연 생성)"]
        REC["HotkeyRecorderBox<br/>(RecordingSession 4상태 FSM)"]
        PICK["ScreenPickerSession<br/>(모니터별 물리 좌표 오버레이)"]
        OSD["OsdFeedbackService<br/>(OsdOverlayWindow 650ms)"]
        MSG["HiddenMessageWindow<br/>(숨김 최상위 창 — WM_HOTKEY / WM_DEVICECHANGE / 절전·잠금)"]
        HK["GlobalHotkeyService<br/>(키보드 + 마우스 통합 파사드 / ApplyAll + SuspendReason)"]
        TRAY["TrayIconService (NotifyIcon)"]
    end

    subgraph Core ["순수 로직 Core/ (단위 테스트 대상, WPF·Win32 비의존)"]
        VAL["HotkeyValidator (키보드 + 마우스 수식 키 필수)"]
        MAP["KeyCaptureMapper & KeyFormatter"]
        MOUSE["MouseTriggerMatcher (v1.3 다운/업 쌍 소비)"]
        NORM["PathNormalizer & UrlNormalizer"]
        CLICK["ClickTargetSpec & ExplorerPathMatcher"]
        SER["ConfigSerializer (v1→v2) + ConfigImportPlanner"]
        SUP["StartupDecision & StartupTaskMapper (v1.3.4)<br/>& WindowBoundsValidator"]
        DROP["DropClassifier & AppSearchMatcher"]
        ORDER["ListOrderHelper & BatchDeletePreviewFormatter (v1.3.2)"]
        FSM["RecordingSession & Localization/Strings"]
    end

    subgraph BG ["백그라운드 / 격리 스레드"]
        MHOOK["DedicatedMouseHookThread (v1.3)<br/>(지연 생성 전용 메시지 스레드 WH_MOUSE_LL)"]
        LAUNCH["LaunchCoordinator<br/>(6종 실행 전략 + 항목별 단일 비행 + 격리 STA 상한 8)"]
        PATH["PathHealthService<br/>(폴더·앱·URL·화면범위 상태 확인)"]
        APPS["InstalledAppsService<br/>(설치된 앱 캐싱)"]
        CFG["ConfigService (Portable/Standard/Store)<br/>(300ms 디바운스 + 단일 writer + AtomicFileWriter)"]
        START["IStartupService<br/>(StartupService HKCU / MsixStartupService WinRT)"]
        SI["SingleInstanceService<br/>(Local\\Mutex + SID ACL NamedPipe 서버)"]
        LOG["LoggingService (비동기 큐 + 단일 소비 스레드)"]
    end

    MSG -->|"WM_HOTKEY(id)"| HK
    MHOOK -->|"MouseTriggerMatcher"| MOUSE
    MHOOK -->|"HotkeyPressed(itemId)"| HK
    HK -->|"SyncBindings / Stop"| MHOOK
    HK -->|"HotkeyPressed(itemId)"| LAUNCH
    LAUNCH -->|"성공(ActionKind)"| OSD
    LAUNCH -->|"실패/지연"| PATH
    MSG -->|"WM_DEVICECHANGE"| PATH
    REC --> MAP
    REC --> VAL
    REC --> FSM
    REC --> HK
    PICK --> HK
    PICK --> CLICK
    MW --> PICK
    MW --> APPS
    MW --> CFG
    MW --> START
    MW --> NORM
    MW --> DROP
    MW --> ORDER
    CFG --> SER
    START --> SUP
    TRAY --> LAUNCH
    TRAY --> APP
    SI -->|"ACTIVATE"| APP
    APP --> MW
```

### 3.2 실행 전략 구조 (`IFolderLaunchStrategy`, v1.0~v1.2)
```csharp
public enum LaunchMode { NewWindow, FocusExisting }
public enum LaunchActionKind { Opened, Focused, Minimized, Clicked, Failed }

public sealed record LaunchResult(
    bool Success,
    PathStatus ObservedStatus,
    int? Win32ErrorCode = null,
    string? ErrorMessage = null,
    LaunchActionKind ActionKind = LaunchActionKind.Opened);

public interface IFolderLaunchStrategy
{
    // 격리된 백그라운드 STA 스레드에서 호출됨.
    LaunchResult Launch(string expandedPath);
}
```
`LaunchCoordinator`는 항목의 `type`과 유효 실행 모드(`item.LaunchMode ?? settings.DefaultLaunchMode`)에 따라 아래 6종 전략 중 하나를 선택한다.

| 항목 `type` | 실행 모드 | 전략 구현체 | 동작 |
| :--- | :--- | :--- | :--- |
| `folder` | `newWindow` | `ShellExecuteLaunchStrategy` | 디렉터리 검증 + `ShellExecute` 새 창 |
| `folder` | `focusExisting` | `FocusOrOpenFolderStrategy` (F-11) | `IShellWindows` 탐색(활성 탭 우선) → 기존 창 포커스, 없으면 새 창 위임 |
| `app` | `newWindow` | `AppLaunchStrategy` (F-14) | `shell:AppsFolder\<AUMID>` 또는 `.exe`/`.lnk` 실행 |
| `app` | `focusExisting` | `FocusOrToggleAppStrategy` (F-14) | 실행 중인 `.exe` 창 포커스↔최소화 토글, 아니면 `AppLaunchStrategy` 위임 |
| `url` | — | `UrlLaunchStrategy` | `http`/`https` 검증 후 기본 브라우저로 열기 |
| `click` | — | `ScreenClickLaunchStrategy` (F-16) | 수식 키 해제 대기/주입 → 좌표 범위 확인 → `SendInput` 클릭(+커서 복귀) |

실행 성공 시 `LaunchSucceeded(item, ActionKind)` 이벤트를 UI 스레드로 전달해 상단 OSD 배너(`OsdFeedbackService`)를 표시한다.

### 3.3 스레딩 모델 및 동기화 규칙
| 스레드 | 담당 | 금지 사항 |
| :--- | :--- | :--- |
| **UI 스레드 (Main STA)** | WPF, `HiddenMessageWindow`, `RegisterHotKey`/`UnregisterHotKey`, 트레이, ViewModel | **파일 I/O, `Directory.Exists`, `Process.Start`, 블로킹 대기, `WH_MOUSE_LL` 직접 설치** |
| **전용 마우스 훅 스레드** *(v1.3, 지연 생성 0~1개, Background)* | `SetWindowsHookExW(WH_MOUSE_LL)` + 경량 `GetMessage` 루프 + `MouseTriggerMatcher` 판정 | **무거운 연산·파일 I/O·동기 UI 호출 금지** (발동은 `Dispatcher.BeginInvoke`로 비동기 위임) |
| **격리 실행 STA 스레드** *(항목당 최대 1개, 동시 상한 8, Background)* | 워커 내부 디렉터리 검증 + `ShellExecute` | WPF UI 객체 직접 수정 (결과는 `Dispatcher.BeginInvoke`로 전달) |
| **경로 확인 스레드** *(정규화 경로당 최대 1개, Background)* | `Directory.Exists` (스레드 풀 고갈 방지) | UI 객체 직접 수정 |
| **설정 writer** *(단일 직렬 `Task`)* | `AtomicFileWriter` 파일 기록 | UI 객체 접근 (UI 스레드에서 만든 `byte[]` 스냅샷만 소비) |
| **Pipe 서버** *(async loop)* | 단일 인스턴스 IPC 수신 | UI 직접 호출 (`Dispatcher` 마샬링) |
| **로거** *(단일 소비 스레드)* | 로그 파일 기록 및 롤링 | 예외 전파 금지 |

> [!IMPORTANT]
> **Win32 스레드 친화성 규칙**: `RegisterHotKey`와 `UnregisterHotKey`는 반드시 `HiddenMessageWindow`를 생성한 **UI STA 스레드**에서 호출해야 합니다. `GlobalHotkeyService` 진입부에서 `Dispatcher.CheckAccess()` 검증을 강제합니다.

### 3.4 솔루션 구조 (v1.3.4 계획 기준)
```text
hotkey/
├── WinHotKey.sln
├── README.md / README.txt / LICENSE.txt / THIRD-PARTY-NOTICES.txt
├── PRIVACY.md                              # (v1.3.4 F-22) Microsoft Store 심사 필수 한/영 개인정보처리방침
├── installer/
│   └── WinHotKey.iss                       # F-15 Inno Setup 6 사용자 단위 설치 스크립트
├── packaging/
│   └── msix/                               # (v1.3.4 F-22) Microsoft Store MSIX 패키지 리소스
│       ├── Package.appxmanifest.template   # 매개변수화 매니페스트 (runFullTrust + uap5:StartupTask)
│       └── Assets/                         # StoreLogo · Square44/150 · Wide310x150 · targetsize PNG 세트
├── scripts/
│   ├── build-release.ps1                   # 테스트 + GitHub 포터블 ZIP + Setup.exe 일괄 빌드 스크립트
│   ├── generate-msix-assets.ps1            # (v1.3.4 F-22) 폴더+번개 엠블럼 기반 MSIX 필수 PNG 일괄 생성
│   └── build-msix.ps1                      # (v1.3.4 F-22) MSIX publish + makepri + makeappx (+선택적 -DevSign)
├── docs/
│   ├── PRD.md
│   ├── TRD.md
│   ├── perf-v1.0.md
│   └── store-submission.md                 # (v1.3.4 F-22) Store 심사 사유서(runFullTrust/훅/1회 클릭)·메타데이터·WACK 체크리스트
├── src/WinHotKey/
│   ├── WinHotKey.csproj                    # + (v1.3.4) 조건부 IsMsixBuild (net10.0-windows10.0.19041.0 + MSIX_PACKAGED)
│   ├── app.manifest
│   ├── App.xaml / App.xaml.cs              # 구성 루트, Lazy MainWindow, (v1.3.4) ActivationKind.StartupTask 판별, Exit/SessionEnding
│   ├── Assets/                             # app.ico, tray.ico, tray-paused.ico
│   ├── Core/                               # 순수 로직 — WPF/Win32/WinRT 참조 금지
│   │   ├── StatusEnums.cs                  # HotkeyStatus, PathStatus, LaunchMode, LaunchActionKind
│   │   ├── KeyCombination.cs               # + (v1.3) VkMButton/VkXButton1/2, IsMouseButton
│   │   ├── KeyCaptureMapper.cs             # + (v1.3) MapMouseButton
│   │   ├── KeyFormatter.cs                 # + (v1.3) 비개발자 친화 마우스 뒤로/앞으로/휠 클릭 표기
│   │   ├── HotkeyValidator.cs              # + (v1.3) 마우스 버튼 수식 키 필수 규칙
│   │   ├── MouseTriggerMatcher.cs          # (v1.3) 다운/업 쌍 소비·Win 차단·가상 입력 필터·디바운스
│   │   ├── AppVersionInfo.cs               # (v1.3.2) 어셈블리 메타데이터 기반 버전 단일 출처 조회
│   │   ├── ListOrderHelper.cs              # (v1.3.2) 단일/다중 항목 드래그·키보드 순서 이동 순수 로직
│   │   ├── BatchDeletePreviewFormatter.cs  # (v1.3.2) 다중 삭제 확인 창 미리보기(최대 5개 + 외 N개) 순수 포맷터
│   │   ├── PathNormalizer.cs
│   │   ├── UrlNormalizer.cs                # http/https 검증, .url 파싱
│   │   ├── ClickTargetSpec.cs              # F-16 click:// 스펙, 범위 판정, 가상 데스크톱 정규화
│   │   ├── ExplorerPathMatcher.cs          # F-11 탐색기 경로·활성 탭 매칭
│   │   ├── WindowBoundsValidator.cs        # F-12 멀티 모니터 창 위치 안전 복원
│   │   ├── AppSearchMatcher.cs             # F-14 앱 검색·한글 초성 매칭
│   │   ├── DropClassifier.cs               # 폴더 / .exe / .lnk / .url / 웹 URL 분류
│   │   ├── StartupDecision.cs              # 비패키지 HKCU Run·StartupApproved 순수 판정
│   │   ├── StartupTaskMapper.cs            # (v1.3.4 F-22) MSIX StartupTaskState 5상태 → UI 안내·버튼 표시 순수 매핑
│   │   ├── RecordingSession.cs
│   │   ├── Localization/
│   │   │   └── Strings.cs                  # 한국어/English 실시간 리소스 전환 (v1.3.4: 후원 키 제거, 스토어/시작앱 키 추가)
│   │   └── Config/
│   │       ├── AppConfig.cs                # (v1.3) schemaVersion=2, minAppVersion, 4종 type
│   │       ├── ConfigSerializer.cs         # AppJsonSerializerContext + 마이그레이션 파이프라인
│   │       ├── SchemaV1ToV2Migration.cs    # (v1.3) v1 → v2 무손실 자동 마이그레이션
│   │       └── ConfigImportPlanner.cs      # JSON 내보내기/가져오기(병합·덮어쓰기) 보안 검증
│   ├── Native/
│   │   ├── NativeMethods.cs                # RegisterHotKey, 키보드, IShellLinkW 등 P/Invoke
│   │   ├── PackageIdentityInterop.cs       # (v1.3.4 F-22) kernel32 GetCurrentPackageFullName P/Invoke (Zero WinRT)
│   │   ├── INativeHotkeyApi.cs             # 단위 테스트용 추상화
│   │   ├── INativeMouseHookApi.cs          # (v1.3) 마우스 훅 단위 테스트용 추상화
│   │   ├── HiddenMessageWindow.cs          # 숨김 최상위 메시지 창 (+ 절전/잠금 복귀 알림)
│   │   ├── DedicatedMouseHookThread.cs     # (v1.3) 전용 경량 스레드 WH_MOUSE_LL + Alt 마스킹
│   │   ├── ExplorerInterop.cs              # F-11 IShellWindows / 포그라운드 창 Win32
│   │   ├── MonitorInterop.cs               # F-12 모니터 WorkArea DIP 조회
│   │   └── ScreenClickInterop.cs           # F-16 SendInput 클릭, 수식 키/마우스 버튼 해제 대기
│   ├── Services/
│   │   ├── GlobalHotkeyService.cs          # 키보드 + 마우스 통합 ApplyAll + SuspendReason
│   │   ├── LaunchCoordinator.cs
│   │   ├── ShellExecuteLaunchStrategy.cs
│   │   ├── FocusOrOpenFolderStrategy.cs    # F-11 폴더 포커스 + F-14 FocusOrToggleAppStrategy
│   │   ├── AppLaunchStrategy.cs            # F-14 앱 실행 (AUMID / .exe / .lnk)
│   │   ├── UrlLaunchStrategy.cs            # URL 실행
│   │   ├── ScreenClickLaunchStrategy.cs    # F-16 화면 클릭 실행
│   │   ├── ScreenPickerSession.cs          # F-16 멀티 모니터 좌표 피커 세션
│   │   ├── WindowFocusService.cs           # F-11/F-14 창 활성화·최소화 토글
│   │   ├── InstalledAppsService.cs         # F-14 설치 앱 열거·캐싱
│   │   ├── OsdFeedbackService.cs           # F-13 상단 배너 서비스
│   │   ├── PathHealthService.cs            # 폴더·앱·URL·화면범위 상태 확인 (+DisplaySettingsChanged)
│   │   ├── ConfigService.cs                # + (v1.3.4) StorageMode.Store 분기
│   │   ├── AtomicFileWriter.cs
│   │   ├── SingleInstanceService.cs
│   │   ├── IStartupService.cs              # (v1.3.4 F-22) 비동기 자동 실행 추상화 인터페이스
│   │   ├── StartupService.cs               # 비패키지 HKCU Run + StartupApproved 구현
│   │   ├── MsixStartupService.cs           # (v1.3.4 F-22, #if MSIX_PACKAGED) WinRT StartupTask 구현
│   │   ├── TrayIconService.cs
│   │   └── LoggingService.cs               # + (v1.3.4) Store 모드 portable-logs.flag 탐색 생략
│   ├── ViewModels/
│   │   ├── MainViewModel.cs                # + (v1.3.4) 후원 커맨드 제거, Store 배지, OpenStartupSettingsCommand, 창 복귀 비동기 동기화
│   │   └── HotkeyItemViewModel.cs
│   └── Views/
│       ├── MainWindow.xaml(.cs)            # + (v1.3.4) 후원 버튼/스타일 제거, 시작 앱 설정 확인 팝업 연결
│       ├── EditItemDialog.xaml(.cs)        # 폴더·앱·URL 편집/URL 추가 창
│       ├── EditClickItemDialog.xaml(.cs)   # F-16 클릭 항목 편집 창
│       ├── OsdOverlayWindow.xaml(.cs)      # F-13 상단 OSD 배너
│       ├── ScreenPickerOverlayWindow.xaml(.cs) # F-16 모니터별 십자선 피커 오버레이
│       └── Controls/HotkeyRecorderBox.xaml(.cs) # + (v1.3) 창 바깥 시도 시 붉은 강조 + 상단 팝업
└── tests/WinHotKey.Tests/                  # 현행 16개 파일 235개 케이스 (MsixAndStoreComplianceTests 포함)
```

### 3.5 시작 및 종료 순서
**시작 순서**:
1. 시작 모드 판별: 명령줄 파싱(`--minimized`) **또는** **(v1.3.4 `MSIX_PACKAGED`)** `PackageIdentityInterop.IsPackaged`가 `true`일 때 `AppInstance.GetActivatedEventArgs()?.Kind == ActivationKind.StartupTask`(예외 안전 `try/catch`) → 둘 중 하나라도 참이면 `isMinimized = true`
2. `SingleInstanceService` — `Local\Mutex` 획득 실패 시 §8.1 프로토콜 수행 후 종료 (`isMinimized == true`면 파이프 연결 없이 즉시 `exit 0`)
3. **Named Pipe 서버 조기 시작** (Mutex 획득 직후 리스닝 시작 — 빠른 중복 실행 경합 방지; UI 준비 전 도착한 `ACTIVATE`는 플래그로 보류 후 8단계에서 처리)
4. `LoggingService` 시작 (7일 지난 로그 비동기 정리, Store 모드는 `portable-logs.flag` 무시)
5. `ConfigService` — 저장 모드 1회 결정(§7.1: `Store` / `Portable` / `Standard`) → 로드·복구
6. `HiddenMessageWindow` 생성 → `GlobalHotkeyService.ApplyAll()`
7. `TrayIconService` 표시
8. `isMinimized`가 아니거나 3단계에서 보류된 `ACTIVATE`가 있으면 **`MainWindow` 지연 생성 및 표시** (`--minimized` 및 `StartupTask` 로그인 자동 시작 시 `MainWindow` 인스턴스를 생성하지 않음)
9. 백그라운드 착수: `PathHealthService.CheckAll()`, `IStartupService.ReconcileAsync()`
10. 로그: `startup.complete elapsed_ms=... mode=... packaged=...` (콜드 스타트 측정점, §10)

**종료 순서 (`Application.Exit` 및 `Application.SessionEnding` 공통)**:
1. `ConfigService.FlushSync(timeoutMs: 3000)` (`dirty` 상태면 동기 저장 시도)
2. `GlobalHotkeyService.Dispose()` (모든 `UnregisterHotKey` + **(v1.3)** `DedicatedMouseHookThread.Dispose()` [`UnhookWindowsHookEx` + `PostThreadMessage(WM_QUIT)` + 최대 500ms 스레드 Join] + `HiddenMessageWindow.Dispose()` [`WTSUnRegisterSessionNotification` 쌍 해제 포함])
3. `SingleInstanceService.Dispose()` (Pipe 서버 중지 + Mutex 해제)
4. `TrayIconService.Dispose()` (`NotifyIcon.Visible = false` → `Dispose()`, 유령 아이콘 방지)
5. `LoggingService.Dispose()` (큐 잔여 로그 플러시)

---

## 4. 전역 단축키 엔진 (F-04, F-08)

### 4.1 숨김 최상위 메시지 창 (`HiddenMessageWindow`)
> [!IMPORTANT]
> **`HWND_MESSAGE` 대신 숨김 최상위 창을 사용한다.** Win32 규격상 `HWND_MESSAGE` 메시지 전용 창은 `WM_DEVICECHANGE` 같은 **브로드캐스트 메시지를 수신하지 못한다.** 따라서 `ParentWindow = IntPtr.Zero`, 크기 `0×0`, `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` 스타일로 생성하되 **절대 `ShowWindow`를 호출하지 않는 숨김 최상위 `HwndSource`**를 사용한다.

- 작업표시줄과 `Alt+Tab` 목록에 전혀 노출되지 않으며, `MainWindow`의 숨김·지연 생성·재생성과 수명이 완전히 독립된다.
- 처리 메시지:
  - `WM_HOTKEY (0x0312)` → `HotkeyTriggered(int hotkeyId)`
  - `WM_DEVICECHANGE (0x0219)` → `DeviceChanged` (드라이브 연결/해제 감지)
  - **(v1.3)** `WM_POWERBROADCAST (0x0218)` (`PBT_APMRESUMEAUTOMATIC` / `PBT_APMRESUMESUSPEND`) → `PowerResumed` (`WH_MOUSE_LL` 자가 재설치 트리거)
  - **(v1.3)** `WM_WTSSESSION_CHANGE (0x02B1)` (`WTS_SESSION_UNLOCK`) → `SessionUnlocked` (`WTSRegisterSessionNotification` best-effort 등록 + `Dispose()` 시 `WTSUnRegisterSessionNotification` 쌍 해제)

### 4.2 Win32 등록 명세
```csharp
internal static class NativeMethods
{
    public const int WM_HOTKEY = 0x0312;
    public const int WM_DEVICECHANGE = 0x0219;
    public const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000; // 모든 등록에 필수 포함

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(nint hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("user32.dll")]
    public static extern nint GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern uint MapVirtualKeyExW(uint uCode, uint uMapType, nint dwhkl);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetKeyNameTextW(int lParam, [Out] char[] lpString, int cchSize);
}
```
- 모든 `RegisterHotKey` 호출에 `MOD_NOREPEAT`를 포함한다.
- 단축키 ID는 `1..0xBFFF` 범위에서 순차 할당하고 `id ↔ itemId` 양방향 사전으로 관리한다.
- 실패 시 `Marshal.GetLastPInvokeError()`를 로그(`hotkey.register_failed`)에 남긴다.
- **보조 디바운스**: 같은 항목의 `WM_HOTKEY`가 200ms 이내에 재수신되면 무시한다 (`Stopwatch.GetTimestamp()` 기준).
- *(참고: v1.3 마우스 훅·세션 알림 전용 P/Invoke — `SetWindowsHookExW`, `UnhookWindowsHookEx`, `CallNextHookEx`, `GetAsyncKeyState`, `PostThreadMessageW`, `PeekMessageW`, `GetCurrentThreadId`, `SendInput`, `WTSRegisterSessionNotification`, `WTSUnRegisterSessionNotification` — 는 각각 `Native/DedicatedMouseHookThread.cs`, `Native/HiddenMessageWindow.cs`, `Native/ScreenClickInterop.cs`에 기능별로 분리 배치한다.)*

### 4.3 집합 기반 재적용(`ApplyAll`) + 중첩 일시 해제(`SuspendReason`)
등록 상태는 부분 수정 로직을 흩뿌리지 않고 항상 **"원하는 활성 집합 전체를 재적용(`ApplyAll`)"**한다. 동시에 트레이 `일시 중지`와 레코더 `녹화 중`이 겹칠 때 상태가 꼬이지 않도록 **`SuspendReason` 플래그**로 중첩 일시 해제를 관리한다.

```csharp
[Flags]
public enum SuspendReason
{
    None      = 0,
    UserPause = 1 << 0, // 트레이 '단축키 일시 중지'
    Recording = 1 << 1, // 단축키 녹화 중
    Picking   = 1 << 2, // v1.2: 화면 좌표 피커 진행 중
}

public interface IGlobalHotkeyService : IDisposable
{
    SuspendReason ActiveSuspensions { get; }
    bool IsSuspended => ActiveSuspensions != SuspendReason.None;
    event Action<Guid>? HotkeyPressed;

    // desired를 저장해 두고, 일시 중지 상태가 아니면 즉시 전체 해제 후 재등록. 실패한 itemId 목록 반환.
    IReadOnlyList<Guid> ApplyAll(IReadOnlyDictionary<Guid, KeyCombination> desired);

    void Suspend(SuspendReason reason);
    // reason을 제거하고, 모든 사유가 해제되면 보류된 desired로 즉시 ApplyAll 수행 후 실패 목록 반환.
    IReadOnlyList<Guid> Resume(SuspendReason reason);
}
```
| 시나리오 | 동작 |
| :--- | :--- |
| 사용자가 트레이 `일시 중지` 중 단축키 녹화 시작 → 종료 | `Suspend(Recording)` 추가 → 종료 시 `Resume(Recording)`만 제거 → `UserPause`가 남아 있으므로 전역 단축키는 계속 꺼진 상태 유지, `desired`만 최신화 |
| 일반 상태에서 녹화 시작 → 종료 | `Suspend(Recording)` → 확정 시 `desired` 갱신 후 `Resume(Recording)` → 즉시 전체 재등록 및 실패 항목 검사 |
| 화면 좌표 피커 진입 → 완료/취소 (v1.2) | `Suspend(Picking)` 추가 → 피커 종료 시 `Resume(Picking)` 제거 (`UserPause` 보존) |
| 체크박스·삭제·재시도 | 모델 변경 후 `ApplyAll(활성 항목 전체)` 호출 (항목 수 수십 개 이하라 비용 무시 가능) |

### 4.4 잠금·절전·RDP
- `RegisterHotKey` 등록은 세션 잠금·절전·RDP 재연결 후에도 유지되므로 기본 재등록은 두지 않고 `T-07`로 검증한다.
- 단, **v1.3 `WH_MOUSE_LL` 마우스 훅**은 OS 정책·절전 복귀·세션 잠금 해제 시 조용히 해제될 수 있으므로, `HiddenMessageWindow`에서 `WM_POWERBROADCAST`(`PBT_APMRESUMEAUTOMATIC`/`PBT_APMRESUMESUSPEND`) 및 `WTSRegisterSessionNotification`(`WTS_SESSION_UNLOCK`)을 수신해 활성 마우스 항목이 존재할 때 `DedicatedMouseHookThread.ReinstallIfActive()`로 훅을 자가 복구한다.
- `WTSRegisterSessionNotification` 등록은 `try/catch` best-effort로 호출해 원격·제한 세션에서 실패해도 앱 기동에 영향을 주지 않으며, `HiddenMessageWindow.Dispose()`에서 반드시 **`WTSUnRegisterSessionNotification(hwnd)`**를 쌍으로 호출해 핸들 누수를 방지한다.

### 4.5 v1.3 마우스 측면·휠 버튼 전역 훅 엔진 (F-17)
키보드 단축키(`RegisterHotKey`)와 마우스 측면·휠 버튼(`WH_MOUSE_LL`)은 모두 `GlobalHotkeyService` 단일 파사드 아래에서 관리한다. `ApplyAll(desired)`는 `KeyCombination.IsMouseButton` (`VirtualKey is 0x04 or 0x05 or 0x06`) 기준으로 집합을 분리한다.

#### 1) 지연 활성화 · 전용 경량 메시지 스레드 (`DedicatedMouseHookThread` : `INativeMouseHookApi`)
```csharp
public readonly record struct RecordedMouseButtonEvent(
    int VirtualKey,
    bool CtrlDown,
    bool AltDown,
    bool ShiftDown,
    bool WinDown,
    bool IsInsideTargetWindow);

public interface INativeMouseHookApi : IDisposable
{
    event Action<Guid>? MouseHotkeyTriggered; // 반드시 UI Dispatcher 스레드에서 발화
    event Action<RecordedMouseButtonEvent>? RecordingMouseButtonCaptured; // 녹화 가로채기 Down+Up 흡수 완료 시 발화
    bool SyncBindings(IReadOnlyDictionary<Guid, KeyCombination> mouseBindings); // 빈 사전(+비녹화)이면 즉시 Stop()
    void Stop(); // 일반 감지 중지 (녹화 가로채기 중이 아니면 스레드까지 해제)
    void ReinstallIfActive();
    void StartRecordingIntercept(nint targetWindowHwnd); // 타 프로세스 창 위 포함 녹화 전용 가로채기
    void StopRecordingIntercept(); // 녹화 가로채기 종료 (활성 바인딩 없으면 스레드까지 해제)
}
```
- **Zero-Overhead 지연 생성**: `mouseBindings.Count == 0`이거나 `GlobalHotkeyService.IsSuspended`(`UserPause | Recording | Picking`) 상태이고 녹화 가로채기 중이 아니면 `Stop()`으로 `UnhookWindowsHookEx` + `PostThreadMessage(WM_QUIT)`을 호출해 훅과 스레드를 완전히 정리한다.
- **결정론적 시작·종료 동기화 (`PostThreadMessage` 레이스 차단)**:
  - 스레드 진입 직후 `PeekMessageW(..., PM_NOREMOVE)`로 Win32 메시지 큐를 선행 생성하고 `GetCurrentThreadId()`를 기록한 뒤 `SetWindowsHookExW`를 호출한다.
  - 설치 완료(성공/실패 `bool` + `nativeThreadId`)를 `ManualResetEventSlim`으로 호출 스레드에 신호해야 `SyncBindings()`가 정확한 성공 여부를 반환하고, 직후 `Stop()`이 호출돼도 `PostThreadMessageW(nativeThreadId, WM_QUIT, ...)` 실패로 인한 좀비 스레드가 발생하지 않는다.
- **단일 파일 `hMod` & GC 수명 안전**:
  - `PublishSingleFile=true` 환경에서 `Marshal.GetHINSTANCE` 실패를 피하기 위해 `SetWindowsHookExW(WH_MOUSE_LL = 14, _hookProc, nint.Zero, 0)`을 사용한다.
  - `LowLevelMouseProc` 델리게이트는 인스턴스 필드(`_hookProc`)에 강한 참조로 고정하고, 스레드 루프 종료 후 `UnhookWindowsHookEx` 완료 시점까지 `GC.KeepAlive(_hookProc)`으로 `CallbackOnCollectedDelegate` 크래시를 원천 차단한다.
- **UI 스레드 격리 및 스레드 경계 계약**:
  - `WH_MOUSE_LL`은 전용 백그라운드 스레드(`WinHotKey-MouseHook`)에서 동작하므로 메인 창에 `OpenFileDialog`/`MessageBox`가 열려도 커서 끊김과 `LowLevelHooksTimeout` 강제 해제가 발생하지 않는다.
  - 매칭된 항목의 발동 이벤트(`MouseHotkeyTriggered`)와 녹화 캡처 이벤트(`RecordingMouseButtonCaptured`)는 반드시 **`Dispatcher.BeginInvoke`로 UI 스레드에 마샬링한 뒤 발화**해 `MainViewModel`의 WPF `ObservableCollection` 스레드 안전성을 보장한다.
  - `SyncBindings` · `Stop` · `ReinstallIfActive` 호출 시 반드시 `MouseTriggerMatcher.ResetTransientState()`를 호출해 훅 재시작·일시 중지 직후 `swallowedDown` 플래그가 고착되는 현상을 방지한다.
- **훅 설치 실패 처리**: `SetWindowsHookExW` 실패(`nint.Zero`) 시 로그(`mousehook.install_failed`)를 남기고 `SyncBindings`가 `false`를 반환 → `GlobalHotkeyService`는 해당 마우스 항목 ID들을 `failed` 목록에 포함해 UI에서 `충돌/오류 + 재시도`로 표시한다.

#### 2) 순수 매칭 상태 머신 (`Core/MouseTriggerMatcher.cs`)
```text
훅 콜백 진입(nCode >= 0):
  1. msg가 WM_MBUTTONDOWN(0x0207)/WM_MBUTTONUP(0x0208)/WM_XBUTTONDOWN(0x020B)/WM_XBUTTONUP(0x020C)이 아니면
     → 즉시 CallNextHookEx 반환 (1000Hz 이동·좌/우클릭·휠 스크롤 무지연)
  2. (flags & (LLMHF_INJECTED | LLMHF_LOWER_IL_INJECTED)) != 0 → 즉시 통과 (F-16 SendInput 자기 재귀 차단)
  3. 가상 키 매핑:
     - WM_MBUTTONDOWN / WM_MBUTTONUP → VK_MBUTTON (0x04)
     - WM_XBUTTONDOWN / WM_XBUTTONUP → HIWORD(mouseData): XBUTTON1(1) → VK 0x05, XBUTTON2(2) → VK 0x06, 그 외 → 통과
  4. ButtonUp (WM_MBUTTONUP / WM_XBUTTONUP):
     - swallowedDown[vk] == true이면 swallowedDown[vk] = false로 초기화하고
       현재 수식 키 상태와 무관하게 즉시 (nint)1 반환 (수식 키 선해제 시 브라우저 뒤로가기·자동 스크롤 누수 0%)
     - 아니면 통과
  5. ButtonDown (WM_MBUTTONDOWN / WM_XBUTTONDOWN):
     - LWin / RWin 중 하나라도 눌림 → 즉시 통과 (Win 키 혼입 오발동 차단)
     - Ctrl / Alt / Shift 상태 조회 → Modifiers == None이면 즉시 통과 (단독 입력 차단)
     - 등록된 mouseBindings에서 (Modifiers, vk) 일치 항목 검색:
       - 불일치 → 통과
       - 일치:
         a) swallowedDown[vk] = true
         b) Alt 포함 조합이면 훅 스레드에서 동기적으로 메뉴 마스킹 키(INPUT_KEYBOARD, VK 0xE8 다운/업, Q-6 실측 확정)를 즉시 1회 SendInput 주입 (~0.05ms, 키보드 입력이라 마우스 훅 재진입 없음 — Alt 키업보다 반드시 선행 도착 보장)
         c) 훅 스레드 단독 소유 디바운스(200ms) 통과 시 Dispatcher.BeginInvoke로 MouseHotkeyTriggered(itemId) 비동기 전달
         d) (nint)1 반환 (다운 이벤트 흡수)
```
- **스레드 안전성**: 바인딩 사본은 불변 스냅샷(`volatile IReadOnlyDictionary<(HotkeyModifier, int), Guid>`)으로 교체하고, 200ms 디바운스 타임스탬프와 `swallowedDown` 상태는 훅 스레드 전용 `MouseTriggerMatcher`가 단독 소유해 락 경합과 UI 스레드 딕셔너리 동시 접근을 원천 제거한다.

---

## 5. 단축키 녹화와 유효성 검사 (F-03, F-05)

### 5.1 키 캡처 (`HotkeyRecorderBox` + `KeyCaptureMapper`)
`HotkeyRecorderBox`의 `PreviewKeyDown`에서 처리하고 녹화 중에는 **항상 `e.Handled = true`**로 설정한다 (`Alt`·`F10` 시스템 메뉴 활성화, `Tab` 포커스 이동 차단).

```csharp
Key key = e.Key switch
{
    Key.System       => e.SystemKey,        // Alt 조합
    Key.ImeProcessed => e.ImeProcessedKey,  // 한글 IME 활성 상태
    _                => e.Key
};
```
- 컨트롤에 `InputMethod.IsInputMethodEnabled="False"`를 지정해 IME 조합 진입을 1차 차단하고, 첫 키 입력에 발생할 수 있는 `ImeProcessed`를 2차 폴백으로 처리한다.
- 수식 키 자체(`LeftCtrl`, `RightCtrl`, `LeftAlt`, `RightAlt`, `LeftShift`, `RightShift`)만 눌린 경우 프리뷰만 갱신하고 대기한다.
- `LWin`, `RWin`, `HangulMode`(VK `0x15`), `HanjaMode`(VK `0x19`), `Apps`, `PrintScreen`, `Pause`, `CapsLock`, `NumLock`, `ScrollLock`, `DeadCharProcessed`는 무시한다.
- 수식 키는 `Keyboard.Modifiers`에서 `Control`, `Alt`, `Shift`만 추출한다 (`Windows` 무시).
- 가상 키 코드는 `KeyInterop.VirtualKeyFromKey(key)`로 변환한다.
- 변환 로직은 `Core/KeyCaptureMapper.cs`(순수 함수: `(Key, ModifierKeys) → CaptureAction`, v1.3: `MapMouseButton(vk, ctrl, alt, shift, win)`)로 분리해 단위 테스트한다.

#### 5.1.1 v1.3 마우스 측면·휠 버튼 녹화 및 창 외부 시도 안내 (`DedicatedMouseHookThread` 녹화 가로채기 + `HotkeyRecorderBox`)
- **Win32 `SetCapture` 제약 우회**: Win32 규격상 `Mouse.Capture`(`SetCapture`)는 마우스 버튼이 이미 눌려 있지 않으면 **다른 프로세스 창(바탕화면·Chrome 등) 위의 클릭을 수신하지 못한다.** 따라서 녹화 진입(`IsRecording == true`) 시 `GlobalHotkeyService.Suspend(SuspendReason.Recording)`으로 일반 단축키 발동을 끈 뒤, `DedicatedMouseHookThread.StartRecordingIntercept(mainWindowHwnd)`로 **녹화 전용 `WH_MOUSE_LL` 가로채기 모드**를 활성화한다.
- **녹화 가로채기 모드 처리 규칙 (`WM_MBUTTONDOWN/UP`, `WM_XBUTTONDOWN/UP`)**:
  - **`Down` 이벤트**: `MSLLHOOKSTRUCT.pt`(물리 픽셀)와 `GetWindowRect(mainWindowHwnd)`를 직접 비교해 `IsInsideTargetWindow`를 판정하고 `(vk, ctrl, alt, shift, win, isInside)`를 스냅샷한 뒤 `(nint)1` 반환(창 내부/외부 무관 아래 앱 누수 0%; 창 내부 `Alt` 조합 시 `VK 0xE8` 메뉴 마스킹 동시 주입).
  - **`Up` 이벤트**: 스냅샷이 있는 버튼의 `Up`도 `(nint)1`로 완전히 흡수한 직후 `Dispatcher.BeginInvoke`로 UI 스레드(`RecordingMouseButtonCaptured`)에 전달한다.
    - `IsInsideTargetWindow == true` → `KeyCaptureMapper.MapMouseButton` → `MainViewModel.HandleActiveRecorderCapture`로 검증·저장(단독 입력 차단·중복 시 녹화 가로채기 유지).
    - `IsInsideTargetWindow == false` *(단독 클릭 포함)* → 녹화 취소(기존 단축키 유지) + `HotkeyItemViewModel.ShowOutsideMouseWarning()` 호출.
- **일반 좌/우클릭**: `WH_MOUSE_LL`은 좌/우클릭을 그대로 통과시키며, 창 내부에서는 `MainWindow.PreviewMouseDown`이 녹화 중인 `HotkeyRecorderBox` 내부 좌클릭만 유지하고 창 내부 타 영역 클릭은 첫 클릭 소비 후 조용히 취소한다. 창 바깥 좌/우클릭은 `Deactivated`로 자연 취소된다.
- **외부 시도 경고 UI (`IsOutsideMouseWarning` — `IsConflict`와 분리)**:
  - `IsConflict`와 분리해 `⚠` 아이콘·`재시도` 버튼이 잘못 노출되지 않도록 하며, `IsOutsideMouseWarning == true`일 때 `HotkeyRecorderBox` 테두리·배경만 붉게 강조하고 **버튼 위(`Placement="Top"`, `VerticalOffset="-6"`) 팝업**으로 `"마우스 버튼은 WinHotKey 창 내부에서 입력해 주세요"`(영문: `"Please press mouse buttons inside the WinHotKey window"`) 안내를 3초(`DispatcherTimer`) 동안 표시한다.
- **모든 이탈 경로 정리 보장**: `Esc`, 15초 타임아웃, `PendingConfirm` 경고 모달 진입 직전, 커밋, `Idle`, `Deactivated`, `Closing` 등 모든 이탈 경로에서 반드시 `EndRecordingMouseIntercept()`를 호출한다(활성 마우스 바인딩이 0개이면 스레드까지 즉시 종료).

### 5.2 런타임 표시 문자열 (`KeyFormatter`)
저장하지 않고 `KeyCombination`에서 런타임에 생성한다.
- 수식 키 순서 고정: `Ctrl` → `Alt` → `Shift` (예: `Ctrl + Alt + 1`, `Ctrl + 마우스 뒤로`).
- **v1.3 마우스 측면·휠 버튼 비개발자 친화 표기 (다국어 연동)**:
  - `VK_MBUTTON (0x04)` → `Strings.Get("Key.MouseMiddle")` (한국어: `"마우스 휠 클릭"`, 영어: `"Mouse Middle"`)
  - `VK_XBUTTON1 (0x05)` → `Strings.Get("Key.MouseBack")` (한국어: `"마우스 뒤로"`, 영어: `"Mouse Back"`)
  - `VK_XBUTTON2 (0x06)` → `Strings.Get("Key.MouseForward")` (한국어: `"마우스 앞으로"`, 영어: `"Mouse Forward"`)
  - 언어 전환 시 `HotkeyItemViewModel.RefreshLocalization()`이 `ShortcutDisplayText`를 자동 갱신한다.
- **하이브리드 키 이름 매핑** (`GetKeyNameText`의 확장 키 bit-24 누락 및 OS 언어별 과장된 길이 문제 회피):
  1. **명시적 고정 테이블** (언어 무관·간결):
     - `0x30..0x39` → `"0".."9"`, `0x41..0x5A` → `"A".."Z"`, `0x70..0x7B` → `"F1".."F12"`, `0x60..0x69` → `"Num 0".."Num 9"`
     - `Space`, `Enter`, `Tab`, `Home`, `End`, `PgUp`, `PgDn`, `Ins`, `Del`, 방향키 `↑`/`↓`/`←`/`→`, `Num +`/`-`/`*`/`/`
  2. **OEM 기호 키 폴백**: `MapVirtualKeyExW(vk, 2 /* MAPVK_VK_TO_CHAR */, GetKeyboardLayout(0))`로 현재 키보드 배열의 문자를 추출(`char.ToUpperInvariant`).
  3. **최종 폴백**: `MapVirtualKeyExW(vk, 0 /* MAPVK_VK_TO_VSC */, hkl)` 후 확장 키 여부를 반영해 `lParam = (sc << 16) | (isExtended ? 0x01000000 : 0)`으로 `GetKeyNameTextW` 호출, 실패 시 `VK_0x{vk:X2}`.

### 5.3 녹화 상태 머신 (`RecordingSession` — 순수 로직 4상태 FSM)
```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Recording: 단축키 칸 클릭 [Suspend(Recording), StartRecordingIntercept, 15s Timer Start]
    Recording --> Idle: Esc · 창 비활성화 · 창 밖 일반 클릭 · 15s 타임아웃 [취소, EndRecordingMouseIntercept, Resume(Recording)]
    Recording --> Idle: (v1.3) 창 바깥 MButton/XButton Up 흡수 완료 [취소, EndRecordingMouseIntercept, ShowOutsideMouseWarning, Resume(Recording)]
    Recording --> Idle: 같은 항목의 같은 키/마우스 조합 [변화 없음, EndRecordingMouseIntercept, Resume(Recording)]
    Recording --> Recording: 차단(단독 마우스 버튼 포함) · 내부 중복 [안내 표시, 가로채기 유지, 15s Timer Reset]
    Recording --> PendingConfirm: 경고 대상 조합 [EndRecordingMouseIntercept, 15s Timer Pause, Deactivated 무시]
    Recording --> Committing: 유효 조합(창 내부 MButton/XButton은 Up 시 전달) 또는 단독 Backspace/Delete(해제)
    PendingConfirm --> Committing: 사용자 '계속' 선택
    PendingConfirm --> Idle: 사용자 '취소' 선택 [기존 키 유지, Resume(Recording)]
    Committing --> Idle: EndRecordingMouseIntercept + ApplyAll + Resume(Recording) 완료
```
- **`Idle`로 돌아가는 모든 전이에서 `Resume(Recording)`과 `EndRecordingMouseIntercept()`를 호출**해 어떤 경로로 녹화가 끝나든(`Esc`, 타임아웃, 포커스 이탈, 외부 마우스 시도, 확인 취소, 등록 완료) 전역 단축키 복구와 녹화 가로채기 훅 해제를 구조적으로 보장한다 (`UserPause` 상태는 §4.3 플래그로 보존).
- **창 비활성화(`Deactivated`)와 15초 타임아웃은 `Recording` 상태에서만 유효**하다. `PendingConfirm`에서 경고 확인 모달이 떠서 메인 창이 비활성화되는 것은 무시한다.
- **`Committing` (롤백 포함)**:
  1. 편집 중 항목의 키를 후보 키로 반영한 `desired`를 준비하고 `ApplyAll(desired)` + `Resume(Recording)` 수행 (`UserPause` 중 편집 시에는 내부 유효성·중복만 검사하고 OS 등록 여부는 `재개` 시 확인하여 단순화).
  2. 활성 상태에서 실패 목록에 편집 중 항목이 포함되면 → **이전 키로 되돌린 `desired`로 즉시 `ApplyAll` 재호출(Rollback)** 후 후보 타입에 따라 오류 안내를 분기한다:
     - **키보드 단축키 (`!IsMouseButton`)**: `"Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다"`
     - **(v1.3) 마우스 측면·휠 버튼 (`IsMouseButton`)**: `"마우스 단축키 감지를 시작하지 못했습니다. 보안 프로그램이나 권한 상태를 확인해 주세요."`
     - *(롤백조차 타 앱 선점·훅 설치 실패로 실패하면 해당 항목을 `HotkeyStatus.Conflict`로 표시.)*
  3. 편집 대상 외 다른 항목만 실패했다면 해당 항목들만 `Conflict`로 표시.
  4. 성공 시 `ConfigService.RequestSave()` 호출.

### 5.4 `HotkeyValidator` (PRD F-05 · F-17 1:1 매핑)
```csharp
public ValidationResult Validate(
    KeyCombination candidate,
    IEnumerable<HotkeyItemModel> items,
    Guid editingId);
// 결과: Ok | Unchanged | Blocked(reason) | Warning(reason) | Duplicate(otherItemId, otherItemName)
```
검사 순서:
1. 같은 항목의 현재 키와 동일 → `Unchanged`
2. **비허용/무효 가상 키 차단** *(JSON 가져오기 우회 방지)*: `vk <= 0`, `vk > 0xFE`, `VK_LBUTTON(0x01)`, `VK_RBUTTON(0x02)`, `VK_LWIN(0x5B)`, `VK_RWIN(0x5C)` → `Blocked`
3. **(v1.3) 마우스 측면·휠 버튼(`VK_MBUTTON(0x04)` / `VK_XBUTTON1(0x05)` / `VK_XBUTTON2(0x06)`) 분기**:
   - `Modifiers == None` → `Blocked` (`"브라우저·탐색기의 기본 동작(뒤로/앞으로·새 탭)을 보호하기 위해 Ctrl·Alt·Shift 중 하나 이상과 함께 입력해야 합니다."`)
   - `Modifiers != None` → **7단계(다른 항목과 내부 중복 검사)**로 이동 후 통과 시 `Ok`
4. 수식 키 없음 + (`F1`~`F12` 아님) → `Blocked`
5. 수식 키가 `Shift` 단독 + 문자·숫자·기호(`OEM_*`, `Space`, `Enter`) → `Blocked`
6. 차단 목록 일치 (`Ctrl+C/V/X/Z/Y/A/S/F/P/W/T`, `Alt+F4/Tab/Esc/Space`, `Ctrl+Esc`) → `Blocked`
7. 다른 항목(활성·비활성 무관)의 키와 일치 → `Duplicate`
8. `F1`~`F12` 단독, `Shift+F1~F12`, `Ctrl+Shift+T/N/Esc`, `Ctrl+Shift+0~9`, `Alt+0~9` → `Warning`
9. 그 외 → `Ok`

---

## 6. 대상 실행과 경로 상태 (F-04, F-11, F-14, F-16, PRD §4.2)

### 6.1 `LaunchCoordinator` & 6종 실행 전략
UI 스레드에서 호출 시 **즉시 반환(≤ 2ms)**하며, 항목별 단일 비행 가드(`_inFlight`)와 격리된 STA 백그라운드 스레드(동시 상한 `SemaphoreSlim(8, 8)`)로 §3.2의 6종 전략 중 하나를 실행한다.

```csharp
// UI 스레드에서 호출 — 즉시 반환
public void Launch(HotkeyItemModel item, long? triggerTimestamp = null)
{
    if (!_inFlight.TryAdd(item.Id, 0)) return;              // 항목별 single-flight
    if (!_concurrencyLimit.Wait(0))                         // 동시 상한 8 (극단적 오프라인 연타 방어)
    {
        _inFlight.TryRemove(item.Id, out _);
        return;
    }

    // url / click / shell:AppsFolder\ 대상은 환경 변수 확장을 건너뜀 (%20 등 손상 방지)
    var target = (item.IsUrlType || item.IsClickType || item.IsAppsFolderTarget)
        ? item.TargetPath
        : Environment.ExpandEnvironmentVariables(item.TargetPath);
    var strategy = ResolveStrategy(item);                   // §3.2 6종 전략 선택

    var thread = new Thread(() =>
    {
        using var slowTimer = new Timer(_ =>
            _dispatcher.BeginInvoke(() => _onSlowLaunch(item.Id)),
            null, 1500, Timeout.Infinite);
        try
        {
            var result = strategy.Launch(target);
            slowTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (result.Success)
                _dispatcher.BeginInvoke(() => _onLaunchSucceeded(item, result.ActionKind)); // F-13 OSD 배너
            else
                _dispatcher.BeginInvoke(() => _onLaunchFailed(item, result));
        }
        finally
        {
            _inFlight.TryRemove(item.Id, out _);
            _concurrencyLimit.Release();
        }
    }) { IsBackground = true, Name = $"Launch-{item.Id:N}" };

    thread.SetApartmentState(ApartmentState.STA);           // ShellExecute / IShellWindows COM 안전성 보장
    thread.Start();                                         // triggerTimestamp 존재 시 hotkey.dispatch_ms 기록
}
```

**`ShellExecuteLaunchStrategy.Launch(string expandedPath)`** (격리 STA 스레드 내부 실행):
1. **워커 내부 디렉터리 검증 (보안 및 OS 팝업 방지)**:
   - `Directory.Exists(expandedPath)`와 `(File.GetAttributes(expandedPath) & FileAttributes.Directory) != 0`을 확인한다.
   - 로컬 SSD에서는 ~0.05ms 미만이라 UI 반응(≤ 50ms) 및 체감 오픈(p95 ≤ 1s)에 영향이 없으며, ① 폴더가 삭제된 자리에 동명의 `.exe`/`.bat`가 있을 때 **의도치 않게 실행되는 보안 사고를 차단**하고, ② 없는 경로에서 Windows가 **블로킹 네이티브 에러 메시지창**을 띄우는 현상을 방지한다.
   - 디렉터리가 아니면 `LaunchResult(false, PathStatus.Missing, ...)` 반환.
2. **경로 끝 구분자 보장 + `ShellExecute` 실행**:
   - `folderWithSlash = expandedPath.EndsWith('\\') ? expandedPath : expandedPath + '\\'`
   - `using var p = Process.Start(new ProcessStartInfo(folderWithSlash) { UseShellExecute = true, Verb = "open" });`
3. 예외(`Win32Exception` 등) 발생 시 `NativeErrorCode`를 담아 `LaunchResult(false, ...)` 반환 → UI에서 로그 + 트레이 알림 + `PathHealthService.Recheck(item)`.
4. 오프라인 UNC/Drive로 인해 1.5초 이상 걸리면 `slowTimer`가 즉시 UI에 `PathStatus.Offline`을 반영하고, 다른 항목의 단축키는 별도 STA 스레드에서 지연 없이 실행된다.
5. *(v1.0~v1.3.1 이력)* 트레이 `빠른 열기`도 동일한 `LaunchCoordinator.Launch`를 사용했다(`v1.3.2`에서 트레이 메뉴 3항목 단순화로 제거).

### 6.2 `PathHealthService`
- **항목 유형별 상태 확인**:
  - `folder`: 정규화 경로당 동시 1개 전용 Background 스레드에서 `Directory.Exists` 수행 (1,500ms 초과 시 즉시 `PathStatus.Offline`, 응답 도착 시 자연 복구).
  - `app`: `shell:AppsFolder\` 항목은 `InstalledAppsService` 캐시 존재 여부 확인, 일반 `.exe`/`.lnk`는 백그라운드 `File.Exists` 확인.
  - `url`: `UrlNormalizer.TryNormalize`로 `http`/`https` 유효성 검증.
  - `click` (v1.2): `ClickTargetSpec.TryParse` + `ScreenClickInterop.IsWithinCurrentScreens`로 현재 연결된 모니터 영역 포함 여부 검증 (`screen` 모드가 화면 밖이면 `PathStatus.Missing` → UI에 `화면 범위 밖` 표시).

| 트리거 | 구현 |
| :--- | :--- |
| 앱 시작 | `CheckAll()` |
| 메인 창 활성화 | `Activated` 이벤트 (직전 확인 후 3초 이내면 생략) |
| 항목 추가·편집 | 해당 항목 `Recheck` |
| 드라이브 연결·해제 | `HiddenMessageWindow`의 `WM_DEVICECHANGE` (`DBT_DEVICEARRIVAL` / `DBT_DEVICEREMOVECOMPLETE`, `DBT_DEVTYP_VOLUME`) → `CheckAll()` (500ms 디바운스) |
| 네트워크 변화 | `NetworkChange.NetworkAvailabilityChanged`, `NetworkAddressChanged` → `CheckAll()` (2초 디바운스) |
| 디스플레이 구성 변화 (v1.2) | `SystemEvents.DisplaySettingsChanged` → `CheckAll()` (모니터 분리·해상도 변경 시 `click` 좌표 범위 즉시 재판정) |
| 실행 실패 | 해당 항목 `Recheck` |
| (보류) 주기 확인 | 현행은 `WM_DEVICECHANGE` + 창 활성화·실행 실패 재확인으로 운영, 오프라인 복귀 지연 이슈 발생 시 `Offline` 항목 60초 폴링 검토 (`Q-3`) |

### 6.3 `PathNormalizer` & `DropClassifier`
- **`PathNormalizer`**:
  - `Normalize(p) = TrimTrailingSeparators(Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim())))`
  - 드라이브 루트(`C:\`)는 끝 구분자 유지, 비교는 `StringComparer.OrdinalIgnoreCase`.
  - `config.json`에는 사용자가 입력한 원문(환경 변수 포함)을 저장하고 비교·실행 시에만 정규화·확장.
- **`DropClassifier`**:
  - 입력: `DataFormats.FileDrop` 문자열 배열 (및 `MainWindow`에서 텍스트/URL 드롭 별도 처리).
  - 분류: 디렉터리 → `Folder` / `.exe` → `App` / `.url` → `UrlNormalizer.TryExtractUrlFromInternetShortcutContent`로 `http`/`https` 추출 → `Url` / `.lnk` → 순수 Win32 COM `IShellLinkW` + `IPersistFile`로 대상 경로 해석 후 디렉터리면 실제 폴더 경로(`Folder`), `.exe`면 인자·작업 디렉터리 보존을 위해 `.lnk` 경로 유지(`App`), 그 외 → `Unsupported`.
  - 대상 경로 존재 확인은 짧은 타임아웃(500ms)을 적용해 오프라인 대상 링크 드롭 시 UI 멈춤 방지.

---

## 7. 설정 저장 (F-06)

### 7.1 저장 모드 결정 (시작 시 1회 확정)
```text
exeDir = AppContext.BaseDirectory
if PackageIdentityInterop.IsPackaged:        # (v1.3.4 F-22) MSIX 패키지 실행 판별
    mode = Store,     path = %APPDATA%\WinHotKey\config.json   # OS가 Packages\<PFN>\LocalCache\Roaming\WinHotKey로 가상화
    IsInCloudSyncFolder = false                                # WindowsApps 경로 고정 — 동기화 폴더 안내 비표시
elif exists(exeDir\portable.flag) or exists(exeDir\config.json):
    mode = Portable,  path = exeDir\config.json
else:
    mode = Standard,  path = %APPDATA%\WinHotKey\config.json

쓰기 가능 여부 확인: configDir에 ".write-test-<guid>" 생성·삭제 시도
  실패 → ReadOnly = true (단축키 정상 동작, 모든 편집 UI 비활성화, 상단 배너 표시 — 타 위치 임의 폴백 금지)
```
- **동기화 폴더 감지 (안내 목적 휴리스틱, 비패키지 전용)**: 실행 경로가 `%OneDrive%`, `%OneDriveConsumer%`, `%OneDriveCommercial%` 하위이거나, 경로에 `\내 드라이브\`, `\My Drive\`, `\공유 드라이브\`, `\Shared drives\` 포함, 또는 드라이브 볼륨 레이블이 `Google Drive`인 경우 안내 표시. `StorageMode.Store`에서는 항상 `false`로 고정한다.
- **`LoggingService` 연동**: `StorageMode.Store`(패키지 실행)에서는 읽기 전용 설치 폴더의 `portable-logs.flag` 탐색을 건너뛰고 `%LOCALAPPDATA%\WinHotKey\logs` (MSIX 가상화 `LocalCache\Local\WinHotKey\logs`)로 고정한다.
- **단위 테스트 격리**: `ConfigService`와 `LoggingService` 생성자에 `bool? overrideIsPackaged = null`을 제공해 MSIX 컨테이너 없이도 `StorageMode.Store` 경로·플래그 격리를 단위 테스트한다.

### 7.2 저장 파이프라인 (`ConfigService` & `AtomicFileWriter`)
```mermaid
flowchart LR
    A["모델 변경"] --> B["RequestSave()"]
    B --> C["300ms 디바운스"]
    C --> D["UI 스레드에서 스냅샷 직렬화 (byte[])"]
    D --> E["단일 직렬 writer Task"]
    E --> F["AtomicFileWriter.Write"]
    F -- "실패" --> G["dirty 유지 + 배너 + 30초 후 재시도"]
```
**`AtomicFileWriter.Write(target, bytes)`**:
1. `target.tmp` 기록: `FileStream(tmp, Create, Write, None, 4096, FileOptions.WriteThrough)` → `Flush(flushToDisk: true)` → `Dispose()`.
2. `File.Exists(target)`이면 `File.Replace(tmp, target, target.bak, ignoreMetadataErrors: true)`, 없으면 `File.Move(tmp, target)`.
3. **대체 경로**: `File.Replace`가 공유 위반 외의 오류(예: 가상 파일 시스템의 `ERROR_UNABLE_TO_MOVE_REPLACEMENT` 1176 / `1177` / `PlatformNotSupported`)로 실패하면 `File.Copy(target, bak, overwrite: true)` → `File.Move(tmp, target, overwrite: true)`.
4. **재시도**: 공유 위반(`HRESULT 0x80070020`, `0x80070021`) 시 지수 백오프 **5회** (`100 → 200 → 400 → 800 → 1,600ms`, 총 약 3.1초).
5. 최종 실패: 잔여 `.tmp` 정리 시도, 메모리 상태 유지, `dirty = true`, 상단 배너 `"설정을 저장할 수 없습니다 — 다시 시도 중"`, 다음 변경 또는 30초 타이머로 재시도.
6. 종료 시(`Exit` / `SessionEnding`): `dirty`면 동기 저장을 최대 3초 시도.
7. Phase 0에서 Google Drive 경로에 대해 2·3단계 동작을 1,000회 반복 실측한다 (`R-2`).

### 7.3 로드와 복구
1. `config.json` 없음 → 기본 `AppConfig` (`schemaVersion: 2`, `minAppVersion: "1.3.0"`, 첫 실행).
2. `config.json` 파싱 성공:
   - **`schemaVersion > CurrentSchemaVersion` (상위 버전 안전 보호)**:
     - 먼저 `JsonObject`에서 `schemaVersion`과 `minAppVersion` 문자열을 안전하게 추출한다.
     - 본문(`settings`/`items`) 역직렬화를 시도하되, 미래 스키마 구조 변경으로 역직렬화가 실패(`JsonException`)하더라도 **절대 `.bak` 복구나 `.corrupt` 격리를 수행하지 않고** 빈 안전 모델 + **ReadOnly 모드**로 연다.
     - **배너 렌더링·다국어 정합 (`ReadOnlyReasonKind`)**: `ConfigLoadInfo`가 사유 유형(`PortableNotWritable` / `StandardNotWritable` / `NewerSchema`)과 메타데이터(`MinAppVersion`·`SchemaVersion`·오류 상세)를 구조화해 보관한다. `MainViewModel`은 `NewerSchema`일 때 `Banner.ReadOnlyPrefix`(`"설정을 저장할 수 없습니다: "`)를 붙이지 않고 `"더 최신 버전 설정이라 읽기 전용으로 열렸습니다. v{minAppVersion} 이상으로 업데이트해 주세요."`(버전 정보 없으면 `"최신 버전으로 업데이트해 주세요."`)를 **단독 문장**으로 표시하며, `⚙`에서 언어 전환 시 배너 문구도 즉시 재포맷한다.
   - **`schemaVersion < CurrentSchemaVersion` (`v1 → v2` 자동 마이그레이션)**:
     - `ConfigSerializer.Deserialize`는 기본 내장 마이그레이션 목록(`DefaultMigrations = [new SchemaV1ToV2Migration()]`)을 자동 적용한다(`migrations` 인수가 생략돼도 기본 파이프라인 실행).
     - 기동 시 **메모리에서 무손실 변환해 정상 로드**하며, 디스크 파일은 사용자가 실제로 설정을 변경·저장할 때 `schemaVersion: 2`, `minAppVersion: "1.3.0"`으로 기록한다(단순 실행만으로 구버전 롤백을 방해하지 않음). 단, 사용자가 `설정 내보내기(JSON)`를 실행하면 메모리 모델 기준으로 `schemaVersion: 2`, `minAppVersion: "1.3.0"` 파일이 생성된다.
3. 파싱 실패(`schemaVersion` 판독 불가 등 실제 JSON 손상) → `config.json.bak` 로드 시도 → 성공 시 `bak`을 `config.json`으로 복사하고 알림.
4. 둘 다 실패 → `config.json`을 `config.json.corrupt.yyyyMMddHHmmss`로 이름 변경해 보존, 기본 설정으로 시작 및 알림.

### 7.4 스키마 (`schemaVersion: 2`, v1.3~ 현행 — `v1 → v2` 자동 마이그레이션) 및 직렬화 규칙
```json
{
  "schemaVersion": 2,
  "minAppVersion": "1.3.0",
  "settings": {
    "startAtLogin": false,
    "defaultLaunchMode": "focusExisting",
    "showVisualFeedback": false,
    "hasShownTrayHint": false,
    "language": "ko",
    "windowBounds": { "left": 590, "top": 295, "width": 740, "height": 490 }
  },
  "items": [
    {
      "id": "550e8400-e29b-41d4-a716-446655440000",
      "name": "hotkey 프로젝트",
      "type": "folder",
      "targetPath": "%USERPROFILE%\\내 드라이브\\04.project\\hotkey",
      "launchMode": null,
      "hotkey": { "modifiers": ["Control", "Alt"], "virtualKey": 49 },
      "enabled": true
    },
    {
      "id": "660e8400-e29b-41d4-a716-446655440001",
      "name": "녹화 시작 버튼",
      "type": "click",
      "targetPath": "click://screen/1240,680?button=left&restore=1",
      "launchMode": null,
      "hotkey": { "modifiers": ["Control"], "virtualKey": 5 },
      "enabled": true
    }
  ]
}
```
- **지원 `type` 값**: `"folder"`, `"app"`(로컬 `.exe`/`.lnk` 또는 `shell:AppsFolder\<AUMID>`), `"url"`(`http://`·`https://`), `"click"`(`click://<mode>/<x>,<y>?button=<btn>&restore=<0|1>`).
- **마우스 측면·휠 버튼 저장 및 마이그레이션 (`v1 → v2`)**:
  - Windows 공식 가상 키 코드 `VK_MBUTTON = 4`, `VK_XBUTTON1 = 5`, `VK_XBUTTON2 = 6`을 기존 `hotkey` 객체에 그대로 저장하되, 구버전 `v1.2` 이하 앱에서 `VK_0x05` 깨짐·거짓 충돌이 발생하지 않도록 `schemaVersion`을 `2`로 올리고 `minAppVersion: "1.3.0"`을 기록한다.
  - `SchemaV1ToV2Migration` (`FromVersion = 1`)은 `JsonNode` 단계에서 `schemaVersion`을 `2`, `minAppVersion`을 `"1.3.0"`으로 갱신하며 기존 설정·항목·`Extra` 필드를 100% 보존한다.
- **JSON 내보내기/가져오기 (`ConfigImportPlanner`)**:
  - `v1`과 `v2` 백업 파일을 모두 지원(`SchemaV1ToV2Migration` 경유)하며, `Merge`/`Replace` 모드를 제공하고 결과 `AppConfig`에 `SchemaVersion = 2`, `MinAppVersion = "1.3.0"`을 기록한다.
  - 상위 스키마 버전(`IsNewerUnsupportedSchema == true`) 파일을 가져오려 하면 `minAppVersion`을 포함한 업데이트 안내 문구(`"더 최신 버전 설정 파일입니다. v{minAppVersion} 이상으로 업데이트한 뒤 가져와 주세요."`)로 안전하게 거부한다.
  - 기기 종속 값(`startAtLogin`, `hasShownTrayHint`, `windowBounds`)은 항상 현재 PC 값을 유지.
  - 보안·무결성 필터: 비정상 `url`(비 `http`/`https`)·비정상 `click` 스펙은 `RejectedUnsafeCount`로 거부, 차단 단축키(`Ctrl+C`, 수식 키 없는 단독 `MButton`/`XButton1`/`XButton2`, 비허용 마우스 클릭 등)나 중복 단축키는 안전하게 해제(`ClearedHotkeyCount`)한 뒤 항목만 가져온다.
- **Source Generation + 한글 비이스케이프 결합**:
  ```csharp
  var options = new JsonSerializerOptions
  {
      PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
      WriteIndented = true,
      Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), // 한글 경로 원문 보존
  };
  var context = new AppJsonSerializerContext(options);
  ```
- **전방 호환성 (PRD F-06)**:
  - `type`, `launchMode`, `defaultLaunchMode`는 문자열 그대로 모델에 보관(모르는 값 유실 방지). 모르는 `type` 항목은 UI에 표시하되 실행·편집 불가로 보존.
  - 루트, `settings`, 각 항목에 `[JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }`를 두어 신버전 필드를 재저장 시 보존.
  - 마이그레이션은 `IConfigMigration { int FromVersion { get; } JsonNode Migrate(JsonNode root); }`로 `JsonNode` 단계에서 순차 적용 후 역직렬화.

---

## 8. 단일 인스턴스, 자동 실행, 트레이, 창 (F-01, F-07)

### 8.1 단일 인스턴스 (`SingleInstanceService`)
- `sidHash` = 현재 사용자 SID 문자열의 SHA-256 앞 16자리(hex).
- **Mutex**: `Local\WinHotKey_{sidHash}` (세션 로컬). `AbandonedMutexException`은 획득 성공으로 처리.
- **Named Pipe**: `WinHotKey_{sessionId}_{sidHash}` (머신 전역 네임스페이스이므로 세션 ID 포함).
  - `NamedPipeServerStreamAcl.Create` + `PipeSecurity`(현재 사용자 SID에게만 `ReadWrite`) + `PipeOptions.CurrentUserOnly`.
  - Mutex 획득 직후(§3.5 3단계) 즉시 리스닝 시작.
- **프로토콜** (UTF-8 라인 기반, 클라이언트 연결 재시도 **최대 5회 × 200ms**, 총 타임아웃 2초):
  ```text
  client → HELLO
  server → PID <pid>
  client: AllowSetForegroundWindow(pid)
  client → ACTIVATE
  server: UI 준비 완료 시 Dispatcher → ShowMainWindow() (지연 생성/복원/Activate)
  ```
- `--minimized`로 실행됐는데 Mutex를 못 얻으면 → 파이프 연결 없이 즉시 `exit 0`.
- 파이프 연결 실패 시 로그 기록 후 종료.

### 8.2 자동 실행 (`IStartupService`: 비패키지 `StartupService` / MSIX `MsixStartupService`)
v1.3.4(`F-22`)부터 자동 실행 계층을 **비동기 기반 `IStartupService`**로 추상화해 비패키지 환경(`HKCU\...\Run`)과 Microsoft Store MSIX 환경(`Windows.ApplicationModel.StartupTask`)을 깔끔하게 분리한다. UI 스레드 블로킹을 원천 차단하기 위해 모든 상태 조회·변경은 백그라운드 비동기로 실행한다.

```csharp
public enum StartupNoticeKind
{
    None,
    DisabledByTaskManager,    // 비패키지 StartupApproved 홀수 바이트
    DisabledByUserInSettings, // MSIX StartupTaskState.DisabledByUser (체크 클릭 시 설정 열기 확인 팝업)
    DisabledByPolicy,         // MSIX StartupTaskState.DisabledByPolicy (조직 정책 차단)
    EnabledByPolicy,          // MSIX StartupTaskState.EnabledByPolicy (조직 정책 강제 활성)
}

public sealed record StartupStatusSnapshot(
    bool IsEnabledInOs,
    bool IsDisabledByTaskManager,
    StartupReconcileAction ActionTaken,
    string? MismatchedRegisteredPath,
    StartupNoticeKind NoticeKind = StartupNoticeKind.None,
    bool ShowOpenSettingsButton = false,
    bool IsPolicyLocked = false);

public sealed record StartupToggleResult(
    bool EffectiveEnabled,
    StartupNoticeKind NoticeKind,
    bool ShowOpenSettingsButton,
    bool IsPolicyLocked,
    bool WasBlockedByUserOrPolicy);

public interface IStartupService
{
    bool IsStoreManaged { get; }
    Task<StartupStatusSnapshot> ReconcileAsync(bool configStartAtLoginIntent, Action<bool>? syncConfigIntent = null);
    Task<StartupStatusSnapshot> RefreshStatusAsync();
    Task<StartupToggleResult> SetEnabledAsync(bool enabled);
    void UpdateToCurrentPath();
    Task<bool> DisableIfOwnedByCurrentPathAsync();
}
```

#### 1) 비패키지 환경 (`StartupService` + `StartupDecision` — 포터블·`Setup.exe`, 기존 100% 유지)
- 키: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, 값 이름 `WinHotKey`, 값 `$"\"{Environment.ProcessPath}\" --minimized"`.
- **체크박스 표시 기준은 레지스트리**다(값이 존재하면 체크).
- 순수 판단 함수 `StartupDecision.Decide(registeredPath?, currentPath, registeredExists, configIntent)`:

| 레지스트리 값 | 등록 경로 = 현재 경로 | 등록 경로 파일 존재 | `config.startAtLogin` | 동작 |
| :--- | :---: | :---: | :---: | :--- |
| 없음 | — | — | any | 체크 해제 표시, `config.startAtLogin=false` 동기화 |
| 있음 | 예 | — | any | 체크 표시 |
| 있음 | 아니오 | 아니오 | true | **현재 경로로 자동 갱신** + 로그 |
| 있음 | 아니오 | 아니오 | false | 체크 표시 + 불일치 배너 |
| 있음 | 아니오 | 예 | any | 자동 변경 안 함 + **"다른 위치에 등록됨 — 현재 위치로 바꿀까요?"** 배너 |

- 경로 비교: `Path.GetFullPath` + `OrdinalIgnoreCase` (값 파싱은 따옴표로 감싼 첫 토큰).
- **`StartupApproved` (읽기 + 소유 경로 해제 시 정리)**: `HKCU\...\Explorer\StartupApproved\Run`의 `WinHotKey` `REG_BINARY` 첫 바이트가 홀수(`(bytes[0] & 0x01) != 0`)면 작업 관리자에서 비활성화된 상태 → `NoticeKind = DisabledByTaskManager`, `"작업 관리자 > 시작 앱에서 꺼져 있습니다"` 안내.
- **(v1.3.2 `F-20`) 소유 경로 조건부 해제 (`DisableIfOwnedByCurrentPathAsync`)**: `Run\WinHotKey`를 읽어 `StartupDecision.ParseExePathFromRunValue` 결과가 현재 `_currentExePath`와 동일할 때만(`Path.GetFullPath` + `OrdinalIgnoreCase`, `File.Exists` 호출 없음) `Run\WinHotKey`와 `StartupApproved\Run\WinHotKey`를 함께 삭제한다(다른 경로에 설치된 별도 설치본·포터블본의 자동 실행을 보호). 직후 `Task.Run` 백그라운드에서 `ReconcileAsync(false)`를 수행하고 `Dispatcher.BeginInvoke`로 `MainViewModel.ApplyStartupReconciliation(snapshot)`에 반영해 UI 스레드 블로킹과 `OnStartAtLoginChanged` 오호출을 모두 차단한다.

#### 2) MSIX 스토어 환경 (`MsixStartupService` + `Core/StartupTaskMapper.cs`, v1.3.4 `F-22`)
- `#if MSIX_PACKAGED`로 컴파일되며, `PackageIdentityInterop.IsPackaged == true`일 때만 `App.xaml.cs`에서 생성한다.
- 대상 TaskId: `"WinHotKeyStartupTask"` (`Package.appxmanifest` `<uap5:StartupTask TaskId="WinHotKeyStartupTask" Enabled="false" ... />` 선언 — Opt-in).
- **순수 상태 매핑 (`Core/StartupTaskMapper.cs` — WinRT 비의존 단위 테스트 대상)**:
  | `MsixStartupState` (`StartupTaskState`) | 체크박스(`IsChecked`) | `NoticeKind` | 설정 창 열기 안내(`ShowOpenSettingsButton`) | 정책 잠금(`IsPolicyLocked`) | 체크 클릭 시 동작 |
  | :--- | :---: | :--- | :---: | :---: | :--- |
  | `Enabled` | `true` | `None` | `false` | `false` | `task.Disable()` → `Disabled` |
  | `EnabledByPolicy` | `true` | `EnabledByPolicy` | `false` | **`true`** | 체크박스 비활성화(조직 정책 강제 안내) |
  | `Disabled` | `false` | `None` | `false` | `false` | `await task.RequestEnableAsync()` → 결과 상태 재매핑 |
  | `DisabledByUser` | `false` | `DisabledByUserInSettings` | **`true`** | `false` | `await task.RequestEnableAsync()` 시도 → `DisabledByUser` 반환 시 체크를 `false`로 복원 + **확인 팝업(`예` → `ms-settings:startupapps` 바로 열기)** + 하단 안내 표시 |
  | `DisabledByPolicy` | `false` | `DisabledByPolicy` | `false` | **`true`** | 체크박스 비활성화(조직 정책 차단 안내) |
- **MSIX 환경 특화 규칙**:
  - 설치 경로가 OS 관리 영역(`WindowsApps`) 고정이므로 `HasStartupPathMismatch`는 항상 `false`, `UpdateToCurrentPath()`는 No-op.
  - **`F-20` 설정 초기화 (`DisableIfOwnedByCurrentPathAsync`)**: `StartupTask.GetAsync("WinHotKeyStartupTask")` → `Enabled` 상태일 때만 `task.Disable()` 호출(별도로 설치된 비패키지 복사본의 `HKCU\...\Run`은 절대 건드리지 않음).
  - **`OnWindowActivated` 비동기 자동 동기화**: 사용자가 Windows `시작 프로그램 > 시작 앱` 설정(`ms-settings:startupapps`)에서 시작 앱을 켜거나 끈 뒤 메인 창으로 돌아오면, 단일 비행 + 최소 500ms 스로틀 백그라운드 `RefreshStatusAsync()`를 호출해 체크박스·좌측 안내 문구·하단 시작 앱 피드백·`config.startAtLogin`을 즉시 최신화·정리한다(`_isUpdatingStartAtLogin` 또는 `_isResettingSettings` 진행 중에는 충돌 방지를 위해 건너뜀; 비패키지 모드에서는 `HasStartupPathMismatch` 배너를 덮어쓰지 않고 `DisabledByTaskManager`만 갱신).

### 8.3 트레이 (`TrayIconService`)
- `NotifyIcon` + 기본 `ContextMenuStrip` (PRD §5.1에 따라 표준 Windows 메뉴 스타일 사용).
- 아이콘: `tray.ico`, `tray-paused.ico` (16/20/24/32px 멀티 해상도 포함).
- 좌클릭: `MouseClick`에서 `MouseButtons.Left`만 처리 → `ShowMainWindow()`.
- 우클릭 메뉴 *(v1.3.2 단순화)*: `Opening` 이벤트에서 `설정 열기`(굵게) / `단축키 일시 중지(재개)` / `종료` 3개 핵심 항목만 동적 구성한다. *(기존 `빠른 열기` 항목 목록은 트레이 메뉴 비대화 및 WinForms `\t` 정렬 한계로 제거.)*
- 알림: `ShowBalloonTip` (Windows 11 알림 센터 토스트).
- `explorer.exe` 재시작 복원: `NotifyIcon` 내부 최상위 `NativeWindow`가 `TaskbarCreated`를 자동 처리(`T-16`으로 검증).
- 종료 시(`Exit` / `SessionEnding`): `Visible = false` → `Dispose()`로 유령 아이콘 방지.

### 8.4 메인 창 (`MainWindow` — Lazy Init)
- `App.xaml`: `ThemeMode="System"`, `ShutdownMode="OnExplicitShutdown"`.
- `--minimized` 기동 시에는 `MainWindow`를 생성하지 않고 트레이 클릭 또는 IPC `ACTIVATE` 최초 수신 시점에 **지연 생성**한다(대기 메모리 ≤ 70MB 달성).
- `Closing`: 트레이 `종료` 플래그가 아니면 `e.Cancel = true; Hide();`. 최초 숨김이면 트레이 알림 + `hasShownTrayHint = true` 저장. 창 닫기/숨김 시 현재 위치·크기를 `WindowBoundsDto`로 저장한다.
- `WindowStartupLocation`: 저장된 `windowBounds`가 `WindowBoundsValidator.ValidateOrFallback`을 통과하면 `Manual`로 복원, 모니터 분리 등으로 화면 밖이면 `CenterScreen`으로 안전 복귀. 기본 740×490, 최소 640×420.
- **(v1.3) 녹화 중 `WH_MOUSE_LL` 가로채기 수명**: `MainViewModel.RecordingCaptureChangedHandler` 전환과 연동해 `DedicatedMouseHookThread.StartRecordingIntercept(hwnd)`/`StopRecordingIntercept()`를 제어한다.
- **(v1.3.2~v1.3.3 `F-21` 이력 — 후원 버튼은 v1.3.4 `F-22`에서 앱 UI 제거)** 표준 OS 타이틀 바 복원:
  - v1.3.1의 `WindowChrome(UseAeroCaptionButtons="False")` 및 커스텀 캡션 버튼을 제거해 **Windows 11 네이티브 Snap Layouts·고대비·스크린 리더 표준 명칭·서브 다이얼로그와의 일관성**을 100% 복원했다(v1.3.4 이후 유지).
  - *(v1.3.2~v1.3.3 이력)* `SettingsMenuPopup` 하단에 두었던 Ko-fi 후원 버튼(`KofiPopupButtonStyle`·`OpenSponsorPageCommand`)은 v1.3.4 `F-22`에서 앱 UI·코드·리소스로부터 완전 제거한다.
- **(v1.3.2) `새 창 중복 허용` UI 제거 및 추후 업데이트 이관**:
  - 좌측 사이드바 `새 창 중복 허용` 체크박스와 `EditItemDialog`의 `LaunchMode` 콤보박스를 제거하고 `EffectiveDefaultLaunchMode`를 `LaunchMode.FocusExisting`으로 고정한다(`config.json`의 `defaultLaunchMode`/`launchMode` 필드 및 전략 클래스는 스키마 호환·추후 재도입을 위해 보존).
  - **추후 재도입 기술 과제 (PRD §3.7 연동)**: ① Windows 11 탐색기가 `ShellExecute("open")`에서 기존 창을 자체 재사용하는 동작 우회(`explorer.exe /n` 분리 + 서드파티 파일 관리자 호환), ② `.lnk` 바로가기 대상 `.exe` 해석을 `FocusOrToggleAppStrategy`에 일원화, ③ 단일 인스턴스 앱 중복 실행 불가 안내.
- **(v1.3.2) 런타임 버전 단일 출처화**: `MainViewModel.AppVersionText`와 `App.xaml.cs` 시작 로그의 버전 문자열을 수동 하드코딩 대신 어셈블리 메타데이터(`Assembly.GetExecutingAssembly().GetName().Version`, `major.minor.build`)에서 자동 추출해 `.csproj` `<Version>`과의 드리프트를 방지한다.
- **(v1.3.3) URL 항목 1줄 표시 + 전체 URL 줄바꿈 툴팁**: `ItemsListBox`의 `ItemSubtitle`에 `TextWrapping="NoWrap"` + `TextTrimming="CharacterEllipsis"`를 적용해 긴 URL이 여러 줄로 늘어지지 않도록 고정하고, `ItemsListBox.Resources`의 `ToolTip` 스타일(`MaxWidth="480"`, `TextWrapping="Wrap"`)과 `InitialShowDelay="250"`·`ShowDuration="15000"`으로 호버 시 전체 URL을 깔끔하게 표시한다.
- **(v1.3.4 `F-22`) 앱 내 외부 후원 버튼 완전 제거 · `스토어 모드` 배지 · 시작 앱 설정 확인 팝업 UX**:
  - **후원 UI 완전 제거 (`Q-9`)**: `MainWindow.xaml`의 `KofiPopupButtonStyle` 리소스 및 `SettingsMenuPopup` 하단 구분선·Ko-fi 버튼, `MainWindow.xaml.cs`의 `OnOpenSponsorFromPopupClick`, `MainViewModel.cs`의 `SponsorUrl`·`OpenSponsorPageCommand`, `Strings.cs`의 `SettingsPopup.Sponsor*`·`Feedback.SponsorOpenFailed` 키를 모두 삭제한다(앱 바이너리 내 외부 후원 링크·결제 유도 UI 0개).
  - **`스토어 모드` 배지**: `StorageMode.Store`일 때 좌측 사이드바 배지에 `Storage.Store`(`"스토어 모드"` / `"Store Mode"`)를 표시하고 `ShowCloudSyncNotice`와 `HasStartupPathMismatch`는 표시하지 않는다.
  - **자동 실행 상태 안내 + 확인 팝업 직행 UX (최소 창 `640×420` 사이드바 간결 유지)**: 좌측 사이드바 `로그인 시 자동 실행` 체크박스의 `IsEnabled`를 `CanToggleStartAtLogin` (`CanEdit && !IsUpdatingStartAtLogin && !IsStartupPolicyLocked`)에 바인딩해 비동기 `RequestEnableAsync` 중복 클릭 레이스와 정책 잠금 상태를 안전하게 처리한다. 사이드바 하단에는 별도 버튼을 추가하지 않고 `StartupNoticeText`(3줄 이내 간결 문구)만 표시해 깔끔한 레이아웃을 유지하며, `DisabledByUser` 상태에서 체크박스를 클릭하면 확인 팝업(`ConfirmOpenStartupSettingsHandler`, `예`/`아니오`, 기본 `예`)을 띄워 승인 시 `OpenStartupSettingsCommand`(`Task.Run` 백그라운드에서 공식 `ms-settings:startupapps` 실행)로 Windows `시작 프로그램 > 시작 앱` 설정 창을 바로 연다. Windows 설정에서 복구 후 창으로 돌아와 `NoticeKind == None`이 되면 시작 앱 관련 하단 `InlineFeedback`도 자동으로 지워진다.

### 8.5 v1.1 고도화 구현 명세 (F-11~F-14, URL, 다국어)
- **F-11 기존 탐색기 창 스마트 포커스**: `ExplorerInterop`이 COM `IShellWindows`로 열린 파일 탐색기 창과 Windows 11 활성 탭 경로를 열거하고, `ExplorerPathMatcher.FindBestMatchingWindow`가 정규화 경로와 일치하는 창(활성 탭 우선)을 선택한다. `WindowFocusService.FocusWindow`가 최대화 상태를 보존하면서 해당 창을 포그라운드로 활성화한다.
- **F-12 멀티 모니터 창 위치 복원**: `MonitorInterop.GetAllMonitorWorkAreasInDips`로 각 모니터의 작업 영역(DIP)을 수집하고, `WindowBoundsValidator`가 최소 가시 영역을 만족하는지 판정해 안전 복원한다.
- **F-13 상단 OSD 배너**: `OsdFeedbackService`가 단일 `OsdOverlayWindow`를 재사용해 활성 모니터 상단 중앙에 650ms 동안 표시한다. 창 확장 스타일에 `WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`를 부여해 마우스 클릭을 투과시키고 포커스를 빼앗지 않는다.
- **F-14 앱 감지·실행·토글**: `InstalledAppsService`가 `shell:AppsFolder`의 설치된 앱 목록을 백그라운드 캐싱하고, `AppSearchMatcher`가 일반 부분 일치 + 한글 초성 검색(예: `ㄱㅅㄱ` → `계산기`)을 제공한다. `FocusOrToggleAppStrategy`는 실행 중인 `.exe` 창이 포그라운드면 최소화, 아니면 포커스로 토글한다.
- **URL 및 다국어**: `UrlNormalizer`가 `http`/`https`만 허용하고 `.url` 인터넷 바로가기 파일 드롭을 파싱한다. `Core/Localization/Strings.cs`가 `INotifyPropertyChanged` 바인딩을 통해 앱 재시작 없이 한국어/English를 실시간 전환한다.

### 8.6 v1.2 화면 특정 위치 클릭 엔진 명세 (F-16)
#### 1) 좌표 모델 및 정규화 (`Core/ClickTargetSpec.cs`)
- **URI 스펙**: `click://<mode>/<x>,<y>?button=<left|doubleLeft|right>&restore=<1|0>` (`mode`는 `screen` 또는 `activeWindow`).
- **유효 범위**: 좌표는 `[-32768, 32767]`, `activeWindow` 모드는 음수 오프셋 금지(`x >= 0 && y >= 0`).
- **실행 시 좌표 해석 (`ResolveAbsolutePoint`)**:
  - `screen`: 물리 좌표 `(X, Y)`가 현재 모니터 목록(`GetAllMonitorPhysicalBounds`) 중 하나에 포함되는지 판정.
  - `activeWindow`: 포그라운드 창(`GetForegroundWindow` + `GetWindowRect`) 기준 `(win.Left + X, win.Top + Y)`가 창 내부 및 모니터 영역 안인지 판정.
- **가상 데스크톱 정규화 (`NormalizeToVirtualDesktop`)**: Win32 `SendInput(MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK)`의 `[0, 65535]` 공간으로 변환할 때 픽셀 중앙 `+0.5` 보정(`Floor(((rel + 0.5) * 65536.0) / size)`)을 적용해 역변환 시 0px 오차를 보장한다.

#### 2) 멀티 모니터·이종 DPI 좌표 피커 (`ScreenPickerSession` + `ScreenPickerOverlayWindow`)
- 단일 큰 창을 가상 데스크톱 전체에 펼치면 이종 DPI(100%/150%) 경계에서 WPF 스케일링 오차가 생기므로, **모니터마다 `ScreenPickerOverlayWindow` 인스턴스를 개별 생성**하고 Win32 `SetWindowPos(HWND_TOPMOST, Left, Top, Width, Height)`로 물리 픽셀 경계에 정확히 배치한다.
- 피커 진입 시 메인 창을 일시 숨기고 `GlobalHotkeyService.Suspend(SuspendReason.Picking)`으로 전역 단축키를 비활성화한다(종료 시 `Resume(Picking)`).
- 16ms `DispatcherTimer`로 `GetCursorPos` 물리 좌표를 읽어 현재 커서가 위치한 모니터 오버레이에만 십자선·타겟 링·실시간 `(X, Y)` HUD 배너를 렌더링한다(상단 115 DIP 이내에서는 HUD를 하단으로 자동 회피).
- 좌클릭 `Down` 시 `GetCursorPos`로 물리 좌표를 캡처하고 `CaptureMouse()`로 클릭 이벤트를 흡수하며, `Up` 시 확정한다(`Esc` 또는 우클릭 `Down`+`Up`은 취소).
- 모든 오버레이를 숨기고 닫은 뒤 컴포지터 반영을 위해 25ms 대기 후 `WindowFromPoint` → `GetAncestor(GA_ROOT)` → `GetWindowRect`/`GetWindowTextW`로 클릭 지점 아래 실제 대상 창의 상대 오프셋 `(dx, dy)`을 계산해 `EditClickItemDialog`에 전달한다.

#### 3) 클릭 실행 및 수식 키 간섭 방지 (`ScreenClickLaunchStrategy` + `ScreenClickInterop`)
1. **수식 키·마우스 버튼 간섭 방지 (`WaitOrReleaseModifiers(300)`)**: `GetAsyncKeyState`로 좌/우 `Ctrl`, `Alt`, `Shift` 및 **(v1.3)** 마우스 트리거 버튼(`VK_MBUTTON = 0x04`, `VK_XBUTTON1 = 0x05`, `VK_XBUTTON2 = 0x06`)의 물리 해제를 10ms 간격으로 최대 300ms 대기한다. 300ms 후에도 눌려 있는 키보드 수식 키에는 `SendInput(INPUT_KEYBOARD, KEYEVENTF_KEYUP)`을 주입해 대상 앱의 `Ctrl+Click` 오동작을 차단한다(마우스 버튼에는 가상 업 이벤트를 주입하지 않음).
2. **정확한 물리 픽셀 클릭 (`PerformClick`)**:
   - `restoreCursor == true`이면 `GetCursorPos`로 현재 커서 좌표를 저장한다.
   - 혼합 DPI 환경의 커서 이동 정밀도를 위해 `SetCursorPos(absX, absY)`를 선행 호출한 뒤, 정규화 좌표로 `SendInput`(`MOVE` + `DOWN` + `UP`, `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`)을 전송한다.
   - `DoubleLeft`는 35ms 간격으로 2회 클릭 입력을 전송한다.
   - 커서 복귀가 켜져 있으면 대상 창이 `WM_*BUTTONUP`을 처리하도록 25ms 대기 후 `SetCursorPos(savedX, savedY)`로 원위치시킨다.
3. **UI/트레이 통합**: 하단 액션 바 `[ + | - |  ⌖ 좌표클릭 ]` 전용 버튼, `EditClickItemDialog`(좌표 기준·버튼·커서 복귀·위치 다시 찍기·UIPI 안내), 이름 더블클릭 시 즉시 실행 대신 편집 창 오픈 *(v1.2 이력: 트레이 `빠른 열기`에서 제외 → v1.3.2에서 `빠른 열기` 목록 전체 제거)*.

### 8.7 v1.3.2 목록 편집 편의성 및 설정 초기화 명세 (F-18, F-19, F-20)

#### 1) 순수 순서 이동·삭제 미리보기 엔진 (`Core/ListOrderHelper.cs`, `Core/BatchDeletePreviewFormatter.cs`)
```csharp
public static class ListOrderHelper
{
    public sealed record ReorderResult<T>(IReadOnlyList<T> Items, bool Changed);

    // selectedIndices의 상대 순서를 유지한 채 insertBeforeIndex(0..items.Count)로 이동
    public static ReorderResult<T> MoveItems<T>(
        IReadOnlyList<T> items,
        IEnumerable<int> selectedIndices,
        int insertBeforeIndex);

    // 키보드 Alt+↑(delta=-1) / Alt+↓(delta=+1) 1칸 인접 이동
    public static ReorderResult<T> MoveByStep<T>(
        IReadOnlyList<T> items,
        IEnumerable<int> selectedIndices,
        int stepDelta);
}
```
- **정확한 인덱스 보정 (`MoveItems`)**: `removedBeforeTarget = count(idx < clampedTarget)`를 계산해 `remaining` 내 삽입 위치 `insertAt = Clamp(clampedTarget - removedBeforeTarget, 0, remaining.Count)`를 산출한다.
- **불필요 저장 차단**: 결과 시퀀스가 기존 시퀀스와 원소별로 동일하면 `Changed = false`를 반환해 `ConfigService.RequestSave`를 호출하지 않는다.
- **키보드 1칸 인접 이동 (`MoveByStep`, 간격 보존 스왑)**:
  - 위로(`stepDelta < 0`): 선택 인덱스를 오름차순 순회하며 `idx > 0 && !selectedSet.Contains(idx - 1)`일 때 `idx - 1`과 스왑한다(연속 선택 `[1, 2]`은 통째로 `[0, 1]`로 이동, 비연속 선택 `[0, 2]`도 `0`을 고정한 채 `2`가 `1`로 자연스럽게 1칸 이동; 이동한 원소가 없으면 `Changed = false`).
  - 아래로(`stepDelta > 0`): 선택 인덱스를 내림차순 순회하며 `idx < count - 1 && !selectedSet.Contains(idx + 1)`일 때 `idx + 1`과 스왑한다.
- **다중 삭제 미리보기 포맷터 (`Core/BatchDeletePreviewFormatter.cs`)**: 대상 이름 목록을 받아 최대 5개까지 줄바꿈(`• {name}`)으로 표시하고 6개 이상이면 마지막 줄에 다국어 `외 {N}개` / `and {N} more`를 붙이는 순수 함수로 분리해 단위 테스트한다.

#### 2) 드래그 앤 드롭 순서 변경 UI (`MainWindow` + `MainViewModel.ReorderItems`)
- **내부 전용 데이터 포맷**: `InternalReorderDataFormat = "WinHotKey.InternalReorderItemIds"` (`Guid[]` payload). `OnWindowDragOver` / `OnWindowDrop`은 해당 포맷을 감지하면 외부 파일/URL 드롭 로직으로 넘기지 않고 `ItemsListBox` 전용으로 처리한다.
- **충돌 방지 드래그 시작 규칙 (`ItemsListBox.PreviewMouseLeftButtonDown` / `PreviewMouseMove` / `PreviewMouseLeftButtonUp`)**:
  1. `IsReadOnly || IsRecordingActive || e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None`이면 드래그 후보를 잡지 않는다(더블클릭 실행/편집 및 `Ctrl`/`Shift` 다중 선택 클릭 중 손떨림 오드래그 원천 차단).
  2. `OriginalSource`에서 `ListBoxItem`까지 상위 탐색할 때 `Visual`과 `FrameworkContentElement`(`Run` 등) 모두 안전하게 순회(`GetParentObject`)하며, `ButtonBase`(체크박스·`편집...`·`재시도`), `HotkeyRecorderBox`, `ScrollBar`, `Thumb`, `TextBoxBase` 내부 클릭은 드래그에서 제외한다.
  3. **다중 선택 드래그 보존 + 키보드 포커스 유지**: 이미 다중 선택된(`SelectedItems.Count > 1`) 항목 중 하나를 수식 키 없이 클릭할 때 `e.Handled = true`로 기본 축소를 막고 `_pendingCollapseSelectionItem`에 보류하되, **클릭한 `ListBoxItem.Focus()`를 수동 호출**해 이어지는 `Delete`/`Alt + ↑↓` 키보드 조작이 끊기지 않도록 보장한다. 드래그가 시작되면 전체 선택 묶음을 함께 이동하고(`DoDragDrop` 직후 `finally`에서 `_pendingCollapseSelectionItem`·`_reorderDragStartPoint`·삽입선 반드시 초기화), 드래그 없이 `MouseUp`하면 단일 선택으로 전환한다.
  4. **최소 이동 임계값**: `Math.Max(6.0, SystemParameters.MinimumHorizontalDragDistance / MinimumVerticalDragDistance)` 이상 이동 시 `DragDrop.DoDragDrop(ItemsListBox, data, DragDropEffects.Move)` 실행.
- **시각 피드백 · 가상화 안전 판정 · 스로틀 자동 스크롤**:
  - `ItemsListBox` 컨테이너 `Grid`에 `ReorderInsertionLine`(`Height="2.5"`, `#0078D4`, `IsHitTestVisible="False"`)을 배치한다. 세로 스크롤바가 보이면(`ScrollViewer.ComputedVerticalScrollBarVisibility == Visibility.Visible`) 우측 마진(`20 DIP`)을 보정해 스크롤바 겹침을 방지한다.
  - `VirtualizingStackPanel` 환경에서 `ContainerFromIndex(i)`가 `null`(화면 밖)인 인덱스를 안전하게 건너뛰며, 실현된(realized) 첫/마지막 컨테이너의 상·하단 절반 판정으로 `insertBeforeIndex`를 산출한다.
  - 상/하단 26 DIP 가장자리 진입 시 내부 `ScrollViewer.ScrollToVerticalOffset`으로 자동 스크롤하되, 1000Hz 마우스 폭주를 막기 위해 `Environment.TickCount64` 기준 **최소 45ms 간격 스로틀링**을 적용한다.
- **제자리 재배열(`ObservableCollection.Move`)**: `MainViewModel.ReorderItems`는 `Items.Clear()` 대신 `Items.Move(currentIndex, targetIndex)`로 재배열해 아이콘·스크롤·컨테이너를 깜빡임 없이 유지하고 `_config.Items` 동기화 → `ConfigService.RequestSave(_config)`를 호출한다. 이동 완료 후 다중 선택(`SelectedItems`)과 이동 기준 항목의 `ListBoxItem` 포커스를 복원한다. 전역 단축키·마우스 훅은 불필요하게 재등록하지 않는다.

#### 3) 다중 선택 · 키보드 순서 이동 · 일괄 삭제 (`F-18`, `F-19`)
- `ItemsListBox`에 `SelectionMode="Extended"`를 적용하고, `SelectionChanged`에서 `MainViewModel.UpdateSelectedItems(selected)`를 동기화한다.
- `CanRemoveSelected() => CanEdit && (_selectedItems.Count > 0 || SelectedItem is not null)` — `Ctrl + 클릭`으로 선택 0개가 되면 하단 `−` 버튼이 즉시 비활성화된다.
- **공통 목록 포커스 경계 가드 (`IsListKeyboardShortcutAllowed`)**:
  - `e.OriginalSource`와 `Keyboard.FocusedElement`를 **함께 검사**해 `ListBox` 또는 `ListBoxItem` 자체(또는 내부 비대화형 요소)일 때만 허용하고, `HotkeyRecorderBox`·`ButtonBase`(`CheckBox`·`편집...`·`재시도`)·`TextBoxBase`에 포커스가 있을 때는 무시한다(`F-03` 단축키 해제 보호 및 오작동 차단).
- **키보드 `Delete` 일괄 삭제 (`ItemsListBox.KeyDown`)**:
  - `e.Key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None && !_viewModel.IsReadOnly && !_viewModel.IsRecordingActive && IsListKeyboardShortcutAllowed(e)`일 때 `RemoveSelectedCommand` 실행 + `e.Handled = true`.
- **키보드 순서 이동 (`ItemsListBox.PreviewKeyDown` 확정)**:
  - WPF `ListBox`의 기본 방향키 선점과 `Alt` 시스템 메뉴 진입을 막기 위해 **반드시 `PreviewKeyDown`**에서 처리한다.
  - `Keyboard.Modifiers == ModifierKeys.Alt && e.Key == Key.System && (e.SystemKey is Key.Up or Key.Down) && !_viewModel.IsReadOnly && !_viewModel.IsRecordingActive && IsListKeyboardShortcutAllowed(e)`일 때 `MainViewModel.MoveSelectedItemsByStep(-1 / +1)` 호출 → `SelectedItems` 유지 + 이동된 기준 `ListBoxItem`에 `BringIntoView()` + `Focus()` 복원 → `e.Handled = true`.
- **2개 이상 일괄 삭제 확인 (`ConfirmBatchDeleteHandler`, `Q-7`)**:
  - `targets.Count == 1`: 확인 없이 즉시 삭제(`Feedback.ItemRemoved`).
  - `targets.Count >= 2`: `BatchDeletePreviewFormatter.Format` 결과를 포함한 `MessageBox`(기본 버튼 `MessageBoxResult.No`) 승인 시에만 삭제(`Feedback.ItemsRemoved`).
- 삭제 후 `DismissOutsideMouseWarning()` → `Items`/`_config.Items` 제거 → 첫 삭제 위치 인접 항목 자동 선택 → `ApplyAllHotkeysAndUpdateStatus()` 1회(마우스 항목 0개면 훅 자동 종료) → `ConfigService.RequestSave(_config)` 1회.

#### 4) 설정 초기화 (`F-20`, `⚙` 설정 팝업 + `MainViewModel.ResetAllSettingsCommand`)
- **UI 배치 및 바인딩**: `SettingsMenuPopup` 하단에 구분선 + 위험 강조 버튼(`설정 초기화...` / `Reset settings...`, `IsEnabled="{Binding CanEdit}"`). `MainViewModel._isReadOnly`에 `[NotifyCanExecuteChangedFor(nameof(ResetAllSettingsCommand))]`를 연결한다.
- **실행 흐름** (재진입 방지 플래그 `_isResettingSettings`로 중복 실행 차단):
  1. `SettingsMenuPopup.IsOpen = false` → `CancelActiveRecordingIfAny()`.
  2. `ConfirmResetSettingsHandler` 모달 표시(`MessageBoxButton.YesNo`, `MessageBoxImage.Warning`, **`MessageBoxResult.No`** 기본 포커스). 취소 시 즉시 종료.
  3. **메모리 모델 초기화**:
     - 기존 모든 `HotkeyItemViewModel.DismissOutsideMouseWarning()` 호출 후 `Items.Clear()`, `_config.Items.Clear()`, `_selectedItems.Clear()`, `SelectedItem = null`.
     - `IsUserPaused`가 `true`이면 `_hotkeyService.Resume(SuspendReason.UserPause)` + `_trayService.SetPaused(false)` + `IsUserPaused = false`.
     - 전역 옵션 복원(`_suppressSettingCallbacks = true`로 중복 저장 방지; **`StartAtLogin` 속성은 여기서 직접 대입하지 않음** — `OnStartAtLoginChanged`가 `_startupService.SetEnabled(false)`를 호출해 타 위치 설치본 `Run` 키를 지우는 사고 차단):
       - `_config.Settings.DefaultLaunchMode = "focusExisting"`
       - `_config.Settings.ShowVisualFeedback = false`, `ShowVisualFeedback = false`
       - `_config.Settings.StartAtLogin = false`
       - `_config.Settings.WindowBounds = null`
       - **`_config.Settings.Language` 유지 (`Q-8`)**, **`_config.Settings.HasShownTrayHint` 유지**.
     - `_config.SchemaVersion = AppConfig.CurrentSchemaVersion`, `_config.MinAppVersion = AppConfig.CurrentMinAppVersion`.
  4. **창 위치·크기 즉시 복원 (`ResetWindowBoundsHandler`)**:
     - **반드시 `WindowState = WindowState.Normal`을 먼저 적용**해 최대화 상태의 `RestoreBounds` 오염을 방지한 뒤, `Width = 740`, `Height = 490`, 주 모니터 작업 영역(`SystemParameters.WorkArea`) 중앙으로 `Left`/`Top`을 배치한다. 이후 `OnWindowClosing`에서 이전 큰 창 크기가 덮어써지지 않으며(창을 닫을 때 복원된 740×490 중앙 좌표가 저장됨), 닫지 않고 종료 시 `null`을 유지한다.
  5. **전역 단축키·마우스 훅 해제 + 설정 저장 + 즉시 피드백**:
     - `ApplyAllHotkeysAndUpdateStatus()`(모든 키보드 단축키 해제 + `DedicatedMouseHookThread.Stop()`).
     - `IsSaveFailing = false`, `SaveFailureMessage = null`, `_configService.RequestSave(_config)`.
     - 인라인 피드백: `"모든 설정을 초기화했습니다."` / `"All settings have been reset to defaults."`.
  6. **자동 실행 소유 경로 조건부 정리 (백그라운드 비차단 — TRD §1 준수)**:
     - `Task.Run` 백그라운드에서 `IStartupService.DisableIfOwnedByCurrentPathAsync()`(`try/catch`, 예외 메시지 포착) → `IStartupService.ReconcileAsync(false)`를 순차 실행해 UI 스레드 블로킹을 원천 차단한다(비패키지: 소유 경로 `Run`+`StartupApproved` 정리 / MSIX: `StartupTask.Disable()`만 수행해 타 설치본 보호).
     - 완료 후 `Dispatcher.BeginInvoke`로 **`ApplyStartupReconciliation(snapshot)`**(내부에서 `_suppressStartAtLoginCallback = true` 보장)을 호출해 `StartAtLogin` 체크박스·`HasStartupPathMismatch`·`StartupNoticeKind`·`ShowOpenStartupSettingsButton`을 실제 OS 상태와 동기화하며, 예외가 있었으면 인라인 피드백에 경고 병기.

### 8.8 v1.3.4 Microsoft Store (MSIX) 대응 상세 명세 (F-22)

#### 1) Zero-WinRT 패키지 신원 감지 (`Native/PackageIdentityInterop.cs`)
```csharp
internal static class PackageIdentityInterop
{
    private const int ErrorInsufficientBuffer = 122;
    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);

    public static bool IsPackaged { get; } = DetectIsPackaged();

    private static bool DetectIsPackaged()
    {
        try
        {
            uint length = 0;
            var result = GetCurrentPackageFullName(ref length, null);
            return result == ErrorInsufficientBuffer || (result == 0 && length > 0);
        }
        catch
        {
            return false;
        }
    }
}
```
- **Zero WinRT 의존성**: 순수 `kernel32.dll` P/Invoke 1회 호출로 판별하므로 `net10.0-windows` 비패키지 빌드와 `net10.0-windows10.0.19041.0` MSIX 빌드 모두에서 동일하게 동작한다.
- 비패키지 실행 시 `APPMODEL_ERROR_NO_PACKAGE (15700)` → `false`, MSIX 패키지 실행 시 `ERROR_INSUFFICIENT_BUFFER (122)` → `true`를 1회 캐싱한다.

#### 2) 로그인 시 `StartupTask` 조용한 트레이 시작 (`App.xaml.cs`)
- MSIX `<uap5:StartupTask>`는 Win32 레지스트리 `Run`과 달리 `--minimized` 명령줄 인수를 전달하지 않는다.
- 따라서 `App.OnStartup` 1단계에서 아래 헬퍼로 `isMinimized`를 결정한다:
  ```csharp
  private static bool IsStartupTaskActivation()
  {
  #if MSIX_PACKAGED
      if (!PackageIdentityInterop.IsPackaged)
          return false;
      try
      {
          var args = global::Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
          return args?.Kind == global::Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
      }
      catch
      {
          return false;
      }
  #else
      return false;
  #endif
  }
  ```
- `isMinimized = hasMinimizedArg || IsStartupTaskActivation()`으로 통합되므로, MSIX 로그인 자동 시작 시 `SingleInstanceService` 중복 실행 조기 종료와 `MainWindow` 지연 생성(대기 메모리 ≤ 70 MB)이 비패키지 `--minimized`와 100% 동일하게 동작한다.

#### 3) `MainViewModel` 비동기 자동 실행 토글 & 창 복귀 자동 동기화
- **`ToggleStartAtLoginAsync(bool requestedValue)` (`try / catch / finally` 복원 보장)**:
  - `IsUpdatingStartAtLogin = true` 설정(`CanToggleStartAtLogin` 비활성화로 연타 레이스 차단) → `try` 블록에서 `await _startupService.SetEnabledAsync(requestedValue)` 백그라운드 실행.
  - 정상 완료 시 반환된 `StartupToggleResult`로 UI 스레드에서 `_suppressStartAtLoginCallback = true` 보호 하에 `StartAtLogin = result.EffectiveEnabled` 확정, `StartupNoticeKind`·`ShowOpenStartupSettingsButton`·`IsStartupPolicyLocked` 갱신, `_config.Settings.StartAtLogin = result.EffectiveEnabled` 저장. `result.WasBlockedByUserOrPolicy == true`이면 체크가 원래 상태로 되돌려지고 인라인 피드백(`Feedback.StartupDisabledByUser` 또는 `Feedback.StartupDisabledByPolicy`)을 표시하며, `NoticeKind == StartupNoticeKind.DisabledByUserInSettings`인 경우 확인 팝업(`ConfirmOpenStartupSettingsHandler`)을 띄워 승인 시 `OpenStartupSettingsCommand`를 호출한다.
  - **`catch` 예외 처리**: OS/WinRT 오류 발생 시 `_suppressStartAtLoginCallback = true` 보호 하에 `StartAtLogin = !requestedValue`로 체크박스를 원래 값으로 되돌리고 경고 로그(`startup.toggle_failed`) 및 인라인 오류(`Feedback.StartupToggleFailed`)를 표시한다.
  - **`finally` 해제 보장**: 성공·실패·예외와 무관하게 반드시 `IsUpdatingStartAtLogin = false`를 복원해 체크박스가 영구 비활성화되지 않도록 보장한다.
- **`RefreshStartupStateAsync()` (`OnWindowActivated` 연동)**:
  - `Interlocked.CompareExchange(ref _startupRefreshInFlight, 1, 0)` 단일 비행 + `Environment.TickCount64` 기준 최소 `500ms` 간격 스로틀링.
  - `_isUpdatingStartAtLogin` 또는 `_isResettingSettings` 중에는 호출을 건너뛰어 진행 중인 변경과 경쟁하지 않는다.
  - Store 모드에서는 `RefreshStatusAsync()` 결과를 `ApplyStartupReconciliation(snapshot)`에 반영하고, 외부(Windows 설정)에서 변경된 실제 상태가 `_config.Settings.StartAtLogin`과 다르면 `!IsReadOnly`일 때 설정도 동기화한다.
- **`OpenStartupSettingsCommand` (`ms-settings:startupapps`)**:
  - `DisabledByUser`에서 체크박스 클릭 시 확인 팝업(`ConfirmOpenStartupSettingsHandler`) 승인 후 호출된다. `CancelActiveRecordingIfAny()` 후 `Task.Run` 백그라운드에서 `Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })`를 실행한다(TRD §1·§3.3 준수, 실패 시 `Dispatcher.BeginInvoke`로 인라인 오류 표시). `NoticeKind == StartupNoticeKind.None` 복구 시 시작 앱 관련 `InlineFeedback`은 자동 정리된다.

#### 4) 앱 내 외부 후원 UI 완전 제거 검증 기준 (`Q-9`)
- `MainWindow.xaml` / `MainWindow.xaml.cs` / `MainViewModel.cs` / `Strings.cs`에서 Ko-fi URL, `KofiPopupButtonStyle`, `OpenSponsorPageCommand`, `SettingsPopup.Sponsor*`, `Feedback.SponsorOpenFailed`를 완전 제거한다.
- 단위 테스트(`MsixAndStoreComplianceTests`)에서 `Strings`의 한/영 사전에 `Sponsor` 키나 `ko-fi.com` 문자열이 포함되지 않음을 자동 검증해 회귀를 방지한다.
- 앱 패키지와 무관한 GitHub 저장소 루트의 `README.md` 및 `.github/FUNDING.yml`은 기존대로 유지한다.

---

## 9. 로깅과 패키징

### 9.1 로깅 (`LoggingService`)
- 의존성 없는 자체 비동기 파일 로거 (유계 큐 + 단일 소비 스레드).
- 위치: `%LOCALAPPDATA%\WinHotKey\logs\winhotkey-yyyyMMdd.log` (동기화 폴더 오염 방지를 위해 포터블 모드에서도 기본 위치 고정; 비패키지 환경에서 디버그 필요 시 실행 폴더에 `portable-logs.flag`가 있으면 `.\logs\`, **(v1.3.4)** MSIX 스토어 모드에서는 `portable-logs.flag` 탐색을 생략하고 MSIX 가상화 `%LOCALAPPDATA%\WinHotKey\logs`로 고정).
- 파일당 5MB 상한(롤링), 앱 기동 시 7일 지난 파일 비동기 삭제.
- 형식: `2026-12-14T10:55:00.123+09:00 [INF] event.name key=value ...`
- 주요 기록 이벤트: 시작·종료·저장 모드·버전(`INF`), `startup.complete elapsed_ms`(`INF`), `hotkey.register_failed`(`WRN`), `hotkey.dispatch_ms`(`DBG`), `launch.failed`(`WRN`), `path.status`(`INF`), `config.save_failed`/`recovered`/`corrupt`(`WRN`/`ERR`), `startup.reconcile`(`INF`), 미처리 예외(`ERR`).
- 전역 예외 훅: `DispatcherUnhandledException`(로그 + 안내, 가능하면 계속 실행), `AppDomain.CurrentDomain.UnhandledException`(동기 로그 플러시 + 트레이 정리), `TaskScheduler.UnobservedTaskException`.

### 9.2 포터블 패키징 (Phase 0 실측 확정)
`SatelliteResourceLanguages="ko;en"`으로 불필요한 다국어 리소스를 제외하고, Phase 0 `R-1` 실측 결과([perf-v1.0.md](./perf-v1.0.md))에 따라 아래 구성을 최종 확정한다.

- **확정 구성 (`PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=false`, `EnableCompressionInSingleFile=false`, `PublishReadyToRun=true`)**:
  ```powershell
  dotnet publish src/WinHotKey/WinHotKey.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:EnableCompressionInSingleFile=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -o dist/WinHotKey
  ```
  - **핵심 실측 근거**: `EnableCompressionInSingleFile=true`는 번들을 프라이빗 힙에 압축 해제해 대기 메모리(Private Working Set)가 `111.23 MB`로 치솟는 반면, **`EnableCompressionInSingleFile=false`**는 디스크 파일 백업 매핑을 사용해 **대기 메모리 `23.09 MB`**(목표 ≤ 70 MB의 1/3)를 달성하면서도 ZIP 크기(`66.99 MB`)·폴더 크기(`166.89 MB`)·파일 수(v1.0 실측 9개, v1.2 `THIRD-PARTY-NOTICES.txt` 포함 10개)·`%TEMP%` 무추출을 모두 만족한다.
- 트리밍(`PublishTrimmed`)은 WPF 미지원이므로 사용하지 않는다.
- ZIP 구조: `WinHotKey-<version>-win-x64.zip` → `WinHotKey/` (`WinHotKey.exe`, WPF 네이티브 DLL 5개, 빈 `portable.flag`, `README.txt`, `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt` — 총 10개 파일).

### 9.3 설치형 배포 (`F-15`, Inno Setup 6) 및 GitHub Releases 2종 동시 게시
- 스크립트: `installer/WinHotKey.iss`, 일괄 빌드: `scripts/build-release.ps1` (`%TEMP%` 스테이징 출력 후 `dist\` 복사 — Google Drive/OneDrive 파일 잠금 방지).
- 산출물 (GitHub Releases에 2종 동시 첨부):
  - **설치형 (권장)**: `dist/WinHotKey-<version>-Setup.exe` (LZMA2/max 압축, 약 50.6 MB, `VersionInfoVersion=<version>.0`)
  - **포터블 (무설치)**: `dist/WinHotKey-<version>-win-x64.zip` (약 67.3 MB, `portable.flag` 동봉)
- 설계 원칙:
  - **사용자 단위 무권한 설치**: `PrivilegesRequired=lowest`, 기본 경로 `{autopf}\WinHotKey` (`%LOCALAPPDATA%\Programs\WinHotKey`), `x64compatible`.
  - **표준 모드 전환**: `portable.flag`를 제외하고 `README.txt`, `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`를 포함해 배포, 설치본이 `%APPDATA%\WinHotKey\config.json`에 설정을 저장하도록 보장.
  - **안전한 업그레이드/제거**: 트레이 상주 특성상 `WM_CLOSE`로 종료되지 않으므로 `PrepareToInstall`·`InitializeUninstall`에서 실행 중인 `WinHotKey.exe`를 선종료하고 실제 종료(`ResultCode = 0`) 시 `Sleep(300)`으로 파일 핸들 해제를 대기.
  - **조건부 자동 실행·`StartupApproved` 정리**: `CurUninstallStepChanged(usPostUninstall)`에서 `HKCU\...\Run\WinHotKey`가 현재 설치 경로(`{app}\WinHotKey.exe`)를 가리킬 때만 `Run`과 작업 관리자 `StartupApproved\Run\WinHotKey`를 함께 삭제(별도 포터블본 보호 + `Run` 부재 시 고아 `StartupApproved` 정리). 대화형 제거 시 사용자 데이터(`%APPDATA%\WinHotKey`, `%LOCALAPPDATA%\WinHotKey`) 삭제 여부 선택(기본 유지).
  - **다국어 마법사**: 한국어(`Korean.isl`) / 영어(`Default.isl`) 지원, 자동 실행 옵션을 별도 작업 그룹(`추가 설정:` / `Additional options:`)으로 분리.

### 9.4 Microsoft Store MSIX 전용 패키징 (`F-22`, `scripts/build-msix.ps1`)
**`v1.3.4`는 Microsoft Store 전용 공식 배포판**으로 빌드한다. **`v1.3.4` 소스코드와 `PRIVACY.md`는 GitHub 저장소(`main`)에 커밋·푸시해 백업·심사 일관성·개인정보처리방침 공개 URL을 확보하되, GitHub Releases에는 게시하지 않는다**(GitHub Releases는 `v1.3.3`을 유지하고 이후 `v1.4+` 기능 확장을 진행하며, 스토어 배포본도 버그 리포트·업데이트 요청 시 갱신).

#### 1) 개발 환경 선행 요건 (로컬 MSIX 빌드 및 WACK 검증)
- **Windows 11 SDK** (무료, `makeappx.exe`, `makepri.exe`, `signtool.exe` — 기본 경로 `C:\Program Files (x86)\Windows Kits\10\bin\10.0.*\x64\`)
- **Windows App Certification Kit (WACK)** (`appcert.exe`, Windows 11 SDK 설치 구성 요소에 포함)
- `scripts/build-msix.ps1`은 SDK 도구를 자동 탐색하며 미설치 시 명확한 설치 안내를 출력하고 종료한다.

#### 2) 매니페스트 템플릿 (`packaging/msix/Package.appxmanifest.template`)
Partner Center 신원 발급 전 로컬 사이드로드·WACK 검증과 실제 스토어 제출 빌드를 하나의 템플릿으로 분리(`Q-10`)한다.
```xml
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
  IgnorableNamespaces="uap uap5 rescap">

  <Identity Name="{{IDENTITY_NAME}}"
            Publisher="{{PUBLISHER}}"
            Version="{{VERSION_4PART}}"
            ProcessorArchitecture="x64" />

  <Properties>
    <DisplayName>{{DISPLAY_NAME}}</DisplayName>
    <PublisherDisplayName>{{PUBLISHER_DISPLAY_NAME}}</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>

  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop"
                        MinVersion="10.0.19041.0"
                        MaxVersionTested="10.0.26100.0" />
  </Dependencies>

  <Resources>
    <Resource Language="ko-KR" />
    <Resource Language="en-US" />
  </Resources>

  <Applications>
    <Application Id="WinHotKeyApp"
                 Executable="WinHotKey.exe"
                 EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="{{DISPLAY_NAME}}"
                          Description="Global keyboard and mouse hotkey launcher for folders, apps, URLs, and screen clicks."
                          BackgroundColor="transparent"
                          Square150x150Logo="Assets\Square150x150Logo.png"
                          Square44x44Logo="Assets\Square44x44Logo.png">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
      </uap:VisualElements>
      <Extensions>
        <uap5:Extension Category="windows.startupTask"
                        Executable="WinHotKey.exe"
                        EntryPoint="Windows.FullTrustApplication">
          <uap5:StartupTask TaskId="WinHotKeyStartupTask"
                            Enabled="false"
                            DisplayName="{{DISPLAY_NAME}}" />
        </uap5:Extension>
      </Extensions>
    </Application>
  </Applications>

  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
```
- `app.manifest`의 `asInvoker`·`PerMonitorV2`는 `runFullTrust` Desktop Bridge 환경에서 그대로 유효하며 WACK에 완전히 호환된다.
- 네트워크 직접 통신이 없으므로 불필요한 `internetClient` 등 추가 Capability는 선언하지 않는다.

#### 3) Microsoft Store 필수 시각 자산 (`packaging/msix/Assets/`, `scripts/generate-msix-assets.ps1`)
자체 제작 폴더+번개 엠블럼(`#1890F0 → #005AB4` 둥근 배지 + 흰색 폴더 + 파란 번개)을 벡터 기반으로 고해상도 PNG 일괄 생성한다.
> [!IMPORTANT]
> **`PRI175` 중복 리소스 오류 방지 규칙**: `Assets\` 폴더에는 반드시 배율·크기 수식자가 붙은 파일(`*.scale-*.png`, `*.targetsize-*.png`, `*.altform-unplated_targetsize-*.png`, `*.altform-lightunplated_targetsize-*.png`)만 생성·배치하고, **무접미사 기본 파일(`StoreLogo.png` 등)을 중복 배치하지 않는다.** (`AppxManifest.xml`이 논리 경로 `Assets\StoreLogo.png`를 가리키고 `makepri.exe`가 `resources.pri`로 수식 파일들을 매핑한다.)
| 자산 베이스명 | 생성 변형 | 용도 |
| :--- | :--- | :--- |
| `StoreLogo` | `scale-100` (50px), `scale-125` (63px), `scale-150` (75px), `scale-200` (100px), `scale-400` (200px) | Store 목록·설치 창 로고 |
| `Square44x44Logo` | `scale-100/125/150/200/400` + `targetsize-16/24/32/48/256` + `altform-unplated_targetsize-*` + `altform-lightunplated_targetsize-*` | 시작 메뉴 목록·설정·작업표시줄 아이콘(다크/라이트 양쪽 배경판 제거) |
| `Square150x150Logo` | `scale-100` (150px), `scale-125` (188px), `scale-150` (225px), `scale-200` (300px), `scale-400` (600px) | 시작 메뉴 기본 타일 |
| `Wide310x150Logo` | `scale-100` (310×150), `scale-125` (388×188), `scale-150` (465×225), `scale-200` (620×300), `scale-400` (1240×600) | 와이드 타일·Store 배지 |

#### 4) 패키징 파이프라인 (`scripts/build-msix.ps1`)
1. **임시 스테이징(`%TEMP%\winhotkey-msix-staging\<guid>`)**: Google Drive 파일 잠금과 저장소 오염을 차단한다.
2. **조건부 MSIX Publish (`PublishSingleFile=false`)**:
   ```powershell
   dotnet publish src/WinHotKey/WinHotKey.csproj -c Release -r win-x64 --self-contained true `
     -p:IsMsixBuild=true `
     -p:PublishSingleFile=false `
     -p:PublishReadyToRun=true `
     -p:DebugType=none `
     -p:DebugSymbols=false `
     -o $stagingDir
   ```
   - MSIX 컨테이너 자체가 ZIP 기반 압축 및 블록 맵 무결성을 제공하므로 `PublishSingleFile=false`가 이중 압축 방지·WACK 바이너리 검사 친화성·업데이트 델타 효율 면에서 정석이다.
   - `portable.flag`와 **`README.txt`(GitHub용 포터블 안내 및 Ko-fi 후원 링크 포함)는 의도적으로 스테이징에서 제외**한다.
   - `LICENSE.txt`·`THIRD-PARTY-NOTICES.txt`·`PRIVACY.md`·`Assets\*.png` 및 템플릿에서 치환한 **`AppxManifest.xml`**을 **`makepri.exe` 실행 전에** 스테이징 루트에 배치한다.
3. **단일 통합 리소스 인덱스(`resources.pri`) 생성**:
   - `makepri.exe createconfig /cf $priConfig /dq lang-ko-KR_scale-100 /pv 10.0.0 /o`
   - 단독 `.msix`에서 `resources.scale-*.pri` 분할을 방지하기 위해 `$priConfig`의 `<packaging>/<autoResourcePackage>` 노드를 제거한 뒤 `makepri.exe new /pr $stagingDir /cf $priConfig /mn $stagingDir\AppxManifest.xml /of $stagingDir\resources.pri /o`를 실행해 35종 아이콘을 단일 `resources.pri`로 통합한다.
   - 생성 후 임시 `$priConfig` 파일은 스테이징 폴더 밖(또는 삭제)으로 정리한다.
4. **MSIX 패키징**: `makeappx.exe pack /d $stagingDir /p $outputMsix /o`:
   - **스토어 제출용(기본값)**: `dist/WinHotKey-1.3.4-x64.msix` (**미서명** 출력 — Partner Center 업로드 후 Microsoft가 공식 서명). 파라미터 `-IdentityName`, `-Publisher`, `-DisplayName`, `-PublisherDisplayName`으로 Partner Center 값 주입.
   - **로컬 테스트/WACK용(`-DevSign`)**: `dist/WinHotKey-1.3.4-x64-dev.msix` (임시 개발 Identity `WinHotKey.Dev` / `CN=WinHotKeyDev` + 로컬 자체 서명 인증서로 `signtool.exe sign /fd SHA256` 서명 → 로컬 사이드로드 설치 및 `appcert.exe` 검증).
5. **일반 개발 캐시 자동 복구 (`finally`)**: MSIX Publish 과정에서 `src/WinHotKey/obj/project.assets.json`이 `net10.0-windows10.0.19041.0`으로 갱신되므로, 스크립트 종료(`finally`) 시 `dotnet restore WinHotKey.sln`을 수행해 일반 개발·테스트(`net10.0-windows`)에서 `NETSDK1005` 오류가 발생하지 않도록 복구한다.
6. **심사 문서 산출물**:
   - 루트 `PRIVACY.md` (한/영 개인정보처리방침 — Partner Center Privacy Policy URL에 GitHub 공개 URL 등록)
   - `docs/store-submission.md` (`runFullTrust`·`WH_MOUSE_LL`·`F-16` 1회 클릭 사유서, 한/영 스토어 설명·스크린샷 규격, WACK 검증 체크리스트)

---

## 10. 성능 측정 방법

| 지표 (PRD §6) | 방법 | 표본 |
| :--- | :--- | :--- |
| 앱 내부 반응 ≤ 50ms | `WM_HOTKEY` 또는 **(v1.3)** `WH_MOUSE_LL` 수신 → `Thread.Start()` 직전까지 `Stopwatch`, `hotkey.dispatch_ms` 로그 | 50회, p95 |
| 체감 오픈 p95 ≤ 1s | 진단 빌드: `WM_HOTKEY` 시각 → `SetWinEventHook(EVENT_OBJECT_SHOW)`로 새 `CabinetWClass` 창 표시 시각 | 로컬 SSD 폴더 30회 |
| 대기 메모리 ≤ 70MB | 창 숨김 10분 후(및 `--minimized` 기동 후) `\Process(WinHotKey)\Working Set - Private` | 3회 평균 |
| 유휴 CPU ≤ 0.5% | `typeperf "\Process(WinHotKey)\% Processor Time" -si 1 -sc 600` 평균 ÷ 논리 코어 수 | 10분 |
| **(v1.3)** 마우스 훅 1000Hz 고속 이동 | 마우스 항목 1개 이상 활성 상태에서 1000Hz 마우스 연속 고속 이동 30초간 `typeperf` CPU 증가(≤ 1%) 및 `파일 열기` 모달 중 커서 끊김 0회 확인 (`T-31`) | 30초 × 3회 |
| 시작 ≤ 1.5s | `Process.StartTime` → `startup.complete` 로그 시각 (Release, 로컬 폴더, 콜드 1회 + 웜 9회) | 10회 |
| 배포 크기 (확정) | 릴리스 빌드별 ZIP(≤ 75MB) · 압축 해제 폴더(≤ 175MB) · `Setup.exe`(≤ 60MB) 비회귀(`0 MB` 증가) 및 **(v1.3.4)** `MSIX`(≤ 90MB, **실측 81.58 MB**) 크기 확인 (`Q-2` 확정) | 릴리스별 1회 |

측정 결과는 `docs/perf-v1.0.md`에 기록한다.

---

## 11. 테스트 계획

### 11.1 단위 테스트 (`tests/WinHotKey.Tests`, xUnit — 16개 파일, 총 235개 케이스)
| 테스트 파일 / 대상 | 케이스 수 | 주요 검증 내용 |
| :--- | :---: | :--- |
| `HotkeyValidatorTests` (`HotkeyValidator`) | 43 | PRD F-05 표 모든 행, 같은 키 재입력(`Unchanged`), 비활성 항목과 중복 |
| `ScreenClickTests` (`ClickTargetSpec`, `ScreenClickLaunchStrategy`, `ConfigImportPlanner`) | 23 | `click://` 파싱·왕복, `screen`/`activeWindow` 범위 판정, 가상 데스크톱 `[0, 65535]` 정규화, 수식 키 대기·전략 실행, `click` 가져오기/내보내기 |
| `UrlFeatureTests` (`UrlNormalizer`, `DropClassifier`, `UrlLaunchStrategy`) | 20 | `http`/`https` 검증·정규화, 위험 스킴 차단, `.url` 파일 파싱 |
| `InstalledAppsAndSearchTests` (`AppSearchMatcher`, `DropClassifier`) | 18 | 설치 앱 검색, 한글 초성 매칭(`ㄱㅅㄱ` 등), `.exe`/`.lnk` 분류 |
| `KeyCaptureMapperAndFormatterTests` (`KeyCaptureMapper`, `KeyFormatter`) | 17 | `Key.System`, `Key.ImeProcessed`, 무시 키, 수식 키 정렬, 확장 키 bit-24 폴백 |
| `LocalizationTests` (`Strings`) | 15 | 한국어/English 키 일치, 포맷 인자, 실시간 언어 전환·폴백 |
| `V11FeaturesTests` (`ExplorerPathMatcher`, `WindowBoundsValidator`, `FocusOrOpenFolderStrategy`) | 10 | F-11 활성 탭 우선 탐색기 매칭·포커스, F-12 멀티 모니터 창 영역 안전 복귀 |
| `RecordingSessionTests` (`RecordingSession`) | 7 | 모든 전이, `PendingConfirm` 중 `Deactivated`·타이머 무시, 롤백, `Resume(Recording)` 보장 |
| `StartupDecisionTests` (`StartupDecision`) | 7 | §8.2 진리표 모든 행 + `StartupApproved` 짝/홀 바이트 판별 |
| `ConfigSerializerAndServiceTests` (`ConfigSerializer`, `ConfigService`, `AtomicFileWriter`) | 5 | Source-gen 왕복, 한글 비이스케이프, `[JsonExtensionData]`, bak 복구/corrupt 보존, 공유 위반 재시도 |
| `ConfigImportExportTests` (`ConfigImportPlanner`) | 3 | JSON 내보내기/가져오기 `Merge`·`Replace`, 중복/차단 단축키 필터링 |
| `GlobalHotkeyServiceTests` (`GlobalHotkeyService`) | 3 | `MOD_NOREPEAT` 전달, `ApplyAll` 실패 목록, `SuspendReason` 중첩(`UserPause \| Recording \| Picking`) 격리 |
| `PathNormalizerAndDropClassifierTests` (`PathNormalizer`, `DropClassifier`) | 3 | 대소문자, 끝 `\`, 드라이브 루트, 환경 변수, 폴더/파일/`.lnk` 드롭 |
| `MouseTriggerAndSchemaTests` (`MouseTriggerMatcher`, `SchemaV1ToV2Migration`, `HotkeyValidator`, `KeyFormatter`, `GlobalHotkeyService`) | 24 | 수식 키 없는 단독 `MButton`/`XButton1`/`XButton2` 차단, 좌/우클릭 차단, 다운/업 쌍 소비(수식 키 선해제 포함), `Win` 키 혼입 무시, `LLMHF_INJECTED` 필터, 훅 지연 생성/해제 및 녹화 가로채기 전달, `v1 → v2` 무손실 마이그레이션, `minAppVersion` 읽기 전용 안내, 한국어/영어 마우스 표기 |
| `ListOrderAndResetTests` (`ListOrderHelper`, `BatchDeletePreviewFormatter`, `StartupDecision`, `AppVersionInfo`) | 19 | 단일/다중 선택 드래그 순서 변경(`MoveItems`), 자기 위치 드롭 무변경(`Changed=false`), 키보드 1칸 인접 이동(`MoveByStep` 연속·비연속·경계·빈 목록), 다중 삭제 미리보기 포맷(1개/2~5개/6개 이상/공백 폴백), 자동 실행 소유 경로 판정, 어셈블리 버전 단일 출처 확인 |
| `MsixAndStoreComplianceTests` (`StartupTaskMapper`, `ConfigService`, `LoggingService`, `Strings`, `MainViewModel`) | 18 | `StartupTaskMapper` 5상태·차단 전이·공식 `ms-settings:startupapps` URI 전수 검증, `ConfigService` Store 모드(`overrideIsPackaged=true`, `portable.flag` 무시, `IsInCloudSyncFolder=false`), `LoggingService` Store 모드 `portable-logs.flag` 무시, `Strings`/`MainViewModel` 후원 키·외부 후원 URL·커맨드 미존재 및 신규 한/영 키·버전(`1.3.4`) 정합성 검증 |

### 11.2 수동 테스트 매트릭스
| # | 시나리오 | 기대 결과 |
| :--- | :--- | :--- |
| T-01 | 한글 IME 켠 상태로 `Ctrl+Alt+1`, `Ctrl+Alt+D` 녹화 | 정확히 캡처·표시 |
| T-02 | 레코더에서 등록된 키 재입력 — ① 같은 항목 ② 다른 항목 | ① 폴더 안 열림, 변화 없이 종료 ② 폴더 안 열림, 중복 안내, 기존 키 유지 |
| T-03 | `Shift+A`, `Ctrl+C`, `F5`, `Alt+1` 녹화 | 앞 둘 차단, 뒤 둘 확인 창 후 선택 |
| T-04 | 단축키 3초 길게 누름 | 창 정확히 1개 |
| T-05 | 오프라인 Drive / 없는 UNC 경로 단축키 연타 | UI 멈춤 없음, 스레드 누적 없음, OS 에러 팝업 없음, 1.5초 안에 `연결 대기`/`없음` 표시 |
| T-06 | 작업 관리자(관리자 권한) 포그라운드에서 단축키 | 결과 기록 (`Q-1` 결정 근거), 크래시·멈춤 없음 |
| T-07 | 잠금 해제 / 절전 복귀 / RDP 재연결 후 단축키 | 정상 동작 |
| T-08 | 실행 중 재실행 — 일반 / `--minimized` / 빠른 연속 2회 실행 | 일반: 기존 창 앞으로 / `--minimized`: 창 없이 종료 / 연속 실행 경합 없음 |
| T-09 | 드롭 — 폴더 여러 개, 폴더 `.lnk`, 파일, 중복 폴더 | 일괄 추가 / 실제 폴더 추가 / 무시 안내 / 기존 항목 강조 |
| T-10 | `편집...`에서 다른 항목과 같은 경로로 변경 | 중복 안내, 저장 차단 |
| T-11 | *(v1.0~v1.3.1 이력 — v1.3.2에서 트레이 메뉴 3항목 단순화로 제거)* 일시 중지 상태에서 트레이 `빠른 열기` | *(이력 보존)* 최대 10개 표시, 폴더 열림 |
| T-12 | 일시 중지 중 다른 앱이 키 선점 → 재개 → `재시도` | 해당 항목만 `충돌`, 실패 건수 알림, 선점 해제 후 재시도 성공 |
| T-13 | 작업 관리자 `시작 앱`에서 끈 뒤 창 열기 | 불일치 안내 |
| T-14 | `config.json` 손상 / 본 파일·bak 모두 손상 | bak 복구 / corrupt 보존 후 초기 시작 |
| T-15 | 자동 실행 ON — 포터블 폴더 이동 / 복사본 실행 | 이동: 자동 갱신 / 복사본: 변경 없음 + 배너 |
| T-16 | `explorer.exe` 강제 종료 후 재시작 | 트레이 아이콘 복원, 클릭 동작 |
| T-17 | 라이트·다크·고대비, 모니터별 100%·150% 배율 | 렌더링 깨짐 없음 |
| T-18 | 녹화 중 15초 방치 / 창 밖 클릭 | 녹화 취소, 단축키 정상 동작 (`UserPause`였다면 일시 중지 유지) |
| T-19 | 녹화 중 `F5` 입력 → 확인 창에서 ① 계속 ② 취소 | ① `F5` 등록 ② 기존 키 유지 — 확인 창 표시 중 녹화 취소되지 않음 |
| T-20 | 항목 A를 오프라인 경로로 실행(멈춤) 중 항목 B 단축키 | B 폴더가 즉시 열림, 앞에 표시됨 |
| T-21 | 읽기 전용 폴더에서 포터블 실행 | 단축키 동작, 편집 UI 비활성화, 배너 표시 |
| T-22 | Google Drive 폴더 안에서 포터블 실행 후 설정 연속 변경 | 설정 파일 손상 없음, 동기화 안내 표시 |
| T-23 | **(v1.2)** 멀티 모니터·이종 DPI(100%/150%)에서 `⌖` 피커로 좌표 지정 후 단축키 클릭 | 피커가 클릭을 흡수하고, 단축키 실행 시 지정 위치 1px 이내 정확히 클릭 |
| T-24 | **(v1.2)** 브라우저 링크 위 좌표에 `Ctrl+Alt+1` 등록 후 키를 누른 채 클릭 실행 | `Ctrl+Click`(새 탭) 오동작 없이 일반 좌클릭으로 동작 (`WaitOrReleaseModifiers`) |
| T-25 | **(v1.2)** 보조 모니터 좌표를 `screen` 모드로 등록 후 보조 모니터 분리 | `DisplaySettingsChanged`로 `화면 범위 밖` 표시, 실행 시 클릭 차단 및 트레이 알림 |
| T-26 | **(v1.2)** `activeWindow` 모드 + 좌/더블/우클릭 + 커서 복귀 On/Off | 창 이동 후에도 창 상대 위치 클릭, 커서 복귀 On 시 원래 위치 복원, `Esc`/우클릭 피커 취소 정상 |
| T-27 | **(v1.3)** 레코더에서 ① 단독 `마우스 뒤로`/`휠 클릭` ② 창 내부 `Ctrl + 마우스 뒤로`/`휠 클릭` ③ 창 바깥 `마우스 뒤로`/`Ctrl + 마우스 뒤로` | ① 차단·안내 ② 즉시 녹화 및 `Ctrl + 마우스 뒤로`/`Ctrl + 마우스 휠 클릭` 표시 ③ 아래 창 누수 없이 녹화 취소 + 단축키 버튼 붉은 강조·상단 팝업 안내 |
| T-28 | **(v1.3)** 브라우저·탐색기 포그라운드에서 `Ctrl + 마우스 뒤로`/`휠 클릭` 실행(`Ctrl`을 먼저 떼고 마우스 버튼 해제) | 페이지가 뒤로 가거나 자동 스크롤되지 않고 지정 항목만 정확히 1회 실행 |
| T-29 | **(v1.3)** 메모장·Chrome·탐색기 포그라운드에서 `Alt + 마우스 뒤로`/`휠 클릭` 실행 후 `Alt` 해제 | 대상 앱 메뉴바 포커스가 열리지 않고 지정 항목만 정상 실행 (`Q-6` 검증) |
| T-30 | **(v1.3)** `Ctrl + 마우스 뒤로`/`휠 클릭`에 `F-16 좌표클릭` 연결 실행 + `Win + Ctrl + 마우스 뒤로` 입력 | 좌표클릭은 마우스 버튼·수식 키 해제 후 1회 정확 클릭 / `Win` 혼입 입력은 오발동 없이 무시 |
| T-31 | **(v1.3)** `파일 열기` 모달 표시 중 & 1000Hz 마우스 고속 이동 · 절전/잠금 복귀 | 커서 끊김 0회, 모달 중·절전/잠금 복귀 후 마우스 단축키 정상 동작 (활성 마우스 항목 0개 시 훅 해제 확인) |
| T-32 | **(v1.3)** `schemaVersion: 1` 자동 마이그레이션 & 더 높은 버전(`schemaVersion: 99`, `minAppVersion: "9.0.0"`) 로드 | `v1`은 기존 항목 무손실 `v2` 변환 / 상위 버전은 읽기 전용 배너에 `"v9.0.0 이상으로 업데이트해 주세요"` 안내 표시 |
| T-33 | **(v1.3.2)** 항목 단일·다중 드래그 순서 변경(미지원 타입 포함) + 연속 `Alt + ↑`/`↓` 이동 + 앱 재시작 확인 | 파란 삽입선·스로틀 자동 스크롤 정상, 연속 `Alt + ↑`/`↓` 포커스 유지, 더블클릭·`Ctrl/Shift` 클릭·체크박스·외부 폴더 드롭과 충돌 없음, 재시작 후 변경 순서 유지 |
| T-34 | **(v1.3.2)** `Ctrl`·`Shift`·`Ctrl+A` 다중 선택(미지원 타입 포함) 후 `−` 버튼 및 `Delete` 키 일괄 삭제 + `Ctrl+클릭`으로 0개 선택 | 0개 선택 시 `−` 즉시 비활성화, 1개는 즉시 삭제 / 2개 이상은 대상 이름 미리보기(최대 5개+`외 N개`) 포함 확인 창(기본 `아니오`), 승인 시 전역 키보드·마우스 훅 일괄 해제 및 인접 항목 선택 |
| T-35 | **(v1.3.2)** 단축키 녹화 중 `Delete` 입력 및 `HotkeyRecorderBox`·`편집...`·체크박스 포커스 상태에서 `Delete`·`Alt + ↑`/`↓` 입력 | 녹화 중에는 단축키만 해제(항목 유지), 비녹화 대화형 컨트롤 포커스에서는 항목 삭제·순서 이동이 발생하지 않음 |
| T-36 | **(v1.3.2)** 창을 최대화·크게 늘리고 영어로 전환한 뒤 `⚙ → 설정 초기화...` 실행(취소 → 승인) + 별도 설치본 자동 실행 공존 확인 | `아니오` 기본 선택, 승인 시 모든 항목·전역 단축키/마우스 훅 해제·옵션 초기화·창이 즉시 Normal 740×490 중앙 복원(재실행 후 유지), 영어 UI 유지, 타 경로 설치본의 `Run`은 보호 |
| T-37 | **(v1.3.2 `F-21` 이력)** 표준 타이틀 바 Snap Layouts · 트레이 우클릭 메뉴(3항목) · 좌측 사이드바(옵션 2개) · `⚙` 팝업 정리 확인 *(후원 버튼 제거 검증은 v1.3.4 `T-38`로 이관)* | Snap Layouts 정상, 트레이 우클릭에 항목 목록 미노출(3항목만 표시) |
| T-38 | **(v1.3.4 `F-22`)** MSIX 사이드로드 실행 후 `⚙` 팝업 및 전체 UI 확인 + 항목 추가·재시작 저장 복원 | 외부 후원 버튼·결제 링크 0개, 좌측 배지 `스토어 모드`/`Store Mode` 표시(동기화 안내·경로 불일치 배너 미표시), MSIX 가상화 `%APPDATA%\WinHotKey\config.json` 정상 저장·복원 |
| T-39 | **(v1.3.4 `F-22`)** MSIX `StartupTask` 로그인 자동 시작 + Windows 설정에서 시작 앱 끔(`DisabledByUser`) → 체크 클릭 → 확인 팝업(`예`)으로 `시작 프로그램 > 시작 앱` 열림 → 다시 켠 뒤 창 복귀 + `F-20` 설정 초기화 | 로그인 시 창 없이 트레이 조용히 시작(`ActivationKind.StartupTask`), `DisabledByUser` 체크 클릭 시 체크 복원·확인 팝업(`예` → `ms-settings:startupapps` 바로 열림), Windows 설정에서 다시 켠 뒤 메인 창 복귀 시 체크박스 자동 갱신·좌측 안내 및 하단 피드백 자동 정리, `F-20` 초기화 시 `StartupTask.Disable()` 적용(타 비패키지 `Run` 무영향) |
| T-40 | **(v1.3.4 `F-22`)** MSIX `runFullTrust` 환경에서 중복 실행(단일 인스턴스), 전역 키보드·마우스 측면·휠 단축키(`F-17`), 화면 클릭(`F-16`) 실동작 | 중복 실행 시 기존 창 포커스(`SingleInstanceService`), 전역 키보드·마우스 단축키 및 `SendInput` 화면 클릭이 비패키지와 동일하게 정상 동작 |
| T-41 | **(v1.3.4 `F-22`)** 로컬 사이드로드 설치·제거(가상화 데이터 정리) + WACK(`appcert.exe`) 인증 검사 + 기존 포터블·`Setup.exe` 비회귀·크기 확인 | MSIX 제거 시 가상화 설정·로그 OS 자동 정리, WACK 핵심 테스트 통과, `WinHotKey-1.3.4-x64.msix` ≤ 90MB, 비패키지 빌드 테스트 전수 통과 및 용량 증가 `0 MB` 확인 |

> PRD의 v1.0 DoD는 T-01~T-20, v1.2 DoD는 T-23~T-26, v1.3 DoD는 T-27~T-32, v1.3.2 DoD는 T-33~T-37, **v1.3.4 DoD는 T-38~T-41**을 실기 검증 항목으로 지정한다. T-21, T-22는 Phase 3 추가 검증 항목이다.

---

## 12. 위험과 스파이크

| # | 위험 | 확인 방법 | 실패 시 대안 |
| :--- | :--- | :--- | :--- |
| R-1 | 배포 크기·시작 시간 트레이드오프 | `PublishSingleFile`(추출 없음) vs `false` × `ReadyToRun` 유무별 publish 실측 | ✅ `Compression=false + R2R=true` 확정 (`Q-2`, `perf-v1.0.md`) |
| R-2 | Google Drive 경로에서 `File.Replace` 미지원·실패 | 테스트 앱으로 Drive 폴더에서 1,000회 저장 반복 | ✅ Drive 실측 100% 성공 + `Copy`→`Move` 대체 경로·5회 백오프 유지 |
| R-3 | 관리자 권한 창 포그라운드에서 단축키·클릭·마우스 훅 제약 | `T-06` 실측 기록 (`Q-1`) | ✅ `asInvoker` 유지 확정 (관리자 승격 비목표); UIPI 제약은 UI·README 안내 |
| R-4 | Drive 가상 드라이브 연결 시 `WM_DEVICECHANGE` 미발생 | 로그인 직후 Drive 연결 시점 로그 확인 | 보류 (`Q-3`) — 현행 이벤트 + 창 활성화 재확인 유지, 필요 시 `Offline` 60초 폴링 검토 |
| R-5 | `ThemeMode` Fluent 테마의 고대비·컨트롤 렌더링 결함 | T-17 사전 확인 | 고대비일 때 `ThemeMode="None"`으로 전환 |
| R-6 | 한국어 IME에서 `ImeProcessedKey` 동작 차이 (신·구버전 IME) | T-01을 두 IME 설정에서 확인 | `HwndSource` 훅에서 `WM_KEYDOWN`/`WM_SYSKEYDOWN` 직접 처리 |
| R-7 | 미서명 exe 백신 오탐 (`WH_MOUSE_LL` 추가 포함, `Q-5`) | Release 빌드 Windows Defender + VirusTotal 사전 확인 | README 안내, 코드 서명·MS Store 배포 검토 |
| **R-8** | **(v1.3)** `Alt + 마우스 뒤로/앞으로/휠 클릭` 실행 후 대상 앱 메뉴바 포커스 누수 (`Q-6`) | T-29 실측 (Chrome·메모장·탐색기) | 메뉴 마스킹 키(`VK 0xE8` 다운/업 주입) 적용, 미해결 시 `Alt` 조합 경고/대안 마스킹 검토 |
| **R-9** | **(v1.3)** `WH_MOUSE_LL` 훅 타임아웃·커서 버벅임 (모달·1000Hz 마우스·절전 복귀) | T-31 실측 | UI 스레드 완전 분리(`DedicatedMouseHookThread`) + 절전/잠금 복귀 시 훅 자가 재설치 |
| **R-10** | **(v1.3)** 녹화 가로채기 훅이 경고 모달 또는 창 닫기 조작을 방해 | T-27 + `PendingConfirm` 실측 | ✅ `WH_MOUSE_LL` 녹화 가로채기로 전환 + `PendingConfirm`·모든 이탈 경로에서 즉시 `EndRecordingMouseIntercept()` 강제 |
| **R-11** | **(v1.3.2)** `ListBox` 드래그 순서 변경과 더블클릭·다중 선택·외부 파일 드롭 간 이벤트 충돌 | T-33 + T-34 실측 | ✅ 내부 전용 포맷 분리 + ≥ 6px 드래그 임계값 + 대화형 자식 컨트롤 제외 + `Run` 등 `ContentElement` 안전 탐색 |
| **R-12** | **(v1.3.4)** MSIX `runFullTrust` 컨테이너에서 `SingleInstanceService` Mutex/Named Pipe ACL · `WH_MOUSE_LL` · `SendInput` 동작 제약 | T-40 로컬 사이드로드 실측 | ✅ 로컬 사이드로드 실기 확인 완료 (`T-40` 정상 동작) |
| **R-13** | **(v1.3.4)** Microsoft Store 심사 시 `runFullTrust`·`WH_MOUSE_LL`·`F-16` 1회 클릭 소명 요구 또는 `WinHotKey` 앱 이름 선점 | `docs/store-submission.md` 사전 준비 + Partner Center 제출 심사 | 비연사 1회 클릭·훅 자동 해제·무통신·MIT 공개 저장소 근거로 소명; 앱 이름 선점 시 `WinHotKey Launcher` 등 대체 표시명 주입(`Package.appxmanifest.template`) |

---

## 변경 이력
| Rev | 날짜 | 주요 변경 |
| :--- | :--- | :--- |
| 1.0 | 2026-12-14 | 초안 작성 (PRD Rev 1.5 기반) |
| 1.1 | 2026-12-14 | **양쪽 TRD 검토·통합**: ① `HWND_MESSAGE`가 `WM_DEVICECHANGE` 브로드캐스트를 받지 못하는 결함을 **숨김 최상위 창(`HiddenMessageWindow`)**으로 수정 ② `GlobalHotkeyService`에 **`SuspendReason` 플래그(`UserPause \| Recording`)** 도입 ③ `ShellExecuteLaunchStrategy`에 **격리 STA 워커 내부 디렉터리 검증 + 끝 `\` 보장 + 1.5s 지연 타이머 + 동시 상한(8)** 추가(오실행·OS 에러 팝업 차단) ④ `KeyFormatter`를 고정 테이블 + `MapVirtualKeyExW` + 확장 키 bit-24 폴백 하이브리드로 보강 ⑤ **Named Pipe 조기 시작 + 클라이언트 5회 재시도**로 중복 실행 경합 제거 ⑥ `--minimized` **`MainWindow` 지연 생성** 및 `SessionEnding` 종료 훅 명시 ⑦ `System.Text.Json` **Source Generation + 한글 비이스케이프 + `[JsonExtensionData]`** 결합 ⑧ Phase 0 스파이크에 `PublishSingleFile=true(IncludeNativeLibrariesForSelfExtract=false)` 후보 추가 |
| 1.2 | 2026-12-14 | **v1.1~v1.2 구현 현행화**: ① 6종 실행 전략(`FocusOrOpenFolderStrategy`, `AppLaunchStrategy`, `FocusOrToggleAppStrategy`, `UrlLaunchStrategy`, `ScreenClickLaunchStrategy`) 및 `LaunchActionKind`/OSD 연동 반영 ② v1.2 솔루션 트리·`WinHotKey.csproj`(`1.2.0`)·`schemaVersion: 1` 확장 스키마(`language`, `windowBounds`, 4종 `type`, `ConfigImportPlanner`) 갱신 ③ `SuspendReason.Picking` 및 `PathHealthService`의 4종 상태 확인 + `DisplaySettingsChanged` 반영 ④ §8.5(v1.1 고도화 명세) 및 §8.6(v1.2 화면 클릭 엔진·모니터별 물리 좌표 피커·수식 키 간섭 방지) 신설 ⑤ 단위 테스트 현황(13개 파일, 174개 케이스) 및 v1.2 수동 테스트(`T-23`~`T-26`) 추가 ⑥ §9.3 `F-15` 사용자 단위 설치형 배포(`installer/WinHotKey.iss`, `scripts/build-release.ps1`) 반영 |
| 1.3 | 2026-12-15 | **v1.3 `F-17` 마우스 측면 버튼 조합 설계 반영 (PRD Rev 1.9 기준)**: `DedicatedMouseHookThread`, `MouseTriggerMatcher`, `MainWindow` 창 마우스 캡처 녹화·외부 시도 팝업, `schemaVersion: 2`(`v1→v2` 마이그레이션 + `minAppVersion`), `F-16` 버튼 해제 대기, `T-27~T-32`·`R-8~R-10` 추가 |
| 1.4 | 2026-12-15 | **Rev 1.3 비판적 검토 10건 보강**: ① `DedicatedMouseHookThread` GC 델리게이트 고정(`GC.KeepAlive`)·`PeekMessage`+`ManualResetEventSlim` 결정론적 시작/종료·단일 파일 `hMod = nint.Zero`·UI `Dispatcher.BeginInvoke` 마샬링 경계·`ResetTransientState()` 고착 방지 명시 ② `Alt` 메뉴 마스킹 키(`VK 0xE8`) 훅 스레드 동기 주입으로 변경(레이스 제거) ③ 창 바깥 `XButton` 시도 시 `PreviewMouseUp`까지 흡수 후 캡처 해제 + 녹화 칸 외 좌클릭 소비 + `IsOutsideMouseWarning`을 `IsConflict`와 분리 ④ `ConfigSerializer` 기본 `DefaultMigrations` 내장 + 상위 스키마 역직렬화 실패 시 `.corrupt` 오격리 차단 + 메모리 우선 마이그레이션 시점 확정 ⑤ `WTSUnRegisterSessionNotification` 쌍 해제 및 §1/`DropClassifier` 문서 정합성 정리 |
| 1.5 | 2026-12-15 | **PRD↔TRD 종합 교차 검토 15건 일괄 반영 ([PRD.md](./PRD.md) Rev 1.10 동기화)**: ① §5.1.1 창 내부 `XButton`도 `Down` 스냅샷 → `Up` 흡수·캡처 해제 후 커밋으로 일원화하고 모든 취소 경로에서 대기 플래그 초기화 ② §5.3 마우스 훅 설치 실패 롤백 전용 문구 분기 및 4상태 FSM 다이어그램에 `Mouse.Capture`·외부 `XButton` 전이 반영 ③ §5.4 `HotkeyValidator` 번호 오기 수정 + 비허용 마우스/무효 VK 차단 단계 추가 ④ §7.3/§7.4 `ReadOnlyReasonKind` 구조화(중복 접두사 제거·한/영 전환)·`ConfigImportPlanner`의 `minAppVersion` 처리·`IConfigMigration.FromVersion` 시그니처 통일·`Export` v2 명시 ⑤ §3.1(4상태)·§3.5(마우스 훅/WTS 종료)·§4.1(`WM_POWERBROADCAST`/`WM_WTSSESSION_CHANGE`)·§6.1(6종 전략·환경 변수 선별 확장·OSD)·§8.3(`click` 제외·마우스 표기)·§8.4(`Mouse.Capture`)·§8.6(`[ + \| - \| ⌖ 좌표클릭 ]`)·§9.2(파일 수)·§10(1000Hz·`WH_MOUSE_LL` 측정)·§12(`R-1`~`R-4`) 전면 정합화 |
| 1.6 | 2026-12-16 | **v1.3.2 `F-18`~`F-20` 기술 설계 반영 ([PRD.md](./PRD.md) Rev 1.12 동기화)**: ① §8.7 신설 — `Core/ListOrderHelper.cs`(`MoveItems`/`MoveByStep`), 내부 전용 드래그 포맷·≥ 6px 임계값·삽입선·자동 스크롤·`ObservableCollection.Move` 제자리 재배열, `SelectionMode="Extended"` 다중 선택 + `Delete` 키 포커스 경계 보호 + `Alt + ↑`/`↓` 키보드 이동 + 2개 이상 삭제 미리보기 확인 창, `⚙` 설정 초기화(`ResetWindowBoundsHandler` 즉시 740×490 중앙 복원 + `StartupService.DisableIfOwnedByCurrentPath` + `Reconcile(false)` 동기화 + 언어 유지) ② §8.2·§8.4·§3.4·§11.1·§11.2(`T-33`~`T-36`)·§12(`R-10`/`R-11`) 현행화 |
| 1.7 | 2026-12-16 | **Rev 1.6 비판적 검토 및 PRD Rev 1.13 정합화 반영**: ① §8.7을 §8.6 뒤로 재배치(`8.4 → 8.5 → 8.6 → 8.7` 정상화) ② `F-20` `StartAtLogin` 직접 대입 금지(타 설치본 `Run` 삭제 차단) + `DisableIfOwnedByCurrentPath`/`Reconcile(false)` `Task.Run` 백그라운드 실행 후 `ApplyStartupReconciliation` 반영(UI 스레드 `File.Exists` 블로킹 제거) + `ResetWindowBoundsHandler` `WindowState = Normal` 선행 적용 + `_isReadOnly` `NotifyCanExecuteChangedFor(ResetAllSettingsCommand)` 명시 ③ `F-18` `Alt + ↑`/`↓` `PreviewKeyDown` 확정·간격 보존 1칸 스왑(`MoveByStep`)·이동 후 `ListBoxItem.Focus()` 복원·`Keyboard.Modifiers == None` 오드래그 차단·보류 클릭 수동 포커스·45ms 자동 스크롤 스로틀·스크롤바 여백 보정·가상화 안전 판정 명시 ④ `F-19` `Keyboard.FocusedElement` 동시 검사 + `Core/BatchDeletePreviewFormatter.cs` 순수 분리 ⑤ §2·§4.5·§5.1·§5.3·§7.4의 구 `Mouse.Capture`/`IsMouseSideButton`/`MapMouseXButton` 잔재를 현행 `MButton`+`WH_MOUSE_LL` 녹화 가로채기로 전면 동기화 및 §1·§3.1·§3.4·§11.1·§11.2 현행화 |
| 1.8 | 2026-12-16 | **v1.3.1 컨셉 정합성 검토 반영 ([PRD.md](./PRD.md) Rev 1.14 동기화)**: ① §8.4 `F-21` 반영 — `WindowChrome` 커스텀 타이틀 바 제거 및 OS 표준 Windows 11 타이틀 바(Snap Layouts·고대비·접근성) 복원, 좌측 사이드바 저장 모드 배지 아래 절제된 무채색 Fluent 후원 버튼(`Sidebar.Sponsor` 한/영 전환·기본 `FocusVisualStyle`·비-URL 툴팁) 배치, `OpenSponsorPageCommand`의 `CancelActiveRecordingIfAny()` + `Task.Run` 백그라운드 실행 및 미사용 `SettingsPopup.Sponsor` 키 정리 ② 어셈블리 메타데이터 기반 런타임 버전 단일 출처화(§2.1·§8.4) ③ §9.3 GitHub Releases 설치형+포터블 2종 동시 배포 명문화 ④ `T-37` 추가 및 `R-8` 휠 클릭 문구 정합화 |
| 1.9 | 2026-12-16 | **v1.3.2 실기 피드백 반영 ([PRD.md](./PRD.md) Rev 1.15 동기화)**: ① §8.3 트레이 우클릭 메뉴에서 `빠른 열기` 항목 목록 제거(3항목 단순화) ② §8.4 `새 창 중복 허용` UI(사이드바·`EditItemDialog`) 제거 및 추후 `explorer.exe /n`·`.lnk` 해석 보강 후 재도입 맥락 기록 ③ §8.4 `F-21` `⚙` 설정 팝업 하단 Ko-fi 버튼 정중앙 고대비 검은 글씨(`#111111`) 확정 및 `T-33`·`T-37` 갱신 |
| 1.10 | 2026-12-16 | **v1.3.3 URL 항목 1줄 말줄임 + 전체 URL 줄바꿈 툴팁 반영 ([PRD.md](./PRD.md) Rev 1.16 동기화)** 및 `<Version>1.3.3</Version>` 갱신 |
| 1.11 | 2026-12-16 | **v1.3.4 `F-22` Microsoft Store 전용 MSIX 공식 배포판 · 앱 내 후원 버튼 제거 기술 설계 반영 ([PRD.md](./PRD.md) Rev 1.19 동기화)**: ① §2·§2.1 조건부 `<IsMsixBuild>` (`net10.0-windows` 기본 유지 / MSIX 시 `net10.0-windows10.0.19041.0` + `MSIX_PACKAGED`, 기존 배포 크기 증가 `0 MB`) ② §3.4·§3.5·§7.1·§8.8 `PackageIdentityInterop`(`GetCurrentPackageFullName`, Zero WinRT)·`StorageMode.Store`·`ActivationKind.StartupTask` 조용한 트레이 시작 ③ §8.2·§8.4·§8.8 비동기 `IStartupService` 추상화 + `MsixStartupService` + 순수 `Core/StartupTaskMapper.cs`(5상태) + `[시작 앱 설정 열기]`(`Task.Run` → `ms-settings:startupapps`) + `OnWindowActivated` 단일 비행 스로틀 자동 동기화 + `F-20` 초기화 연동 및 앱 내 외부 후원 UI 완전 제거 ④ §9.4 MSIX 패키징 파이프라인(`Package.appxmanifest.template`·시각 자산 생성·`build-msix.ps1`·`PRIVACY.md`·`docs/store-submission.md`) ⑤ §10(`MSIX ≤ 90MB`)·§11.1(`MsixAndStoreComplianceTests`)·§11.2(`T-38`~`T-41`)·§12(`R-12`·`R-13`) 추가 |
| 1.12 | 2026-12-16 | **PRD↔TRD 최종 교차 점검 일괄 반영 ([PRD.md](./PRD.md) Rev 1.20 동기화)**: ① §9.4 안 A(GitHub `main` 보관·Releases 미게시), `PRI175` 방지(무접미사 기본 PNG 미생성)·`AppxManifest.xml` 선행 배치·`-p:DebugSymbols=false`·`README.txt`(Ko-fi 링크 포함) 의도적 제외·`makepri.exe` 정확 인자·`finally` `dotnet restore WinHotKey.sln` 복구 명시 ② §8.8 `ToggleStartAtLoginAsync` `try/catch/finally` 예외 원복·잠금 해제 보장 ③ §8.4 최소 창(`640×420`) 사이드바 겹침 방지 규격(3줄 이내·컴팩트 버튼), 후원 버튼 이력 표기, `PRD §3.7` 절 번호 수정 ④ §6.1·§8.6·§11.2(`T-11`) 구 트레이 `빠른 열기` 이력 표기 정리 |
| **1.13** | 2026-12-16 | **v1.3.4 구현·로컬 실기 검증 완료 현행화 (`51793fc`, [PRD.md](./PRD.md) Rev 1.21 동기화)**: ① §8.2·§8.4·§8.8·§11.2(`T-39`) `DisabledByUser` UX를 확인 팝업(`예` → `ms-settings:startupapps`) + 복구 시 하단 `InlineFeedback` 자동 정리로 통일 ② §9.4 `<autoResourcePackage>` 제거를 통한 단일 통합 `resources.pri` 생성 및 `altform-lightunplated` 포함 35종 아이콘 반영 ③ §10 `MSIX` 실측 크기(**81.58 MB**)·§11.1 단위 테스트 235개 통과·§12 `R-12` 실기 검증 완료 기록 |
