# WinHotKey v1.0 성능 및 Phase 0 스파이크 실측 보고서

- **측정 일시**: 2026-12-14
- **환경**: Windows 11 x64, `.NET SDK 10.0.405` (`net10.0-windows`)

---

## 1. R-1 패키징 조합 비교 실측 (Q-2 결정 근거)

| 조합 | 파일 수 (flag/문서 포함) | 폴더 크기 | ZIP 크기 | 대기 메모리 (`Working Set - Private`) | `%TEMP%\.net` 추출 | 판정 |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| `SingleFile=true`, `Compression=true`, `R2R=true` | 9개 | 76.37 MB | 66.49 MB | **111.23 MB** | 없음 | ❌ 메모리 목표(≤ 70MB) 초과 |
| `SingleFile=true`, `Compression=true`, `R2R=false` | 9개 | 71.00 MB | 61.22 MB | — | 없음 | 압축 해제로 프라이빗 힙 증가 |
| **`SingleFile=true`, `Compression=false`, `R2R=true`** | **9개** | **166.89 MB** | **66.99 MB** | **23.09 MB** | **없음** | ✅ **최종 채택** |
| `SingleFile=false`, `R2R=true` | 272개 | 156.19 MB | 65.25 MB | 22.01 MB | 없음 | 파일 272개로 포터블 관리 불리 |

### 핵심 발견
- `EnableCompressionInSingleFile=true`는 단일 파일 내부 어셈블리를 메모리로 압축 해제하면서 공유 매핑 대신 프라이빗 힙(`111.23 MB`)을 점유합니다.
- `EnableCompressionInSingleFile=false`로 전환하면 어셈블리가 디스크 파일 백업으로 매핑되어 **Private Working Set이 `23.09 MB`로 약 5배 감소**하며, 외부 ZIP 압축 시 배포 크기(`66.99 MB`)도 거의 동일하게 유지됩니다.

---

## 2. 핵심 성능 및 스모크 테스트 실측 결과

| 지표 (PRD §6) | 목표 | 실측 결과 | 판정 |
| :--- | :--- | :--- | :---: |
| **시작 시간** (`startup.complete`, `--minimized`) | ≤ 1,500 ms | **229 ms** | ✅ 통과 |
| **대기 메모리** (`Working Set - Private`, `--minimized`) | ≤ 70 MB | **23.09 MB** | ✅ 통과 |
| **배포 크기** (ZIP / 압축 해제 폴더) | 잠정 ≤ 80 MB / ≤ 180 MB | **66.99 MB / 166.89 MB** | ✅ 통과 |
| **단일 인스턴스 (`--minimized` 중복 실행)** | 창 없이 즉시 종료(exit 0), 프로세스 1개 유지 | **ExitCode=0, ProcCount=1** | ✅ 통과 |
| **`%TEMP%` 무흔적 포터블** | `%TEMP%\.net\WinHotKey` 미생성 | **미생성 확인** | ✅ 통과 |

---

## 3. R-2 Google Drive 동기화 폴더 연속 저장 실측

- **대상 경로**: `C:\Users\user\내 드라이브\04.project\hotkey\_r2_spike_*` (실제 Google Drive 동기화 폴더)
- **방법**: `config.json.tmp` → `File.Replace(..., config.json.bak)` + 공유 위반 백오프 100회 연속 실행
- **결과**: `Total=100`, `ReplaceOk=100`, `FallbackOk=0`, `Retries=0`, `Failures=0` — **100% 성공, 파일 손상 없음**.
- *(참고: 단, `dist\`에 수십 MB 실행 파일을 퍼블리시 직후 `Compress-Archive`를 호출했을 때 Google Drive 스캔에 의한 일시적 공유 위반이 실제 관측되어, `AtomicFileWriter`의 5단계 지수 백오프가 필수 방어선임이 실증되었습니다.)*

---

## 4. 단위 테스트 결과 (`dotnet test`)

- **총 84개 테스트 전부 통과** (경고 0개, 실패 0개, 실행 시간 약 1.65초)
- 대상: `HotkeyValidator`, `KeyCaptureMapper`, `KeyFormatter`, `RecordingSession`, `GlobalHotkeyService`, `PathNormalizer`, `DropClassifier`, `ConfigSerializer`, `ConfigService`, `AtomicFileWriter`, `ShellExecuteLaunchStrategy`, `StartupDecision`.
