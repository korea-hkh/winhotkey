using System.ComponentModel;
using System.Globalization;

namespace WinHotKey.Core.Localization;

public enum AppLanguage
{
    Korean,
    English,
}

public sealed class Strings : INotifyPropertyChanged
{
    public const string CodeKorean = "ko";
    public const string CodeEnglish = "en";

    public static Strings Instance { get; } = new();

    private volatile AppLanguage _currentLanguage = AppLanguage.Korean;

    public AppLanguage CurrentLanguage => _currentLanguage;
    public string CurrentLanguageCode => ToCode(_currentLanguage);
    public bool IsKorean => _currentLanguage == AppLanguage.Korean;
    public bool IsEnglish => _currentLanguage == AppLanguage.English;

    public event Action<AppLanguage>? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Get(key);

    public static AppLanguage ParseLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return AppLanguage.Korean;

        var trimmed = code.Trim();
        if (trimmed.Equals(CodeEnglish, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("en-", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("english", StringComparison.OrdinalIgnoreCase))
        {
            return AppLanguage.English;
        }

        return AppLanguage.Korean;
    }

    public static string ToCode(AppLanguage language) =>
        language == AppLanguage.English ? CodeEnglish : CodeKorean;

    public static string NormalizeLanguageCode(string? code) =>
        ToCode(ParseLanguageCode(code));

    public void SetLanguage(AppLanguage language)
    {
        if (_currentLanguage == language)
            return;

        _currentLanguage = language;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageCode)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsKorean)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
        LanguageChanged?.Invoke(language);
    }

    public void SetLanguageCode(string? code) => SetLanguage(ParseLanguageCode(code));

    public static string Get(string key) => Get(key, Instance._currentLanguage);

    public static string Get(string key, AppLanguage language)
    {
        if (language == AppLanguage.English && English.TryGetValue(key, out var en))
            return en;

        if (Korean.TryGetValue(key, out var ko))
            return ko;

        return key;
    }

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);

    public static string FormatFor(AppLanguage language, string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key, language), args);

    public static IReadOnlyCollection<string> AllKeys => Korean.Keys;

    internal static IReadOnlyDictionary<string, string> KoreanTable => Korean;
    internal static IReadOnlyDictionary<string, string> EnglishTable => English;

    private static readonly Dictionary<string, string> Korean = new(StringComparer.Ordinal)
    {
        // Sidebar & global options
        ["Storage.Portable"] = "포터블 모드",
        ["Storage.Standard"] = "표준 모드",
        ["Storage.Store"] = "스토어 모드",
        ["Option.ShowBanner"] = "상단 배너 활성화",
        ["Option.ShowBanner.Tooltip"] = "단축키 실행 시 화면 상단 중앙에 대상 이름과 동작 배너를 짧게 표시합니다.",
        ["Option.StartAtLogin"] = "로그인 시 자동 실행",
        ["Option.StartAtLogin.Auto"] = "Windows 로그인 시 자동 실행",
        ["Startup.DisabledByTaskManager"] = "작업 관리자 > 시작 앱에서 꺼져 있습니다.",
        ["Startup.DisabledByUserInSettings"] = "Windows 설정에서 시작 앱이 꺼져 있습니다.",
        ["Startup.DisabledByPolicy"] = "조직 정책으로 자동 실행이 비활성화되어 있습니다.",
        ["Startup.EnabledByPolicy"] = "조직 정책으로 자동 실행이 항상 켜져 있습니다.",
        ["CloudSync.Title"] = "동기화 폴더 실행 안내",
        ["CloudSync.Body"] = "로컬 폴더(예: C:\\Tools\\WinHotKey)에 두면 자동 실행과 저장이 더 안정적입니다.",
        ["Common.Close"] = "닫기",
        ["Common.Cancel"] = "취소",
        ["Common.Save"] = "저장",
        ["Common.Edit"] = "편집...",
        ["Common.Retry"] = "재시도",
        ["Common.Browse"] = "찾아보기...",

        // Top global banners
        ["Banner.Paused"] = "단축키가 일시 중지되었습니다.",
        ["Banner.Resume"] = "재개",
        ["Banner.Recording"] = "단축키 입력 중 — 키 조합 또는 Ctrl/Alt/Shift + 마우스 측면·휠 클릭 (Esc 취소, Backspace 해제)",
        ["Banner.ReadOnlyPrefix"] = "설정을 저장할 수 없습니다: ",
        ["Banner.StartupMismatchPrefix"] = "자동 실행이 다른 위치에 등록되어 있습니다: ",
        ["Banner.StartupMismatchButton"] = "현재 위치로 변경",

        // List & items
        ["List.AutomationName"] = "등록된 단축키 목록",
        ["Item.Enable.Auto"] = "항목 활성화",
        ["Item.Edit.Auto"] = "항목 편집",
        ["Item.Retry.Auto"] = "단축키 등록 재시도",
        ["List.EmptyHint"] = "폴더·프로그램(.exe)·웹사이트 주소를 끌어다 놓거나 '+' 버튼으로 추가하세요",
        ["Footer.RecommendedHint"] = "권장: Ctrl+Alt+키 / Ctrl+마우스 뒤로·앞으로·휠 클릭 · 드롭 또는 '+' / '⌖'로 추가하세요.",
        ["Footer.Add.Tooltip"] = "폴더·응용프로그램·웹사이트 추가",
        ["Footer.Remove.Tooltip"] = "선택 항목 삭제 (Ctrl/Shift 다중 선택 · Delete)",
        ["Footer.AddClick.Label"] = "좌표클릭",
        ["Footer.AddClick.Tooltip"] = "화면 클릭 위치 추가",
        ["Footer.Settings.Tooltip"] = "설정 (언어 · 내보내기 / 가져오기 · 초기화)",
        ["Footer.Settings.Auto"] = "설정 메뉴",

        // Add popup
        ["AddPopup.BrowseFolder"] = "폴더 찾아보기...",
        ["AddPopup.BrowseFolder.Auto"] = "폴더 찾아보기",
        ["AddPopup.BrowseApp"] = "프로그램(.exe)...",
        ["AddPopup.BrowseApp.Tooltip"] = "목록에 없는 포터블 프로그램(.exe/.lnk) 직접 선택",
        ["AddPopup.BrowseApp.Auto"] = "프로그램 파일 직접 찾아보기",
        ["AddPopup.AddUrl"] = "웹사이트 (URL) 추가...",
        ["AddPopup.AddUrl.Tooltip"] = "웹사이트(http/https URL) 바로가기 추가",
        ["AddPopup.AddUrl.Auto"] = "웹사이트 URL 추가",
        ["AddPopup.InstalledApps"] = "설치된 응용프로그램",
        ["AddPopup.Refresh.Tooltip"] = "설치된 앱 목록 새로고침",
        ["AddPopup.SearchPlaceholder"] = "앱 이름 또는 초성 검색 (예: 계산기, ㄱㅅㄱ)",
        ["AddPopup.Search.Auto"] = "설치된 응용프로그램 검색",
        ["AddPopup.List.Auto"] = "설치된 응용프로그램 목록",
        ["AddPopup.Loading"] = "설치된 앱을 불러오는 중...",
        ["AddPopup.Searching"] = "설치된 앱을 검색하는 중...",
        ["AddPopup.NoResults"] = "검색 결과가 없습니다.",
        ["AddPopup.StatusLoading"] = "불러오는 중...",
        ["AddPopup.StatusNone"] = "감지된 앱이 없습니다.",
        ["AddPopup.StatusTotal"] = "총 {0}개",
        ["AddPopup.StatusFiltered"] = "검색 결과 {0}개 / {1}개",

        // Settings popup
        ["SettingsPopup.Title"] = "설정",
        ["SettingsPopup.LanguageLabel"] = "언어 / Language",
        ["SettingsPopup.Language.Ko"] = "한국어",
        ["SettingsPopup.Language.En"] = "English",
        ["SettingsPopup.BackupLabel"] = "설정 관리",
        ["SettingsPopup.Export"] = "설정 내보내기 (JSON)...",
        ["SettingsPopup.Export.Auto"] = "설정 내보내기",
        ["SettingsPopup.Import"] = "설정 가져오기 (JSON)...",
        ["SettingsPopup.Import.Auto"] = "설정 가져오기",
        ["SettingsPopup.Reset"] = "설정 초기화...",
        ["SettingsPopup.Reset.Auto"] = "모든 설정 초기화",

        // Key display names (v1.3 mouse side/middle buttons)
        ["Key.MouseMiddle"] = "마우스 휠 클릭",
        ["Key.MouseBack"] = "마우스 뒤로",
        ["Key.MouseForward"] = "마우스 앞으로",

        // Recorder
        ["Recorder.Popover"] = "키 또는 수식 키+마우스 측면·휠 클릭 입력 (Esc 취소)",
        ["Recorder.OutsideMouseWarning"] = "마우스 버튼은 WinHotKey 창 내부에서 입력해 주세요",
        ["Recorder.PressKeys"] = "키 입력 중...",
        ["Recorder.NoHotkey"] = "단축키 없음",
        ["Recorder.Tooltip.Unsupported"] = "지원하지 않는 형식입니다.",
        ["Recorder.Tooltip.Conflict"] = "Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다. 재시도하거나 다른 키를 지정해 주세요.",
        ["Recorder.Tooltip.MouseConflict"] = "마우스 단축키 감지를 시작하지 못했습니다. 재시도하거나 보안 프로그램·권한 상태를 확인해 주세요.",
        ["Recorder.Tooltip.NoHotkey"] = "클릭하여 키보드 또는 수식 키+마우스 측면·휠 클릭 단축키를 지정하세요.",
        ["Recorder.Tooltip.Assigned"] = "클릭하여 단축키를 변경하거나 Backspace/Delete로 해제하세요.",

        // Item tooltips & warnings
        ["Item.Tooltip.Url"] = "{0}\n(더블클릭하여 주소 수정)",
        ["Item.Tooltip.Click"] = "{0}\n(더블클릭하여 위치·옵션 수정)",
        ["Item.Tooltip.Launch"] = "{0}\n(더블클릭하여 바로 실행)",
        ["Item.Warning.Unsupported"] = "지원하지 않는 항목 형식입니다 ({0})",
        ["Item.Warning.MissingUrl"] = "올바르지 않은 URL 주소",
        ["Item.Warning.MissingClick"] = "화면 범위 밖",
        ["Item.Warning.MissingApp"] = "응용프로그램을 찾을 수 없음",
        ["Item.Warning.MissingFolder"] = "폴더를 찾을 수 없음",
        ["Item.Warning.Offline"] = "드라이브 연결 대기 중",
        ["Item.AutomationFormat"] = "{0}, 단축키 {1}",

        // Status summary
        ["Summary.Paused"] = "일시 중지됨",
        ["Summary.Active"] = "{0}개 활성 중",
        ["Summary.ActiveConflict"] = "{0}개 활성 중 · {1}개 충돌",

        // EditItemDialog
        ["EditDialog.Title.Item"] = "항목 편집",
        ["EditDialog.Title.App"] = "응용프로그램 편집",
        ["EditDialog.Title.AddUrl"] = "웹사이트(URL) 추가",
        ["EditDialog.Title.EditUrl"] = "웹사이트(URL) 편집",
        ["EditDialog.Label.Name"] = "표시 이름",
        ["EditDialog.Label.FolderPath"] = "폴더 경로 (환경 변수 사용 가능, 예: %USERPROFILE%\\Downloads)",
        ["EditDialog.Label.AppPath"] = "응용프로그램 경로 또는 앱 식별자 (shell:AppsFolder\\...)",
        ["EditDialog.Label.UrlPath"] = "웹사이트 주소 (예: https://naver.com 또는 github.com)",
        ["EditDialog.BrowseApp.Title"] = "실행할 응용프로그램 선택",
        ["EditDialog.BrowseApp.Filter"] = "실행 파일 (*.exe;*.lnk)|*.exe;*.lnk|모든 파일 (*.*)|*.*",
        ["EditDialog.BrowseFolder.Title"] = "단축키로 열 폴더 선택",
        ["EditDialog.Error.InvalidUrl"] = "올바른 웹사이트 주소를 입력해 주세요.",
        ["EditDialog.Error.DuplicateUrl"] = "이미 등록된 웹사이트입니다 ('{0}').",
        ["EditDialog.Error.EmptyAppPath"] = "응용프로그램 경로를 입력해 주세요.",
        ["EditDialog.Error.EmptyFolderPath"] = "폴더 경로를 입력해 주세요.",
        ["EditDialog.Error.DuplicateTarget"] = "이미 등록된 대상입니다 ('{0}').",

        // MainWindow file dialogs & MessageBoxes
        ["Dialog.AddFolder.Title"] = "단축키로 등록할 폴더 선택",
        ["Dialog.AddApp.Title"] = "단축키로 등록할 프로그램(.exe / .lnk) 선택",
        ["Dialog.AddApp.Filter"] = "응용프로그램 (*.exe;*.lnk)|*.exe;*.lnk|모든 파일 (*.*)|*.*",
        ["Dialog.Export.Title"] = "WinHotKey 설정 내보내기 (JSON 백업)",
        ["Dialog.Import.Title"] = "WinHotKey 설정 가져오기 (JSON 복원)",
        ["Dialog.JsonFilter"] = "WinHotKey 설정 파일 (*.json)|*.json|모든 파일 (*.*)|*.*",
        ["Dialog.ImportMode.Title"] = "설정 가져오기 방식 선택",
        ["Dialog.ImportMode.Message"] = "이미 등록된 항목이 있습니다. 어떻게 가져올까요?\n\n• 예(Y): 기존 목록을 유지하고 새 항목만 추가 (병합)\n• 아니오(N): 기존 목록을 지우고 백업 내용으로 덮어쓰기\n• 취소: 가져오기 취소",
        ["Dialog.Warning.Title"] = "단축키 충돌 경고",
        ["Dialog.BatchDelete.Title"] = "항목 삭제 확인",
        ["Dialog.BatchDelete.Header"] = "선택한 {0}개 항목을 삭제할까요?",
        ["Dialog.BatchDelete.More"] = "외 {0}개",
        ["Dialog.BatchDelete.Untitled"] = "(이름 없음)",
        ["Dialog.ResetSettings.Title"] = "설정 초기화",
        ["Dialog.ResetSettings.Message"] = "등록된 모든 단축키와 옵션이 초기 상태로 삭제되며 되돌릴 수 없습니다. 계속할까요?\n(필요하다면 먼저 '설정 내보내기'로 백업해 주세요.)",
        ["Dialog.StartupSettings.Title"] = "시작 앱 설정 필요",
        ["Dialog.StartupSettings.Message"] = "Windows 설정에서 WinHotKey 시작 앱이 꺼져 있어 앱에서 직접 켤 수 없습니다.\n지금 '시작 프로그램 > 시작 앱' 설정 창을 열까요?",

        // Tray menu & balloons
        ["Tray.Tooltip.Normal"] = "WinHotKey",
        ["Tray.Tooltip.Paused"] = "WinHotKey (일시 중지됨)",
        ["Tray.Menu.OpenSettings"] = "설정 열기",
        ["Tray.Menu.Pause"] = "단축키 일시 중지",
        ["Tray.Menu.Resume"] = "단축키 재개",
        ["Tray.Menu.Exit"] = "종료",
        ["Tray.Balloon.FirstHide"] = "시스템 트레이에서 계속 실행 중입니다. 종료하려면 트레이 아이콘을 우클릭하세요.",
        ["Tray.Balloon.ResumeConflicts"] = "{0}개 단축키가 다른 앱과 충돌하여 등록되지 않았습니다. 설정에서 확인하세요.",
        ["Tray.Balloon.LaunchFailed.UrlTitle"] = "웹사이트 열기 실패",
        ["Tray.Balloon.LaunchFailed.ClickTitle"] = "화면 클릭 실패",
        ["Tray.Balloon.LaunchFailed.AppTitle"] = "응용프로그램 실행 실패",
        ["Tray.Balloon.LaunchFailed.FolderTitle"] = "폴더 열기 실패",
        ["Tray.Balloon.LaunchFailed.UrlBody"] = "'{0}' 웹사이트를 실행하지 못했습니다. ({1})",
        ["Tray.Balloon.LaunchFailed.ClickBody"] = "'{0}' 화면 클릭을 실행하지 못했습니다. ({1})",
        ["Tray.Balloon.LaunchFailed.AppBody"] = "'{0}' 응용프로그램을 실행하지 못했습니다. ({1})",
        ["Tray.Balloon.LaunchFailed.FolderBody"] = "'{0}' 폴더를 실행하지 못했습니다. ({1})",
        ["Tray.Balloon.LaunchFailed.DefaultHint"] = "대상을 확인하세요",

        // OSD overlay
        ["Osd.Focused"] = "기존 창으로 포커스",
        ["Osd.Minimized"] = "창 최소화",
        ["Osd.Clicked"] = "화면 클릭",
        ["Osd.OpenUrl"] = "웹사이트 열기",
        ["Osd.LaunchApp"] = "응용프로그램 실행",
        ["Osd.OpenFolder"] = "폴더 열기",

        // Screen click (v1.2 F-16)
        ["Picker.Instruction"] = "클릭할 위치를 좌클릭하세요 (Esc 또는 우클릭 취소)",
        ["ClickDialog.Title.Add"] = "화면 클릭 위치 추가",
        ["ClickDialog.Title.Edit"] = "화면 클릭 위치 편집",
        ["ClickDialog.Label.Mode"] = "좌표 기준",
        ["ClickDialog.Mode.Screen"] = "화면 절대 좌표 (모든 모니터 기준)",
        ["ClickDialog.Mode.ActiveWindow"] = "활성 창 상대 좌표 (현재 앞 창 기준)",
        ["ClickDialog.Label.Coords"] = "클릭 좌표 (물리 픽셀)",
        ["ClickDialog.Repick"] = "위치 다시 찍기...",
        ["ClickDialog.Label.Action"] = "클릭 동작",
        ["ClickDialog.RestoreCursor"] = "클릭 후 마우스 커서를 원래 위치로 되돌리기",
        ["ClickDialog.UipiNotice"] = "참고: 관리자 권한으로 실행된 창이나 일부 보안 프로그램 위에서는 Windows 보안 정책(UIPI)으로 클릭이 제한될 수 있습니다.",
        ["Click.Button.Left"] = "좌클릭",
        ["Click.Button.DoubleLeft"] = "더블클릭",
        ["Click.Button.Right"] = "우클릭",
        ["Click.DefaultName.Screen"] = "화면 클릭 ({0}, {1})",
        ["Click.DefaultName.ActiveWindow"] = "창 클릭 ({0}, {1})",
        ["Click.Subtitle.Screen"] = "{0} · ({1}, {2})",
        ["Click.Subtitle.ActiveWindow"] = "{0} · 활성 창 ({1}, {2})",
        ["Click.Error.InvalidSpec"] = "올바르지 않은 화면 클릭 설정입니다.",
        ["Click.Error.InvalidCoord"] = "올바른 정수 좌표를 입력해 주세요.",
        ["Click.Error.ActiveWindowNonNegative"] = "활성 창 상대 좌표는 0 이상의 값이어야 합니다.",
        ["Click.Error.OutsideScreen"] = "저장된 좌표가 현재 화면 범위를 벗어났습니다.",
        ["Click.Error.NoActiveWindow"] = "활성 창을 찾을 수 없습니다.",
        ["Click.Error.OutsideActiveWindow"] = "저장된 좌표가 현재 활성 창 영역을 벗어났습니다.",
        ["Click.Error.SendInputFailed"] = "Windows 보안 정책 등으로 클릭 입력을 전달하지 못했습니다.",
        ["Feedback.ClickAdded"] = "'{0}' 화면 클릭 항목을 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.",
        ["Feedback.ClickCancelled"] = "화면 위치 지정을 취소했습니다.",

        // Feedback messages
        ["Feedback.LanguageChanged"] = "언어를 한국어로 변경했습니다.",
        ["Feedback.AppDuplicate"] = "이미 등록된 응용프로그램입니다 ('{0}').",
        ["Feedback.AppAdded"] = "'{0}' 앱을 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.",
        ["Feedback.ProgramAdded"] = "'{0}' 프로그램을 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.",
        ["Feedback.FolderDuplicate"] = "이미 등록된 폴더입니다.",
        ["Feedback.FolderAdded"] = "'{0}' 폴더를 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.",
        ["Feedback.UrlDuplicate"] = "이미 등록된 웹사이트입니다 ('{0}').",
        ["Feedback.UrlAdded"] = "'{0}' 웹사이트를 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.",
        ["Feedback.InvalidUrl"] = "올바른 웹사이트 주소가 아닙니다.",
        ["Feedback.ItemRemoved"] = "'{0}' 항목을 삭제했습니다.",
        ["Feedback.ItemsRemoved"] = "{0}개 항목을 삭제했습니다.",
        ["Feedback.ItemUpdated"] = "'{0}' 항목을 수정했습니다.",
        ["Feedback.ResetDone"] = "모든 설정을 초기화했습니다.",
        ["Feedback.ResetDoneWithStartupWarning"] = "설정을 초기화했지만 자동 실행 해제 중 오류가 발생했습니다: {0}",
        ["Feedback.StartupCloudWarning"] = "동기화 폴더 안에서는 로그인 직후 자동 실행이 지연되거나 실패할 수 있습니다. 로컬 폴더(예: C:\\Tools\\WinHotKey) 배치를 권장합니다.",
        ["Feedback.StartupToggleFailed"] = "자동 실행 설정에 실패했습니다: {0}",
        ["Feedback.StartupDisabledByUser"] = "'시작 프로그램 > 시작 앱'에서 WinHotKey 토글을 켜고 돌아오면 자동으로 반영됩니다.",
        ["Feedback.StartupDisabledByPolicy"] = "조직 정책에 의해 로그인 시 자동 실행을 변경할 수 없습니다.",
        ["Feedback.OpenStartupSettingsFailed"] = "Windows 시작 앱 설정을 열지 못했습니다: {0}",
        ["Feedback.StartupMismatchFixed"] = "자동 실행 경로를 현재 위치로 변경했습니다.",
        ["Feedback.StartupMismatchFailed"] = "자동 실행 경로 변경 실패: {0}",
        ["Feedback.RetryPaused"] = "단축키 일시 중지 상태입니다. 먼저 일시 중지를 해제해 주세요.",
        ["Feedback.RetrySuccess"] = "'{0}' 단축키 등록을 복구했습니다.",
        ["Feedback.RetryStillBusy"] = "다른 앱에서 아직 해당 단축키를 사용 중입니다.",
        ["Feedback.ExportSuccess"] = "설정을 내보냈습니다 ({0}).",
        ["Feedback.ExportFailed"] = "설정 내보내기에 실패했습니다: {0}",
        ["Feedback.ImportNotFound"] = "선택한 설정 파일을 찾을 수 없습니다.",
        ["Feedback.ImportTooLarge"] = "설정 파일 크기가 너무 큽니다 (최대 5MB).",
        ["Feedback.ImportFailed"] = "설정을 가져오지 못했습니다.",
        ["Feedback.ImportFailedDetail"] = "설정 가져오기에 실패했습니다: {0}",
        ["Feedback.ImportAdded"] = "{0}개 항목을 가져왔습니다",
        ["Feedback.ImportSkippedDup"] = "중복 {0}개 제외",
        ["Feedback.ImportClearedHotkeys"] = "충돌·차단 단축키 {0}개 해제",
        ["Feedback.ImportRejectedUnsafe"] = "유효하지 않은 항목 {0}개 차단",
        ["Feedback.ReadOnlyDrop"] = "읽기 전용 모드에서는 항목을 추가할 수 없습니다.",
        ["Feedback.DropFolders"] = "{0}개 폴더",
        ["Feedback.DropApps"] = "{0}개 응용프로그램",
        ["Feedback.DropUrls"] = "{0}개 웹사이트",
        ["Feedback.DropAdded"] = "{0}을(를) 추가했습니다.",
        ["Feedback.DropDuplicate"] = "이미 등록된 대상입니다.",
        ["Feedback.DropUnsupported"] = "폴더, 실행 파일(.exe/.lnk), 웹사이트(.url)만 지원합니다.",
        ["Feedback.HotkeyOsConflict"] = "Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다. 기존 단축키를 유지합니다.",
        ["Feedback.MouseHookInstallFailed"] = "마우스 단축키 감지를 시작하지 못했습니다. 보안 프로그램이나 권한 상태를 확인해 주세요.",
        ["Feedback.HotkeyCleared"] = "'{0}'의 단축키를 해제했습니다.",
        ["Feedback.HotkeySet"] = "'{0}'에 {1} 단축키를 설정했습니다.",

        // Validation & recording
        ["Validation.NeedModifier"] = "수식 키(Ctrl, Alt, Shift) 없이 일반 키 단독으로는 등록할 수 없습니다.",
        ["Validation.MouseModifierRequired"] = "브라우저·탐색기의 기본 동작(뒤로/앞으로·새 탭)을 보호하기 위해 Ctrl·Alt·Shift 중 하나 이상과 함께 입력해야 합니다.",
        ["Validation.InvalidKeyBlocked"] = "마우스 좌/우클릭 및 지원하지 않는 키는 등록할 수 없습니다.",
        ["Validation.ShiftOnlyBlocked"] = "Shift 단독 조합은 대문자 및 기호 입력을 막으므로 등록할 수 없습니다.",
        ["Validation.CoreEditBlocked"] = "복사·붙여넣기·저장 등 핵심 편집/시스템 단축키는 등록할 수 없습니다.",
        ["Validation.CoreSystemBlocked"] = "창 전환·닫기 등 Windows 핵심 시스템 단축키는 등록할 수 없습니다.",
        ["Validation.Duplicate"] = "이미 '{0}' 항목에서 사용 중인 단축키입니다.",
        ["Validation.WarnFunctionKey"] = "이름 바꾸기(F2)·새로고침(F5) 등 다른 앱의 기능 키와 겹칠 수 있습니다. 계속 등록할까요?",
        ["Validation.WarnShiftFunctionKey"] = "다른 앱의 기능 키 조합과 겹칠 수 있습니다. 계속 등록할까요?",
        ["Validation.WarnCommonApp"] = "브라우저·Office·터미널 단축키와 겹칠 수 있습니다. 계속 등록할까요?",
        ["Recording.WinUnsupported"] = "Win 키 조합은 지원하지 않습니다. Ctrl·Alt·Shift 조합을 사용해 주세요.",
        ["Recording.Cancelled"] = "녹화가 취소되었습니다.",
        ["Recording.WarnDefault"] = "다른 앱과 단축키가 겹칠 수 있습니다. 계속 등록할까요?",
        ["Recording.ConfirmCancelled"] = "단축키 등록을 취소했습니다.",
        ["Recording.Timeout"] = "입력이 없어 단축키 녹화가 취소되었습니다.",

        // URL validation & defaults
        ["Url.Empty"] = "웹사이트 주소를 입력해 주세요.",
        ["Url.NoWhitespace"] = "웹사이트 주소에 공백을 포함할 수 없습니다.",
        ["Url.HttpOnly"] = "보안상 http:// 또는 https:// 주소만 등록할 수 있습니다.",
        ["Url.InvalidFormat"] = "올바른 웹사이트 주소 형식이 아닙니다.",
        ["Url.InvalidHost"] = "올바른 도메인 또는 호스트 주소가 아닙니다. (예: https://naver.com)",
        ["Url.DefaultName"] = "웹사이트",
        ["Folder.DefaultName"] = "새 폴더",

        // Config / launch errors
        ["Config.ReadOnlyPortable"] = "포터블 폴더에 쓰기 권한이 없습니다 ({0}).",
        ["Config.ReadOnlyStandard"] = "설정 폴더에 쓰기 권한이 없습니다 ({0}).",
        ["Config.ReadOnlyNewerSchema"] = "이 설정 파일(버전 {0})은 현재 앱보다 최신 버전에서 생성되어 읽기 전용으로 열렸습니다.",
        ["Config.ReadOnlyNewerSchemaWithVersion"] = "더 최신 버전 설정이라 읽기 전용으로 열렸습니다. v{0} 이상으로 업데이트해 주세요.",
        ["Config.ReadOnlyNewerSchemaGeneric"] = "더 최신 버전 설정이라 읽기 전용으로 열렸습니다. 최신 버전으로 업데이트해 주세요.",
        ["Config.SaveRetrying"] = "설정 저장 실패 — 다시 시도 중",
        ["Config.RecoveredBak"] = "설정 파일이 손상되어 직전 백업(config.json.bak)에서 복구했습니다.",
        ["Config.CorruptReset"] = "설정 파일과 백업이 모두 손상되어 원본을 '{0}'(으)로 보존하고 초기 설정으로 시작했습니다.",
        ["Config.ImportInvalidFormat"] = "설정 파일 형식이 올바르지 않습니다: {0}",
        ["Config.ImportNewerSchema"] = "현재 앱보다 최신 스키마 버전(v{0})의 백업 파일은 가져올 수 없습니다.",
        ["Config.ImportNewerSchemaWithVersion"] = "더 최신 버전 설정 파일입니다. v{0} 이상으로 업데이트한 뒤 가져와 주세요.",
        ["Config.ImportNewerSchemaGeneric"] = "더 최신 버전 설정 파일입니다. 최신 버전으로 업데이트한 뒤 가져와 주세요.",
        ["Launch.EmptyPath"] = "경로가 비어 있습니다.",
        ["Launch.FolderNotFound"] = "폴더를 찾을 수 없습니다.",
        ["Launch.NotAFolder"] = "대상이 폴더가 아닙니다.",
        ["Launch.EmptyAppPath"] = "응용프로그램 경로가 비어 있습니다.",
        ["Launch.InvalidAppId"] = "앱 식별자가 올바르지 않습니다.",
        ["Launch.AppNotFound"] = "응용프로그램을 찾을 수 없습니다.",
        ["Launch.InvalidUrl"] = "유효하지 않은 웹사이트 주소입니다.",
        ["Error.UnhandledTitle"] = "WinHotKey 오류",
        ["Error.UnhandledMessage"] = "예기치 않은 오류가 발생했습니다.\n{0}",
    };

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        // Sidebar & global options
        ["Storage.Portable"] = "Portable Mode",
        ["Storage.Standard"] = "Standard Mode",
        ["Storage.Store"] = "Store Mode",
        ["Option.ShowBanner"] = "Show top banner",
        ["Option.ShowBanner.Tooltip"] = "Briefly shows a notification banner at the top center of the active monitor when a hotkey triggers.",
        ["Option.StartAtLogin"] = "Start at login",
        ["Option.StartAtLogin.Auto"] = "Start automatically at Windows login",
        ["Startup.DisabledByTaskManager"] = "Disabled in Task Manager > Startup apps.",
        ["Startup.DisabledByUserInSettings"] = "Disabled in Windows Startup settings.",
        ["Startup.DisabledByPolicy"] = "Startup is disabled by organization policy.",
        ["Startup.EnabledByPolicy"] = "Startup is enforced by organization policy.",
        ["CloudSync.Title"] = "Cloud sync folder detected",
        ["CloudSync.Body"] = "Place in a local folder (e.g. C:\\Tools\\WinHotKey) for more reliable startup and config saving.",
        ["Common.Close"] = "Dismiss",
        ["Common.Cancel"] = "Cancel",
        ["Common.Save"] = "Save",
        ["Common.Edit"] = "Edit...",
        ["Common.Retry"] = "Retry",
        ["Common.Browse"] = "Browse...",

        // Top global banners
        ["Banner.Paused"] = "Hotkeys are paused.",
        ["Banner.Resume"] = "Resume",
        ["Banner.Recording"] = "Recording shortcut — press keys or Ctrl/Alt/Shift + mouse side/middle button (Esc cancel, Backspace clear)",
        ["Banner.ReadOnlyPrefix"] = "Cannot save settings: ",
        ["Banner.StartupMismatchPrefix"] = "Startup is registered at another location: ",
        ["Banner.StartupMismatchButton"] = "Update to current",

        // List & items
        ["List.AutomationName"] = "Registered shortcut list",
        ["Item.Enable.Auto"] = "Enable item",
        ["Item.Edit.Auto"] = "Edit item",
        ["Item.Retry.Auto"] = "Retry hotkey registration",
        ["List.EmptyHint"] = "Drop folders, apps (.exe), or website URLs here, or click '+' to add",
        ["Footer.RecommendedHint"] = "Recommended: Ctrl+Alt+Key or Ctrl+Mouse Back/Forward/Middle · Drop items, or click '+' / '⌖'.",
        ["Footer.Add.Tooltip"] = "Add folder, application, or website",
        ["Footer.Remove.Tooltip"] = "Remove selected items (Ctrl/Shift multi-select · Delete)",
        ["Footer.AddClick.Label"] = "Click Point",
        ["Footer.AddClick.Tooltip"] = "Add screen click target",
        ["Footer.Settings.Tooltip"] = "Settings (Language · Export / Import · Reset)",
        ["Footer.Settings.Auto"] = "Settings menu",

        // Add popup
        ["AddPopup.BrowseFolder"] = "Browse folder...",
        ["AddPopup.BrowseFolder.Auto"] = "Browse folder",
        ["AddPopup.BrowseApp"] = "App (.exe)...",
        ["AddPopup.BrowseApp.Tooltip"] = "Select a portable or standalone app (.exe / .lnk) directly",
        ["AddPopup.BrowseApp.Auto"] = "Browse application file",
        ["AddPopup.AddUrl"] = "Add website (URL)...",
        ["AddPopup.AddUrl.Tooltip"] = "Add a website (http/https URL) shortcut",
        ["AddPopup.AddUrl.Auto"] = "Add website URL",
        ["AddPopup.InstalledApps"] = "Installed apps",
        ["AddPopup.Refresh.Tooltip"] = "Refresh installed apps",
        ["AddPopup.SearchPlaceholder"] = "Search installed apps (e.g. Calculator)",
        ["AddPopup.Search.Auto"] = "Search installed applications",
        ["AddPopup.List.Auto"] = "Installed applications list",
        ["AddPopup.Loading"] = "Loading installed apps...",
        ["AddPopup.Searching"] = "Scanning installed apps...",
        ["AddPopup.NoResults"] = "No matching apps found.",
        ["AddPopup.StatusLoading"] = "Loading...",
        ["AddPopup.StatusNone"] = "No apps found.",
        ["AddPopup.StatusTotal"] = "{0} apps",
        ["AddPopup.StatusFiltered"] = "{0} / {1} matched",

        // Settings popup
        ["SettingsPopup.Title"] = "Settings",
        ["SettingsPopup.LanguageLabel"] = "Language / 언어",
        ["SettingsPopup.Language.Ko"] = "한국어",
        ["SettingsPopup.Language.En"] = "English",
        ["SettingsPopup.BackupLabel"] = "Backup & Restore",
        ["SettingsPopup.Export"] = "Export settings (JSON)...",
        ["SettingsPopup.Export.Auto"] = "Export settings",
        ["SettingsPopup.Import"] = "Import settings (JSON)...",
        ["SettingsPopup.Import.Auto"] = "Import settings",
        ["SettingsPopup.Reset"] = "Reset settings...",
        ["SettingsPopup.Reset.Auto"] = "Reset all settings",

        // Key display names (v1.3 mouse side/middle buttons)
        ["Key.MouseMiddle"] = "Mouse Middle",
        ["Key.MouseBack"] = "Mouse Back",
        ["Key.MouseForward"] = "Mouse Forward",

        // Recorder
        ["Recorder.Popover"] = "Press keys or Modifier+Mouse side/middle click (Esc cancel)",
        ["Recorder.OutsideMouseWarning"] = "Please press mouse buttons inside the WinHotKey window",
        ["Recorder.PressKeys"] = "Press keys...",
        ["Recorder.NoHotkey"] = "No shortcut",
        ["Recorder.Tooltip.Unsupported"] = "Unsupported item type.",
        ["Recorder.Tooltip.Conflict"] = "Already in use by Windows or another app. Click Retry or choose another shortcut.",
        ["Recorder.Tooltip.MouseConflict"] = "Failed to start mouse shortcut detection. Click Retry or check your security software.",
        ["Recorder.Tooltip.NoHotkey"] = "Click to assign a keyboard or Modifier+mouse side/middle-click shortcut.",
        ["Recorder.Tooltip.Assigned"] = "Click to change shortcut, or press Backspace/Delete to clear.",

        // Item tooltips & warnings
        ["Item.Tooltip.Url"] = "{0}\n(Double-click to edit URL)",
        ["Item.Tooltip.Click"] = "{0}\n(Double-click to edit position & options)",
        ["Item.Tooltip.Launch"] = "{0}\n(Double-click to open)",
        ["Item.Warning.Unsupported"] = "Unsupported item type ({0})",
        ["Item.Warning.MissingUrl"] = "Invalid URL",
        ["Item.Warning.MissingClick"] = "Outside screen bounds",
        ["Item.Warning.MissingApp"] = "Application not found",
        ["Item.Warning.MissingFolder"] = "Folder not found",
        ["Item.Warning.Offline"] = "Waiting for drive connection",
        ["Item.AutomationFormat"] = "{0}, shortcut {1}",

        // Status summary
        ["Summary.Paused"] = "Paused",
        ["Summary.Active"] = "{0} active",
        ["Summary.ActiveConflict"] = "{0} active · {1} conflict",

        // EditItemDialog
        ["EditDialog.Title.Item"] = "Edit Item",
        ["EditDialog.Title.App"] = "Edit Application",
        ["EditDialog.Title.AddUrl"] = "Add Website (URL)",
        ["EditDialog.Title.EditUrl"] = "Edit Website (URL)",
        ["EditDialog.Label.Name"] = "Display Name",
        ["EditDialog.Label.FolderPath"] = "Folder path (environment variables supported, e.g. %USERPROFILE%\\Downloads)",
        ["EditDialog.Label.AppPath"] = "Application path or App ID (shell:AppsFolder\\...)",
        ["EditDialog.Label.UrlPath"] = "Website URL (e.g. https://github.com)",
        ["EditDialog.BrowseApp.Title"] = "Select application to launch",
        ["EditDialog.BrowseApp.Filter"] = "Executables (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
        ["EditDialog.BrowseFolder.Title"] = "Select folder",
        ["EditDialog.Error.InvalidUrl"] = "Please enter a valid website URL.",
        ["EditDialog.Error.DuplicateUrl"] = "This website is already registered ('{0}').",
        ["EditDialog.Error.EmptyAppPath"] = "Please enter an application path.",
        ["EditDialog.Error.EmptyFolderPath"] = "Please enter a folder path.",
        ["EditDialog.Error.DuplicateTarget"] = "This target is already registered ('{0}').",

        // MainWindow file dialogs & MessageBoxes
        ["Dialog.AddFolder.Title"] = "Select folder to register",
        ["Dialog.AddApp.Title"] = "Select application (.exe / .lnk) to register",
        ["Dialog.AddApp.Filter"] = "Applications (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
        ["Dialog.Export.Title"] = "Export WinHotKey Settings (JSON Backup)",
        ["Dialog.Import.Title"] = "Import WinHotKey Settings (JSON Restore)",
        ["Dialog.JsonFilter"] = "WinHotKey Config (*.json)|*.json|All files (*.*)|*.*",
        ["Dialog.ImportMode.Title"] = "Choose Import Mode",
        ["Dialog.ImportMode.Message"] = "You already have registered items. How would you like to import?\n\n• Yes: Keep existing items and add new ones (Merge)\n• No: Replace all existing items with backup (Replace)\n• Cancel: Cancel import",
        ["Dialog.Warning.Title"] = "Shortcut Conflict Warning",
        ["Dialog.BatchDelete.Title"] = "Confirm Delete",
        ["Dialog.BatchDelete.Header"] = "Delete {0} selected items?",
        ["Dialog.BatchDelete.More"] = "and {0} more",
        ["Dialog.BatchDelete.Untitled"] = "(Untitled)",
        ["Dialog.ResetSettings.Title"] = "Reset Settings",
        ["Dialog.ResetSettings.Message"] = "All registered shortcuts and options will be deleted and restored to defaults. This cannot be undone. Continue?\n(Export your settings first if you want a backup.)",
        ["Dialog.StartupSettings.Title"] = "Startup Settings Required",
        ["Dialog.StartupSettings.Message"] = "WinHotKey startup is turned off in Windows Settings, so it cannot be enabled directly from the app.\nOpen 'Startup > Startup Apps' settings now?",

        // Tray menu & balloons
        ["Tray.Tooltip.Normal"] = "WinHotKey",
        ["Tray.Tooltip.Paused"] = "WinHotKey (Paused)",
        ["Tray.Menu.OpenSettings"] = "Open Settings",
        ["Tray.Menu.Pause"] = "Pause Hotkeys",
        ["Tray.Menu.Resume"] = "Resume Hotkeys",
        ["Tray.Menu.Exit"] = "Exit",
        ["Tray.Balloon.FirstHide"] = "WinHotKey is still running in the system tray. Right-click the tray icon to exit.",
        ["Tray.Balloon.ResumeConflicts"] = "{0} shortcut(s) could not be registered due to conflicts with another app.",
        ["Tray.Balloon.LaunchFailed.UrlTitle"] = "Failed to open website",
        ["Tray.Balloon.LaunchFailed.ClickTitle"] = "Screen click failed",
        ["Tray.Balloon.LaunchFailed.AppTitle"] = "Failed to launch application",
        ["Tray.Balloon.LaunchFailed.FolderTitle"] = "Failed to open folder",
        ["Tray.Balloon.LaunchFailed.UrlBody"] = "Could not open website '{0}'. ({1})",
        ["Tray.Balloon.LaunchFailed.ClickBody"] = "Could not click '{0}'. ({1})",
        ["Tray.Balloon.LaunchFailed.AppBody"] = "Could not launch application '{0}'. ({1})",
        ["Tray.Balloon.LaunchFailed.FolderBody"] = "Could not open folder '{0}'. ({1})",
        ["Tray.Balloon.LaunchFailed.DefaultHint"] = "Check the target path",

        // OSD overlay
        ["Osd.Focused"] = "Focused existing window",
        ["Osd.Minimized"] = "Window minimized",
        ["Osd.Clicked"] = "Screen click",
        ["Osd.OpenUrl"] = "Opening website",
        ["Osd.LaunchApp"] = "Launching app",
        ["Osd.OpenFolder"] = "Opening folder",

        // Screen click (v1.2 F-16)
        ["Picker.Instruction"] = "Left-click the target spot (Esc or right-click to cancel)",
        ["ClickDialog.Title.Add"] = "Add Screen Click",
        ["ClickDialog.Title.Edit"] = "Edit Screen Click",
        ["ClickDialog.Label.Mode"] = "Coordinate mode",
        ["ClickDialog.Mode.Screen"] = "Screen absolute coordinates (all monitors)",
        ["ClickDialog.Mode.ActiveWindow"] = "Active window relative coordinates",
        ["ClickDialog.Label.Coords"] = "Target coordinates (physical pixels)",
        ["ClickDialog.Repick"] = "Pick again...",
        ["ClickDialog.Label.Action"] = "Click action",
        ["ClickDialog.RestoreCursor"] = "Restore mouse cursor to original position after clicking",
        ["ClickDialog.UipiNotice"] = "Note: Clicking inside elevated (administrator) windows or security-protected apps may be blocked by Windows UIPI.",
        ["Click.Button.Left"] = "Left click",
        ["Click.Button.DoubleLeft"] = "Double click",
        ["Click.Button.Right"] = "Right click",
        ["Click.DefaultName.Screen"] = "Screen click ({0}, {1})",
        ["Click.DefaultName.ActiveWindow"] = "Window click ({0}, {1})",
        ["Click.Subtitle.Screen"] = "{0} · ({1}, {2})",
        ["Click.Subtitle.ActiveWindow"] = "{0} · Active window ({1}, {2})",
        ["Click.Error.InvalidSpec"] = "Invalid screen click configuration.",
        ["Click.Error.InvalidCoord"] = "Please enter valid integer coordinates.",
        ["Click.Error.ActiveWindowNonNegative"] = "Active window offsets must be 0 or greater.",
        ["Click.Error.OutsideScreen"] = "Saved coordinates are outside the current screen bounds.",
        ["Click.Error.NoActiveWindow"] = "No active window found.",
        ["Click.Error.OutsideActiveWindow"] = "Saved coordinates are outside the active window bounds.",
        ["Click.Error.SendInputFailed"] = "Click input could not be delivered (possibly blocked by Windows security).",
        ["Feedback.ClickAdded"] = "Added screen click '{0}'. Click the shortcut box to assign a key.",
        ["Feedback.ClickCancelled"] = "Screen coordinate picking cancelled.",

        // Feedback messages
        ["Feedback.LanguageChanged"] = "Language changed to English.",
        ["Feedback.AppDuplicate"] = "Application is already registered ('{0}').",
        ["Feedback.AppAdded"] = "Added '{0}'. Click the shortcut box to assign a key.",
        ["Feedback.ProgramAdded"] = "Added '{0}'. Click the shortcut box to assign a key.",
        ["Feedback.FolderDuplicate"] = "Folder is already registered.",
        ["Feedback.FolderAdded"] = "Added folder '{0}'. Click the shortcut box to assign a key.",
        ["Feedback.UrlDuplicate"] = "Website is already registered ('{0}').",
        ["Feedback.UrlAdded"] = "Added website '{0}'. Click the shortcut box to assign a key.",
        ["Feedback.InvalidUrl"] = "Invalid website URL.",
        ["Feedback.ItemRemoved"] = "Removed '{0}'.",
        ["Feedback.ItemsRemoved"] = "Removed {0} items.",
        ["Feedback.ItemUpdated"] = "Updated '{0}'.",
        ["Feedback.ResetDone"] = "All settings have been reset to defaults.",
        ["Feedback.ResetDoneWithStartupWarning"] = "Settings were reset, but clearing startup registration failed: {0}",
        ["Feedback.StartupCloudWarning"] = "Startup from a cloud sync folder may be delayed or fail after login. A local folder (e.g. C:\\Tools\\WinHotKey) is recommended.",
        ["Feedback.StartupToggleFailed"] = "Failed to update startup setting: {0}",
        ["Feedback.StartupDisabledByUser"] = "Turn on the WinHotKey toggle in 'Startup > Startup Apps' and return to update automatically.",
        ["Feedback.StartupDisabledByPolicy"] = "Startup setting is managed by your organization policy.",
        ["Feedback.OpenStartupSettingsFailed"] = "Could not open Windows Startup settings: {0}",
        ["Feedback.StartupMismatchFixed"] = "Updated startup path to the current location.",
        ["Feedback.StartupMismatchFailed"] = "Failed to update startup path: {0}",
        ["Feedback.RetryPaused"] = "Hotkeys are paused. Please resume hotkeys first.",
        ["Feedback.RetrySuccess"] = "Restored shortcut registration for '{0}'.",
        ["Feedback.RetryStillBusy"] = "Another app is still using that shortcut.",
        ["Feedback.ExportSuccess"] = "Settings exported ({0}).",
        ["Feedback.ExportFailed"] = "Failed to export settings: {0}",
        ["Feedback.ImportNotFound"] = "Selected settings file was not found.",
        ["Feedback.ImportTooLarge"] = "Settings file is too large (max 5 MB).",
        ["Feedback.ImportFailed"] = "Could not import settings.",
        ["Feedback.ImportFailedDetail"] = "Failed to import settings: {0}",
        ["Feedback.ImportAdded"] = "Imported {0} item(s)",
        ["Feedback.ImportSkippedDup"] = "{0} duplicate(s) skipped",
        ["Feedback.ImportClearedHotkeys"] = "{0} conflicting/blocked shortcut(s) cleared",
        ["Feedback.ImportRejectedUnsafe"] = "{0} invalid item(s) blocked",
        ["Feedback.ReadOnlyDrop"] = "Cannot add items in read-only mode.",
        ["Feedback.DropFolders"] = "{0} folder(s)",
        ["Feedback.DropApps"] = "{0} app(s)",
        ["Feedback.DropUrls"] = "{0} website(s)",
        ["Feedback.DropAdded"] = "Added {0}.",
        ["Feedback.DropDuplicate"] = "Already registered.",
        ["Feedback.DropUnsupported"] = "Only folders, executables (.exe/.lnk), and websites (.url) are supported.",
        ["Feedback.HotkeyOsConflict"] = "Shortcut is already in use by Windows or another app. Keeping previous shortcut.",
        ["Feedback.MouseHookInstallFailed"] = "Failed to start mouse shortcut detection. Please check your security software or permissions.",
        ["Feedback.HotkeyCleared"] = "Cleared shortcut for '{0}'.",
        ["Feedback.HotkeySet"] = "Assigned {1} to '{0}'.",

        // Validation & recording
        ["Validation.NeedModifier"] = "A modifier key (Ctrl, Alt, or Shift) is required for standard keys.",
        ["Validation.MouseModifierRequired"] = "To protect browser and Explorer navigation (Back/Forward/Middle-click), mouse buttons require Ctrl, Alt, or Shift.",
        ["Validation.InvalidKeyBlocked"] = "Mouse left/right clicks and unsupported keys cannot be registered.",
        ["Validation.ShiftOnlyBlocked"] = "Shift-only shortcuts are blocked because they interfere with typing uppercase letters and symbols.",
        ["Validation.CoreEditBlocked"] = "Core editing/system shortcuts (copy, paste, save, etc.) cannot be registered.",
        ["Validation.CoreSystemBlocked"] = "Core Windows system shortcuts (switch/close window, etc.) cannot be registered.",
        ["Validation.Duplicate"] = "Already assigned to '{0}'.",
        ["Validation.WarnFunctionKey"] = "Single function keys (e.g. F2 rename, F5 refresh) may conflict with other apps. Continue?",
        ["Validation.WarnShiftFunctionKey"] = "This function key combination may conflict with other apps. Continue?",
        ["Validation.WarnCommonApp"] = "May conflict with common browser, Office, or terminal shortcuts. Continue?",
        ["Recording.WinUnsupported"] = "Win key combinations are not supported. Please use Ctrl, Alt, or Shift.",
        ["Recording.Cancelled"] = "Recording cancelled.",
        ["Recording.WarnDefault"] = "This shortcut may conflict with another app. Continue?",
        ["Recording.ConfirmCancelled"] = "Shortcut assignment cancelled.",
        ["Recording.Timeout"] = "Recording cancelled due to inactivity.",

        // URL validation & defaults
        ["Url.Empty"] = "Please enter a website URL.",
        ["Url.NoWhitespace"] = "Website URL cannot contain spaces.",
        ["Url.HttpOnly"] = "Only http:// or https:// URLs are allowed for security.",
        ["Url.InvalidFormat"] = "Invalid website URL format.",
        ["Url.InvalidHost"] = "Invalid domain or host address (e.g. https://github.com).",
        ["Url.DefaultName"] = "Website",
        ["Folder.DefaultName"] = "New Folder",

        // Config / launch errors
        ["Config.ReadOnlyPortable"] = "No write permission in portable folder ({0}).",
        ["Config.ReadOnlyStandard"] = "No write permission in config folder ({0}).",
        ["Config.ReadOnlyNewerSchema"] = "This config file (v{0}) was created by a newer version and opened in read-only mode.",
        ["Config.ReadOnlyNewerSchemaWithVersion"] = "Opened in read-only mode because this config is from a newer version. Please update to v{0} or later.",
        ["Config.ReadOnlyNewerSchemaGeneric"] = "Opened in read-only mode because this config is from a newer version. Please update to the latest version.",
        ["Config.SaveRetrying"] = "Failed to save settings — retrying",
        ["Config.RecoveredBak"] = "Config file was corrupted and restored from backup (config.json.bak).",
        ["Config.CorruptReset"] = "Config and backup were corrupted. Saved original as '{0}' and started with defaults.",
        ["Config.ImportInvalidFormat"] = "Invalid config file format: {0}",
        ["Config.ImportNewerSchema"] = "Cannot import backup with newer schema version (v{0}).",
        ["Config.ImportNewerSchemaWithVersion"] = "This backup was created by a newer version. Please update to v{0} or later before importing.",
        ["Config.ImportNewerSchemaGeneric"] = "This backup was created by a newer version. Please update to the latest version before importing.",
        ["Launch.EmptyPath"] = "Path is empty.",
        ["Launch.FolderNotFound"] = "Folder not found.",
        ["Launch.NotAFolder"] = "Target is not a folder.",
        ["Launch.EmptyAppPath"] = "Application path is empty.",
        ["Launch.InvalidAppId"] = "Invalid application ID.",
        ["Launch.AppNotFound"] = "Application not found.",
        ["Launch.InvalidUrl"] = "Invalid website URL.",
        ["Error.UnhandledTitle"] = "WinHotKey Error",
        ["Error.UnhandledMessage"] = "An unexpected error occurred.\n{0}",
    };
}
