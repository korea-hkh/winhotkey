# TRD: WinHotKey — 기술 요구사항 정의서

| 항목 | 내용 |
| :--- | :--- |
| 문서 버전 | **Rev 1.2 (v1.0~v1.2 현행화)** |
| 대상 제품 버전 | v1.0 (MVP) / v1.1 (고도화) / **v1.2 (화면 클릭 단축키)** |
| 작성일 | 2026-12-14 |
| 관련 문서 | 제품 요구사항: [PRD.md](./PRD.md) (Rev 1.7) |

> [!NOTE]
> 이 문서는 PRD의 요구사항을 **어떻게** 구현할지 정의합니다. 요구사항 ID(F-xx)는 [PRD.md](./PRD.md)를 따릅니다. PRD와 이 문서가 충돌하면 **PRD가 우선**이며, 이 문서는 구현 중 실측 결과에 따라 갱신합니다.

---

## 1. 범위와 원칙

- **핫패스 비차단**: 단축키 수신 스레드(UI 스레드)에서는 파일 시스템·네트워크·셸 호출을 절대 하지 않는다.
- **순수 로직 분리**: 유효성 검사, 키 캡처 매핑, 키 표시 포맷팅, 경로 정규화, 설정 직렬화, 자동 실행 판단, 드롭 분류, 녹화 상태 머신은 Win32·WPF에 의존하지 않는 순수 코드(`Core/`)로 작성해 단위 테스트한다.
- **외부 의존성 최소화**: 런타임 NuGet 패키지는 `CommunityToolkit.Mvvm` 하나만 사용한다.
- **실측 우선**: §12의 위험 항목(`R-1`~`R-7`)은 Phase 0 스파이크로 먼저 실측해 이 문서를 확정·갱신한다.

---

## 2. 기술 스택

| 영역 | 선택 | 비고 |
| :--- | :--- | :--- |
| 언어 / 런타임 | C# 14 / **.NET 10 LTS** (`net10.0-windows`) | 지원 종료 2028-11 |
| UI | **WPF** + 내장 Fluent 테마 (`ThemeMode="System"`) | 실험적 API 경고 `WPF0001` 억제 |
| MVVM | `CommunityToolkit.Mvvm` | 소스 생성기로 보일러플레이트 제거 |
| 트레이 | `System.Windows.Forms.NotifyIcon` | `UseWindowsForms=true` |
| 전역 단축키 | Win32 `RegisterHotKey` / `UnregisterHotKey` (P/Invoke) | `MOD_NOREPEAT` 필수 |
| 직렬화 | `System.Text.Json` + **Source Generation** (`AppJsonSerializerContext`) | 콜드 스타트·메모리 최적화 + `[JsonExtensionData]` 호환 |
| 레지스트리 | `Microsoft.Win32.Registry` | HKCU만 사용 |
| 테스트 | xUnit (`WinHotKey.Tests`) | |
| DI | 사용 안 함 — `App.xaml.cs`에서 수동 구성 | 서비스 10개 내외 |

### 2.1 프로젝트 설정 (`src/WinHotKey/WinHotKey.csproj`)
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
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
    <Version>1.2.0</Version>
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
        REC["HotkeyRecorderBox<br/>(RecordingSession 3상태 FSM)"]
        PICK["ScreenPickerSession<br/>(모니터별 물리 좌표 오버레이)"]
        OSD["OsdFeedbackService<br/>(OsdOverlayWindow 650ms)"]
        MSG["HiddenMessageWindow<br/>(숨김 최상위 창 — WM_HOTKEY / WM_DEVICECHANGE)"]
        HK["GlobalHotkeyService<br/>(ApplyAll + SuspendReason 플래그)"]
        TRAY["TrayIconService (NotifyIcon)"]
    end

    subgraph Core ["순수 로직 Core/ (단위 테스트 대상, WPF·Win32 비의존)"]
        VAL["HotkeyValidator"]
        MAP["KeyCaptureMapper & KeyFormatter"]
        NORM["PathNormalizer & UrlNormalizer"]
        CLICK["ClickTargetSpec & ExplorerPathMatcher"]
        SER["ConfigSerializer + ConfigImportPlanner"]
        SUP["StartupDecision & WindowBoundsValidator"]
        DROP["DropClassifier & AppSearchMatcher"]
        FSM["RecordingSession & Localization/Strings"]
    end

    subgraph BG ["백그라운드 / 격리 스레드"]
        LAUNCH["LaunchCoordinator<br/>(6종 실행 전략 + 항목별 단일 비행 + 격리 STA 상한 8)"]
        PATH["PathHealthService<br/>(폴더·앱·URL·화면범위 상태 확인)"]
        APPS["InstalledAppsService<br/>(설치된 앱 캐싱)"]
        CFG["ConfigService<br/>(300ms 디바운스 + 단일 writer + AtomicFileWriter)"]
        SI["SingleInstanceService<br/>(Local\\Mutex + SID ACL NamedPipe 서버)"]
        LOG["LoggingService (비동기 큐 + 단일 소비 스레드)"]
    end

    MSG -->|"WM_HOTKEY(id)"| HK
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
    MW --> NORM
    MW --> DROP
    CFG --> SER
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
| **UI 스레드 (Main STA)** | WPF, `HiddenMessageWindow`, `RegisterHotKey`/`UnregisterHotKey`, 트레이, ViewModel | **파일 I/O, `Directory.Exists`, `Process.Start`, 블로킹 대기** |
| **격리 실행 STA 스레드** *(항목당 최대 1개, 동시 상한 8, Background)* | 워커 내부 디렉터리 검증 + `ShellExecute` | WPF UI 객체 직접 수정 (결과는 `Dispatcher.BeginInvoke`로 전달) |
| **경로 확인 스레드** *(정규화 경로당 최대 1개, Background)* | `Directory.Exists` (스레드 풀 고갈 방지) | UI 객체 직접 수정 |
| **설정 writer** *(단일 직렬 `Task`)* | `AtomicFileWriter` 파일 기록 | UI 객체 접근 (UI 스레드에서 만든 `byte[]` 스냅샷만 소비) |
| **Pipe 서버** *(async loop)* | 단일 인스턴스 IPC 수신 | UI 직접 호출 (`Dispatcher` 마샬링) |
| **로거** *(단일 소비 스레드)* | 로그 파일 기록 및 롤링 | 예외 전파 금지 |

> [!IMPORTANT]
> **Win32 스레드 친화성 규칙**: `RegisterHotKey`와 `UnregisterHotKey`는 반드시 `HiddenMessageWindow`를 생성한 **UI STA 스레드**에서 호출해야 합니다. `GlobalHotkeyService` 진입부에서 `Dispatcher.CheckAccess()` 검증을 강제합니다.

### 3.4 솔루션 구조 (v1.2 기준)
```text
hotkey/
├── WinHotKey.sln
├── README.txt / LICENSE.txt
├── installer/
│   └── WinHotKey.iss                       # F-15 Inno Setup 6 사용자 단위 설치 스크립트
├── scripts/
│   └── build-release.ps1                   # 테스트 + 포터블 ZIP + Setup.exe 일괄 빌드 스크립트
├── docs/
│   ├── PRD.md
│   ├── TRD.md
│   ├── perf-v1.0.md
│   └── assets/
├── src/WinHotKey/
│   ├── WinHotKey.csproj
│   ├── app.manifest
│   ├── App.xaml / App.xaml.cs              # 구성 루트, Lazy MainWindow, Exit/SessionEnding 정리
│   ├── Assets/                             # app.ico, tray.ico, tray-paused.ico
│   ├── Core/                               # 순수 로직 — WPF/Win32 참조 금지
│   │   ├── StatusEnums.cs                  # HotkeyStatus, PathStatus, LaunchMode, LaunchActionKind
│   │   ├── KeyCombination.cs
│   │   ├── KeyCaptureMapper.cs
│   │   ├── KeyFormatter.cs
│   │   ├── HotkeyValidator.cs
│   │   ├── PathNormalizer.cs
│   │   ├── UrlNormalizer.cs                # http/https 검증, .url 파싱
│   │   ├── ClickTargetSpec.cs              # F-16 click:// 스펙, 범위 판정, 가상 데스크톱 정규화
│   │   ├── ExplorerPathMatcher.cs          # F-11 탐색기 경로·활성 탭 매칭
│   │   ├── WindowBoundsValidator.cs        # F-12 멀티 모니터 창 위치 안전 복원
│   │   ├── AppSearchMatcher.cs             # F-14 앱 검색·한글 초성 매칭
│   │   ├── DropClassifier.cs               # 폴더 / .exe / .lnk / .url / 웹 URL 분류
│   │   ├── StartupDecision.cs
│   │   ├── RecordingSession.cs
│   │   ├── Localization/
│   │   │   └── Strings.cs                  # 한국어/English 실시간 리소스 전환
│   │   └── Config/
│   │       ├── AppConfig.cs                # schemaVersion=1, 4종 type, WindowBounds, Language
│   │       ├── ConfigSerializer.cs         # AppJsonSerializerContext + 마이그레이션 파이프라인
│   │       └── ConfigImportPlanner.cs      # JSON 내보내기/가져오기(병합·덮어쓰기) 보안 검증
│   ├── Native/
│   │   ├── NativeMethods.cs                # RegisterHotKey, 키보드, IShellLinkW 등 P/Invoke
│   │   ├── INativeHotkeyApi.cs             # 단위 테스트용 추상화
│   │   ├── HiddenMessageWindow.cs          # 숨김 최상위 메시지 창
│   │   ├── ExplorerInterop.cs              # F-11 IShellWindows / 포그라운드 창 Win32
│   │   ├── MonitorInterop.cs               # F-12 모니터 WorkArea DIP 조회
│   │   └── ScreenClickInterop.cs           # F-16 SendInput 클릭, 수식 키 해제, 가상 데스크톱/창 조회
│   ├── Services/
│   │   ├── GlobalHotkeyService.cs          # ApplyAll + SuspendReason(UserPause|Recording|Picking)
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
│   │   ├── ConfigService.cs
│   │   ├── AtomicFileWriter.cs
│   │   ├── SingleInstanceService.cs
│   │   ├── StartupService.cs
│   │   ├── TrayIconService.cs
│   │   └── LoggingService.cs
│   ├── ViewModels/
│   │   ├── MainViewModel.cs
│   │   └── HotkeyItemViewModel.cs
│   └── Views/
│       ├── MainWindow.xaml(.cs)
│       ├── EditItemDialog.xaml(.cs)        # 폴더·앱·URL 편집/URL 추가 창
│       ├── EditClickItemDialog.xaml(.cs)   # F-16 클릭 항목 편집 창
│       ├── OsdOverlayWindow.xaml(.cs)      # F-13 상단 OSD 배너
│       ├── ScreenPickerOverlayWindow.xaml(.cs) # F-16 모니터별 십자선 피커 오버레이
│       └── Controls/HotkeyRecorderBox.xaml(.cs)
└── tests/WinHotKey.Tests/                  # 13개 테스트 파일, 총 174개 테스트 케이스
```

### 3.5 시작 및 종료 순서
**시작 순서**:
1. 명령줄 파싱 (`--minimized`)
2. `SingleInstanceService` — `Local\Mutex` 획득 실패 시 §8.1 프로토콜 수행 후 종료
3. **Named Pipe 서버 조기 시작** (Mutex 획득 직후 리스닝 시작 — 빠른 중복 실행 경합 방지; UI 준비 전 도착한 `ACTIVATE`는 플래그로 보류 후 8단계에서 처리)
4. `LoggingService` 시작 (7일 지난 로그 비동기 정리)
5. `ConfigService` — 저장 모드 1회 결정(§7.1) → 로드·복구
6. `HiddenMessageWindow` 생성 → `GlobalHotkeyService.ApplyAll()`
7. `TrayIconService` 표시
8. `--minimized`가 아니거나 3단계에서 보류된 `ACTIVATE`가 있으면 **`MainWindow` 지연 생성 및 표시** (`--minimized` 시 `MainWindow` 인스턴스를 생성하지 않음)
9. 백그라운드 착수: `PathHealthService.CheckAll()`, `StartupService.Reconcile()`
10. 로그: `startup.complete elapsed_ms=...` (콜드 스타트 측정점, §10)

**종료 순서 (`Application.Exit` 및 `Application.SessionEnding` 공통)**:
1. `ConfigService.FlushSync(timeoutMs: 3000)` (`dirty` 상태면 동기 저장 시도)
2. `GlobalHotkeyService.Dispose()` (모든 `UnregisterHotKey` + `HiddenMessageWindow.Dispose()`)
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
- `RegisterHotKey` 등록은 세션 잠금·절전·RDP 재연결 후에도 유지되므로 기본 재등록 로직은 두지 않고 `T-07`로 검증한다. 문제가 실측되면 이미 숨김 최상위 창인 `HiddenMessageWindow`에서 `WM_WTSSESSION_CHANGE`/`WM_POWERBROADCAST`를 받아 `ApplyAll`을 재호출한다.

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
- 변환 로직은 `Core/KeyCaptureMapper.cs`(순수 함수: `(Key, ModifierKeys) → CaptureAction`)로 분리해 단위 테스트한다.

### 5.2 런타임 표시 문자열 (`KeyFormatter`)
저장하지 않고 `KeyCombination`에서 런타임에 생성한다.
- 수식 키 순서 고정: `Ctrl` → `Alt` → `Shift` (예: `Ctrl + Alt + 1`).
- **하이브리드 키 이름 매핑** (`GetKeyNameText`의 확장 키 bit-24 누락 및 OS 언어별 과장된 길이 문제 회피):
  1. **명시적 고정 테이블** (언어 무관·간결):
     - `0x30..0x39` → `"0".."9"`, `0x41..0x5A` → `"A".."Z"`, `0x70..0x7B` → `"F1".."F12"`, `0x60..0x69` → `"Num 0".."Num 9"`
     - `Space`, `Enter`, `Tab`, `Home`, `End`, `PgUp`, `PgDn`, `Ins`, `Del`, 방향키 `↑`/`↓`/`←`/`→`, `Num +`/`-`/`*`/`/`
  2. **OEM 기호 키 폴백**: `MapVirtualKeyExW(vk, 2 /* MAPVK_VK_TO_CHAR */, GetKeyboardLayout(0))`로 현재 키보드 배열의 문자를 추출(`char.ToUpperInvariant`).
  3. **최종 폴백**: `MapVirtualKeyExW(vk, 0 /* MAPVK_VK_TO_VSC */, hkl)` 후 확장 키 여부를 반영해 `lParam = (sc << 16) | (isExtended ? 0x01000000 : 0)`으로 `GetKeyNameTextW` 호출, 실패 시 `VK_0x{vk:X2}`.

### 5.3 녹화 상태 머신 (`RecordingSession` — 순수 로직)
```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Recording: 단축키 칸 클릭 [Suspend(Recording), 15s Timer Start]
    Recording --> Idle: Esc · 창 비활성화 · 15s 타임아웃 [취소, Resume(Recording)]
    Recording --> Idle: 같은 항목의 같은 키 [변화 없음, Resume(Recording)]
    Recording --> Recording: 차단 · 내부 중복 [안내 표시, 15s Timer Reset]
    Recording --> PendingConfirm: 경고 대상 조합 [15s Timer Pause, Deactivated 무시]
    Recording --> Committing: 유효 조합 또는 단독 Backspace/Delete(해제)
    PendingConfirm --> Committing: 사용자 '계속' 선택
    PendingConfirm --> Idle: 사용자 '취소' 선택 [기존 키 유지, Resume(Recording)]
    Committing --> Idle: ApplyAll + Resume(Recording) 완료
```
- **`Idle`로 돌아가는 모든 전이에서 `Resume(Recording)`을 호출**해 어떤 경로로 녹화가 끝나든(`Esc`, 타임아웃, 포커스 이탈, 확인 취소, 등록 완료) 전역 단축키 복구를 구조적으로 보장한다 (`UserPause` 상태는 §4.3 플래그로 보존).
- **창 비활성화(`Deactivated`)와 15초 타임아웃은 `Recording` 상태에서만 유효**하다. `PendingConfirm`에서 경고 확인 모달이 떠서 메인 창이 비활성화되는 것은 무시한다.
- **`Committing` (롤백 포함)**:
  1. 편집 중 항목의 키를 후보 키로 반영한 `desired`를 준비하고 `Resume(Recording)` + `ApplyAll(desired)` 수행 (`UserPause` 중이면 OS 등록 테스트용 일시 확인 없이 모델 반영, 또는 `UserPause` 중에도 `RegisterHotKey` 유효성만 검증할지 여부: **v1.0에서는 `UserPause` 중 편집 시 내부 유효성·중복만 검사하고 OS 점유 여부는 `재개` 시 확인**하여 단순화).
  2. 활성 상태에서 실패 목록에 편집 중 항목이 포함되면 → **이전 키로 되돌린 `desired`로 즉시 `ApplyAll` 재호출(Rollback)** + "Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다" 안내. (롤백조차 타 앱 선점으로 실패하면 해당 항목을 `HotkeyStatus.Conflict`로 표시.)
  3. 편집 대상 외 다른 항목만 실패했다면 해당 항목들만 `Conflict`로 표시.
  4. 성공 시 `ConfigService.RequestSave()` 호출.

### 5.4 `HotkeyValidator` (PRD F-05 1:1 매핑)
```csharp
public ValidationResult Validate(
    KeyCombination candidate,
    IEnumerable<HotkeyItemModel> items,
    Guid editingId);
// 결과: Ok | Unchanged | Blocked(reason) | Warning(reason) | Duplicate(otherItemId, otherItemName)
```
검사 순서:
1. 같은 항목의 현재 키와 동일 → `Unchanged`
2. 수식 키 없음 + (`F1`~`F12` 아님) → `Blocked`
3. 수식 키가 `Shift` 단독 + 문자·숫자·기호(`OEM_*`, `Space`, `Enter`) → `Blocked`
4. 차단 목록 일치 (`Ctrl+C/V/X/Z/Y/A/S/F/P/W/T`, `Alt+F4/Tab/Esc/Space`, `Ctrl+Esc`) → `Blocked`
5. 다른 항목(활성·비활성 무관)의 키와 일치 → `Duplicate`
6. `F1`~`F12` 단독, `Shift+F1~F12`, `Ctrl+Shift+T/N/Esc`, `Ctrl+Shift+0~9`, `Alt+0~9` → `Warning`
7. 그 외 → `Ok`

---

## 6. 폴더 실행과 경로 상태 (F-04, PRD §4.2)

### 6.1 `LaunchCoordinator` & `ShellExecuteLaunchStrategy`
UI 스레드에서 호출 시 **즉시 반환(≤ 2ms)**하며, 항목별 단일 비행 가드(`_inFlight`)와 격리된 STA 백그라운드 스레드(동시 상한 `SemaphoreSlim(8, 8)`)로 실행한다.

```csharp
// UI 스레드에서 호출 — 즉시 반환
public void Launch(HotkeyItemModel item)
{
    if (!_inFlight.TryAdd(item.Id, 0)) return;              // 항목별 single-flight
    if (!_concurrencyLimit.Wait(0))                         // 동시 상한 8 (극단적 오프라인 연타 방어)
    {
        _inFlight.TryRemove(item.Id, out _);
        return;
    }

    var expandedPath = Environment.ExpandEnvironmentVariables(item.TargetPath);
    var strategy = ResolveStrategy(item);                   // v1.0: ShellExecuteLaunchStrategy

    var thread = new Thread(() =>
    {
        using var slowTimer = new Timer(_ =>
            _dispatcher.BeginInvoke(() => _onSlowLaunch(item.Id)),
            null, 1500, Timeout.Infinite);
        try
        {
            var result = strategy.Launch(expandedPath);
            slowTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (!result.Success)
                _dispatcher.BeginInvoke(() => _onLaunchFailed(item, result));
        }
        finally
        {
            _inFlight.TryRemove(item.Id, out _);
            _concurrencyLimit.Release();
        }
    }) { IsBackground = true, Name = $"Launch-{item.Id:N}" };

    thread.SetApartmentState(ApartmentState.STA);           // ShellExecute COM 안전성 보장
    thread.Start();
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
5. 트레이 `빠른 열기`도 동일한 `LaunchCoordinator.Launch`를 사용한다.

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
| (조건부) 주기 확인 | Phase 0 `Q-3` 실측 결과 Drive 연결 알림이 오지 않으면, `Offline` 항목만 60초 간격 재확인 |

### 6.3 `PathNormalizer` & `DropClassifier`
- **`PathNormalizer`**:
  - `Normalize(p) = TrimTrailingSeparators(Path.GetFullPath(Environment.ExpandEnvironmentVariables(p.Trim())))`
  - 드라이브 루트(`C:\`)는 끝 구분자 유지, 비교는 `StringComparer.OrdinalIgnoreCase`.
  - `config.json`에는 사용자가 입력한 원문(환경 변수 포함)을 저장하고 비교·실행 시에만 정규화·확장.
- **`DropClassifier`**:
  - 입력: `DataFormats.FileDrop` 문자열 배열.
  - 디렉터리 → `Folder` / `.lnk` → 순수 Win32 COM `IShellLinkW` + `IPersistFile`(외부 Interop 어셈블리 없음)로 대상 경로 해석 후 디렉터리면 `Folder`, 아니면 `Unsupported` / 그 외 → `Unsupported`.
  - `.lnk` 대상 경로 존재 확인은 짧은 타임아웃(500ms)을 적용해 오프라인 대상 링크 드롭 시 UI 멈춤 방지.

---

## 7. 설정 저장 (F-06)

### 7.1 저장 모드 결정 (시작 시 1회 확정)
```text
exeDir = AppContext.BaseDirectory
if exists(exeDir\portable.flag) or exists(exeDir\config.json):
    mode = Portable,  path = exeDir\config.json
else:
    mode = Standard,  path = %APPDATA%\WinHotKey\config.json

쓰기 가능 여부 확인: configDir에 ".write-test-<guid>" 생성·삭제 시도
  실패 → ReadOnly = true (단축키 정상 동작, 모든 편집 UI 비활성화, 상단 배너 표시 — 타 위치 임의 폴백 금지)
```
- **동기화 폴더 감지 (안내 목적 휴리스틱)**: 실행 경로가 `%OneDrive%`, `%OneDriveConsumer%`, `%OneDriveCommercial%` 하위이거나, 경로에 `\내 드라이브\`, `\My Drive\`, `\공유 드라이브\`, `\Shared drives\` 포함, 또는 드라이브 볼륨 레이블이 `Google Drive`인 경우 안내 표시.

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
1. `config.json` 없음 → 기본 `AppConfig` (첫 실행).
2. `config.json` 파싱 성공 → `schemaVersion > CurrentVersion`이면 **ReadOnly 모드**; 낮으면 `IConfigMigration` 순차 실행 후 사용.
3. 파싱 실패 → `config.json.bak` 로드 시도 → 성공 시 `bak`을 `config.json`으로 복사하고 알림.
4. 둘 다 실패 → `config.json`을 `config.json.corrupt.yyyyMMddHHmmss`로 이름 변경해 보존, 기본 설정으로 시작 및 알림.

### 7.4 스키마 (`schemaVersion: 1`, v1.2 호환) 및 직렬화 규칙
```json
{
  "schemaVersion": 1,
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
      "hotkey": { "modifiers": ["Control", "Alt"], "virtualKey": 51 },
      "enabled": true
    }
  ]
}
```
- **지원 `type` 값**: `"folder"`, `"app"`(로컬 `.exe`/`.lnk` 또는 `shell:AppsFolder\<AUMID>`), `"url"`(`http://`·`https://`), `"click"`(`click://<mode>/<x>,<y>?button=<btn>&restore=<0|1>`). 기존 `schemaVersion: 1`을 유지해 구버전 앱에서도 전방 호환성을 깨지 않는다.
- **JSON 내보내기/가져오기 (`ConfigImportPlanner`)**:
  - 모드: `Merge`(기존 유지 + 중복 대상 건너뛰기) / `Replace`(목록·환경 설정 덮어쓰기).
  - 기기 종속 값(`startAtLogin`, `hasShownTrayHint`, `windowBounds`)은 항상 현재 PC 값을 유지.
  - 보안·무결성 필터: 비정상 `url`(비 `http`/`https`)·비정상 `click` 스펙은 `RejectedUnsafeCount`로 거부, 차단 단축키(`Ctrl+C` 등)나 중복 단축키는 안전하게 해제(`ClearedHotkeyCount`)한 뒤 항목만 가져온다.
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
  - 마이그레이션은 `IConfigMigration { int From { get; } JsonNode Migrate(JsonNode root); }`로 `JsonNode` 단계에서 순차 적용 후 역직렬화.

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

### 8.2 자동 실행 (`StartupService` + `StartupDecision`)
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
- **`StartupApproved` (읽기 전용)**: `HKCU\...\Explorer\StartupApproved\Run`의 `WinHotKey` `REG_BINARY` 첫 바이트가 홀수(`(bytes[0] & 0x01) != 0`)면 작업 관리자에서 비활성화된 상태 → `"작업 관리자 > 시작 앱에서 꺼져 있습니다"` 안내.

### 8.3 트레이 (`TrayIconService`)
- `NotifyIcon` + 기본 `ContextMenuStrip` (PRD §5.1에 따라 v1.0은 표준 Windows 메뉴 스타일 사용).
- 아이콘: `tray.ico`, `tray-paused.ico` (16/20/24/32px 멀티 해상도 포함).
- 좌클릭: `MouseClick`에서 `MouseButtons.Left`만 처리 → `ShowMainWindow()`.
- 우클릭 메뉴: `Opening` 이벤트에서 매번 동적 재구성(`빠른 열기` 최대 10개 최신화, 10개 초과 시 `더 보기...`).
- 알림: `ShowBalloonTip` (Windows 11 알림 센터 토스트).
- `explorer.exe` 재시작 복원: `NotifyIcon` 내부 최상위 `NativeWindow`가 `TaskbarCreated`를 자동 처리(`T-16`으로 검증).
- 종료 시(`Exit` / `SessionEnding`): `Visible = false` → `Dispose()`로 유령 아이콘 방지.

### 8.4 메인 창 (`MainWindow` — Lazy Init)
- `App.xaml`: `ThemeMode="System"`, `ShutdownMode="OnExplicitShutdown"`.
- `--minimized` 기동 시에는 `MainWindow`를 생성하지 않고 트레이 클릭 또는 IPC `ACTIVATE` 최초 수신 시점에 **지연 생성**한다(대기 메모리 ≤ 70MB 달성).
- `Closing`: 트레이 `종료` 플래그가 아니면 `e.Cancel = true; Hide();`. 최초 숨김이면 트레이 알림 + `hasShownTrayHint = true` 저장. 창 닫기/숨김 시 현재 위치·크기를 `WindowBoundsDto`로 저장한다.
- `WindowStartupLocation`: 저장된 `windowBounds`가 `WindowBoundsValidator.ValidateOrFallback`을 통과하면 `Manual`로 복원, 모니터 분리 등으로 화면 밖이면 `CenterScreen`으로 안전 복귀. 기본 740×490, 최소 640×420.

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
1. **수식 키 간섭 방지 (`WaitOrReleaseModifiers(300)`)**: `GetAsyncKeyState`로 좌/우 `Ctrl`, `Alt`, `Shift` 눌림을 10ms 간격으로 최대 300ms 대기하고, 300ms 후에도 눌려 있는 수식 키에는 `SendInput(INPUT_KEYBOARD, KEYEVENTF_KEYUP)`을 주입해 대상 앱의 `Ctrl+Click` 오동작을 차단한다.
2. **정확한 물리 픽셀 클릭 (`PerformClick`)**:
   - `restoreCursor == true`이면 `GetCursorPos`로 현재 커서 좌표를 저장한다.
   - 혼합 DPI 환경의 커서 이동 정밀도를 위해 `SetCursorPos(absX, absY)`를 선행 호출한 뒤, 정규화 좌표로 `SendInput`(`MOVE` + `DOWN` + `UP`, `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`)을 전송한다.
   - `DoubleLeft`는 35ms 간격으로 2회 클릭 입력을 전송한다.
   - 커서 복귀가 켜져 있으면 대상 창이 `WM_*BUTTONUP`을 처리하도록 25ms 대기 후 `SetCursorPos(savedX, savedY)`로 원위치시킨다.
3. **UI/트레이 통합**: 하단 액션 바 `[ + | - | ⌖ ]` 전용 버튼, `EditClickItemDialog`(좌표 기준·버튼·커서 복귀·위치 다시 찍기·UIPI 안내), 이름 더블클릭 시 즉시 실행 대신 편집 창 오픈, 트레이 `빠른 열기`에서 `click` 항목 제외.

---

## 9. 로깅과 패키징

### 9.1 로깅 (`LoggingService`)
- 의존성 없는 자체 비동기 파일 로거 (유계 큐 + 단일 소비 스레드).
- 위치: `%LOCALAPPDATA%\WinHotKey\logs\winhotkey-yyyyMMdd.log` (동기화 폴더 오염 방지를 위해 포터블 모드에서도 기본 위치 고정; 디버그 필요 시 실행 폴더에 `portable-logs.flag`가 있으면 `.\logs\`).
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
  - **핵심 실측 근거**: `EnableCompressionInSingleFile=true`는 번들을 프라이빗 힙에 압축 해제해 대기 메모리(Private Working Set)가 `111.23 MB`로 치솟는 반면, **`EnableCompressionInSingleFile=false`**는 디스크 파일 백업 매핑을 사용해 **대기 메모리 `23.09 MB`**(목표 ≤ 70 MB의 1/3)를 달성하면서도 ZIP 크기(`66.99 MB`)·폴더 크기(`166.89 MB`)·파일 수(9개)·`%TEMP%` 무추출을 모두 만족한다.
- 트리밍(`PublishTrimmed`)은 WPF 미지원이므로 사용하지 않는다.
- ZIP 구조: `WinHotKey-1.2.0-win-x64.zip` → `WinHotKey/` (`WinHotKey.exe`, WPF 네이티브 DLL 5개, 빈 `portable.flag`, `README.txt`, `LICENSE.txt`).

### 9.3 설치형 배포 (`F-15`, Inno Setup 6)
- 스크립트: `installer/WinHotKey.iss`, 일괄 빌드: `scripts/build-release.ps1` (포터블 ZIP + 설치 파일 동시 생성).
- 산출물: `dist/WinHotKey-1.2.0-Setup.exe` (LZMA2/max 압축, 약 50.6 MB).
- 설계 원칙:
  - **사용자 단위 무권한 설치**: `PrivilegesRequired=lowest`, 기본 경로 `{autopf}\WinHotKey` (`%LOCALAPPDATA%\Programs\WinHotKey`), `x64compatible`.
  - **표준 모드 전환**: `portable.flag`를 제외하고 배포해 설치본이 `%APPDATA%\WinHotKey\config.json`에 설정을 저장하도록 보장.
  - **안전한 업그레이드/제거**: 트레이 상주 특성상 `WM_CLOSE`로 종료되지 않으므로 `PrepareToInstall`·`InitializeUninstall`에서 실행 중인 `WinHotKey.exe`를 선종료.
  - **자동 실행 등록 정리**: `CurUninstallStepChanged(usPostUninstall)`에서 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WinHotKey`를 항상 삭제하고, 대화형 제거 시 사용자 데이터(`%APPDATA%\WinHotKey`, `%LOCALAPPDATA%\WinHotKey`) 삭제 여부를 선택(기본 유지).
  - **다국어 마법사**: 한국어(`Korean.isl`) / 영어(`Default.isl`) 지원.

---

## 10. 성능 측정 방법

| 지표 (PRD §6) | 방법 | 표본 |
| :--- | :--- | :--- |
| 앱 내부 반응 ≤ 50ms | `WM_HOTKEY` 수신 → `Thread.Start()` 직전까지 `Stopwatch`, `hotkey.dispatch_ms` 로그 | 50회, p95 |
| 체감 오픈 p95 ≤ 1s | 진단 빌드: `WM_HOTKEY` 시각 → `SetWinEventHook(EVENT_OBJECT_SHOW)`로 새 `CabinetWClass` 창 표시 시각 | 로컬 SSD 폴더 30회 |
| 대기 메모리 ≤ 70MB | 창 숨김 10분 후(및 `--minimized` 기동 후) `\Process(WinHotKey)\Working Set - Private` | 3회 평균 |
| 유휴 CPU ≤ 0.5% | `typeperf "\Process(WinHotKey)\% Processor Time" -si 1 -sc 600` 평균 ÷ 논리 코어 수 | 10분 |
| 시작 ≤ 1.5s | `Process.StartTime` → `startup.complete` 로그 시각 (Release, 로컬 폴더, 콜드 1회 + 웜 9회) | 10회 |
| 배포 크기 | ZIP 파일 크기, 압축 해제 폴더 크기 (Phase 0 실측 후 PRD `Q-2` 확정) | 1회 |

측정 결과는 `docs/perf-v1.0.md`에 기록한다.

---

## 11. 테스트 계획

### 11.1 단위 테스트 (`tests/WinHotKey.Tests`, xUnit — 13개 파일, 총 174개 케이스)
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
| T-11 | 일시 중지 상태에서 트레이 `빠른 열기` | 최대 10개 표시, 폴더 열림 |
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

> PRD의 v1.0 DoD는 T-01~T-20을 필수로 지정하며, v1.2 DoD는 T-23~T-26을 실기 검증 항목으로 지정한다. T-21, T-22는 Phase 3 추가 검증 항목이다.

---

## 12. 위험과 Phase 0 스파이크

| # | 위험 | 확인 방법 | 실패 시 대안 |
| :--- | :--- | :--- | :--- |
| R-1 | 배포 크기·시작 시간 트레이드오프 | `PublishSingleFile`(추출 없음) vs `false` × `ReadyToRun` 유무별 publish 실측 | 최적 조합 확정 및 PRD 목표치 갱신 (`Q-2`) |
| R-2 | Google Drive 경로에서 `File.Replace` 미지원·실패 | 테스트 앱으로 Drive 폴더에서 1,000회 저장 반복 | §7.2 대체 경로(`Copy`→`Move`)만 사용 |
| R-3 | 관리자 권한 창 포그라운드에서 단축키 미동작 | T-06 실측 | v1.1 관리자 실행 옵션 검토 (`Q-1`) |
| R-4 | Drive 가상 드라이브 연결 시 `WM_DEVICECHANGE` 미발생 | 로그인 직후 Drive 연결 시점 로그 확인 | `Offline` 항목 60초 주기 확인 (`Q-3`) |
| R-5 | `ThemeMode` Fluent 테마의 고대비·컨트롤 렌더링 결함 | T-17 사전 확인 | 고대비일 때 `ThemeMode="None"`으로 전환 |
| R-6 | 한국어 IME에서 `ImeProcessedKey` 동작 차이 (신·구버전 IME) | T-01을 두 IME 설정에서 확인 | `HwndSource` 훅에서 `WM_KEYDOWN`/`WM_SYSKEYDOWN` 직접 처리 |
| R-7 | 미서명 exe 백신 오탐 | VirusTotal 사전 확인 | README 안내, v1.1 서명 앞당기기 |

---

## 변경 이력
| Rev | 날짜 | 주요 변경 |
| :--- | :--- | :--- |
| 1.0 | 2026-12-14 | 초안 작성 (PRD Rev 1.5 기반) |
| 1.1 | 2026-12-14 | **양쪽 TRD 검토·통합**: ① `HWND_MESSAGE`가 `WM_DEVICECHANGE` 브로드캐스트를 받지 못하는 결함을 **숨김 최상위 창(`HiddenMessageWindow`)**으로 수정 ② `GlobalHotkeyService`에 **`SuspendReason` 플래그(`UserPause \| Recording`)** 도입 ③ `ShellExecuteLaunchStrategy`에 **격리 STA 워커 내부 디렉터리 검증 + 끝 `\` 보장 + 1.5s 지연 타이머 + 동시 상한(8)** 추가(오실행·OS 에러 팝업 차단) ④ `KeyFormatter`를 고정 테이블 + `MapVirtualKeyExW` + 확장 키 bit-24 폴백 하이브리드로 보강 ⑤ **Named Pipe 조기 시작 + 클라이언트 5회 재시도**로 중복 실행 경합 제거 ⑥ `--minimized` **`MainWindow` 지연 생성** 및 `SessionEnding` 종료 훅 명시 ⑦ `System.Text.Json` **Source Generation + 한글 비이스케이프 + `[JsonExtensionData]`** 결합 ⑧ Phase 0 스파이크에 `PublishSingleFile=true(IncludeNativeLibrariesForSelfExtract=false)` 후보 추가 |
| **1.2** | 2026-12-14 | **v1.1~v1.2 구현 현행화**: ① 6종 실행 전략(`FocusOrOpenFolderStrategy`, `AppLaunchStrategy`, `FocusOrToggleAppStrategy`, `UrlLaunchStrategy`, `ScreenClickLaunchStrategy`) 및 `LaunchActionKind`/OSD 연동 반영 ② v1.2 솔루션 트리·`WinHotKey.csproj`(`1.2.0`)·`schemaVersion: 1` 확장 스키마(`language`, `windowBounds`, 4종 `type`, `ConfigImportPlanner`) 갱신 ③ `SuspendReason.Picking` 및 `PathHealthService`의 4종 상태 확인 + `DisplaySettingsChanged` 반영 ④ §8.5(v1.1 고도화 명세) 및 §8.6(v1.2 화면 클릭 엔진·모니터별 물리 좌표 피커·수식 키 간섭 방지) 신설 ⑤ 단위 테스트 현황(13개 파일, 174개 케이스) 및 v1.2 수동 테스트(`T-23`~`T-26`) 추가 ⑥ §9.3 `F-15` 사용자 단위 설치형 배포(`installer/WinHotKey.iss`, `scripts/build-release.ps1`) 반영 |
