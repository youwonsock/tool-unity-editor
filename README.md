# tool-unity-editor

Unity 게임에서 반복해서 부딪히는 세 가지 비용(많은 주체의 길 찾기, 경로 이동과 연출, 렌더링·물리 비용)을 각각 독립 모듈로 푼 저장소입니다. 모듈마다 샘플 씬, 측정 수치, 회귀 테스트가 있고, `Script/` 폴더와 필요한 Unity 패키지만으로 다른 프로젝트로 옮길 수 있습니다.

| 항목 | 내용 |
| --- | --- |
| 개발 | 유원석 (You Won Sock) · [GitHub](https://github.com/youwonsock) · qazwsx233434@gmail.com |
| 개발 형태 | 1인 개발, 2026.08 ~ 2026.12 |
| 환경 | Unity 2023.2.20f1, C#, URP (샘플 표시) |
| 기술 | Burst·Job System, Physics 묶음 조회(`RaycastCommand`), Editor 확장(Inspector·Scene View·에셋 저장), Unity Test Framework |
| 테스트 | FlowField 312개, TransformPath 324개, OptimizeTool 73개 |
| 라이선스 | [MIT](LICENSE) |

## 모듈

### [FlowField](ToyProject/Assets/_FlowField/README.md): 수천 개 주체의 길 찾기를 필드 하나로

<img src="ToyProject/Assets/_FlowField/Docs/Images/demo-surface2d.gif" alt="물리 에이전트 1,000개가 게이트가 열리자 다시 빌드된 필드를 따라 방향을 바꾸는 모습" width="100%">

같은 목적지로 가는 주체마다 경로를 찾는 대신, 격자 전체에 "이 칸에서는 어느 쪽으로"를 Burst Job으로 한 번 계산합니다. 바닥을 걷는 주체(`Surface2D`)와 나는 주체(`Volume3D`)를 같은 API로 다루고, 장애물과 Goal이 바뀌면 바뀐 영역만 다시 확인하고, 갱신 계산은 프레임 예산과 워커 스레드로 나눕니다.

- 조회(`TrySample`) 한 번 **약 1~2 µs**, 호출당 할당 없음 (무작위 위치 20만 곳에서 측정). 샘플은 물리 에이전트 1,000개
- 측정으로 병목을 찾아 Surface2D 10만 칸의 가장 긴 프레임 **93 ms → 23~27 ms** (최적화 전후 필드 결과가 비트 단위로 같음)
- Volume3D 100만 칸에서 Goal 이동이 **3~4프레임** 뒤 반영, 메인 스레드 0.1 ms 미만

### [TransformPath](ToyProject/Assets/_TransformPath/README.md): 경로 이동, 이벤트, 줄 서기를 한 규칙으로

<img src="ToyProject/Assets/_TransformPath/Docs/Images/demo-transformpath.gif" alt="Normal, Multi, Queue, Shape 레인의 오브젝트가 각자의 경로를 따라 움직이는 모습" width="100%">

Transform 제어점이나 코드로 그린 모양을 따라 오브젝트를 움직이고, 경로 위의 멈춤·속도 변경·지연 재개와 앞 오브젝트와 간격을 지키는 Queue 이동을 한 프레임 Driver가 정해진 순서로 진행합니다.

- 아무것도 바뀌지 않은 `Rebuild` **할당 0회** (테스트가 상한으로 고정)
- 콜백은 작업이 끝난 뒤 순서대로 전달되어, 핸들러 안에서 어떤 명령을 불러도 재생이 깨지지 않음
- Editor에서 제어점만 움직이면 재생이 **이어지고**, 이동 설정·이벤트가 바뀌면 멈춤

### [OptimizeTool](ToyProject/Assets/_OptimizeTool/README.md): 런타임 비용을 Editor에서 미리 굽기

<p align="center">
  <img src="ToyProject/Assets/_OptimizeTool/Docs/Images/feature-showcase-real-occlusion.png" alt="Occlusion 모드: 앞줄 3개가 가린 뒷줄 6개를 결합에서 빼서 삼각형 66.7% 감소" width="22%">
  <img src="ToyProject/Assets/_OptimizeTool/Docs/Images/feature-physics-recorded-original-comparison.png" alt="녹화 당시 원본과 저장된 Prefab을 같은 시각에 재생해 최대 차이를 확인하는 화면" width="70%">
</p>

서로 독립된 두 Editor 도구입니다. 고정 시점의 정적 Mesh를 Material별로 합치며 보이지 않는 면과 가려진 오브젝트를 지운 Mesh 에셋으로 저장하고(Mesh 최적화), 물리 시뮬레이션을 녹화해 물리 없이 재생되는 Prefab으로 저장합니다(Physics Recorder).

- 큐브 3,600개에서 Draw Call **7,205 → 7**, CPU 프레임 **4.65 → 1.04 ms (−77%)**
- 물리 대신 녹화 재생: 바디 100개 **72~83배**, 1,000개 **12배** 저렴
- 저장된 클립은 모든 녹화 스텝에서 오차 **≤ 5 mm / 0.5°** (실제 재생 보간으로 측정)

수치는 Apple M4 Pro, Unity Editor에서 쟀습니다(성능은 2026-11-30, TransformPath 테스트 수는 2026-12-09). 성능 조건과 전체 표는 FlowField와 OptimizeTool README의 성능 절에 있습니다.

## 5분 안에 보기

1. 모듈 README의 **결과 요약**, **문제와 접근**, **설계 결정**을 읽습니다.
2. 핵심 코드를 바로 엽니다.
   - FlowField: [빌드 단계와 게시](ToyProject/Assets/_FlowField/Script/Runtime/Pipeline/FlowFieldSession.Pipeline.cs), [조회의 안전 규칙](ToyProject/Assets/_FlowField/Script/Runtime/Pipeline/FlowFieldSampleSafetyRule.cs), [프레임 예산](ToyProject/Assets/_FlowField/Script/Runtime/Pipeline/FlowFieldBuildScheduler.cs)
   - TransformPath: [재생 상태 머신](ToyProject/Assets/_TransformPath/Script/Playback/PathPlayback.cs), [프레임 순서](ToyProject/Assets/_TransformPath/Script/Execution/PathRuntimeDriver.cs), [콜백 경계](ToyProject/Assets/_TransformPath/Script/Execution/PathExecutionBoundary.cs)
   - OptimizeTool: [Mesh 결합·컬링](ToyProject/Assets/_OptimizeTool/Script/MeshOptimization/Editor/MeshProcessing.cs), [녹화 키 축약](ToyProject/Assets/_OptimizeTool/Script/PhysicsRecording/Editor/PhysicsClipBuilder.cs)
3. 더 읽으려면 FlowField·TransformPath README 끝의 코드 읽는 순서를 따릅니다. 직접 돌려 보려면 `ToyProject`를 Unity 2023.2.20f1로 열고 샘플 씬을 Play합니다(상태와 조작법은 화면에 나옴).

## 공통 설계

- **옮기기 쉬운 구조:** 시스템과 에디터 어셈블리만 `Script/`에 두고, 샘플은 `Samples/`, 이 저장소에서만 쓰는 테스트와 측정은 `Dev/`에 둡니다. 시스템은 샘플과 테스트를 모릅니다.
- **Runtime과 Editor 분리:** Player 빌드에 `UnityEditor` 코드가 들어가지 않습니다. OptimizeTool은 저장을 인터페이스로 분리해 Runtime이 Editor를 참조하지 않고 저장을 요청합니다.
- **콜백 재진입 차단:** FlowField와 TransformPath는 실행 경계(`FlowFieldExecutionBoundary`, `PathExecutionBoundary`)가 이벤트를 가장 바깥 작업이 끝난 뒤 전달하므로, 핸들러에서 어떤 명령을 불러도 안전합니다.
- **측정과 테스트로 확인:** 성능 주장은 저장소의 측정 코드로 다시 잴 수 있고, 동작 규칙은 회귀 테스트가 고정합니다.

## 실행과 테스트

- 샘플 씬은 `FlowFieldSample`, `FlowFieldVolume3DSample`, `FlowFieldComponentsSample`, `TransformPathSample`, `OptimizeToolSample`입니다.
- 스크립트는 현재 코드의 복사본(별도 Git worktree)을 batchmode로 열므로, 열어 둔 Editor를 닫지 않아도 됩니다(macOS, Windows의 Git Bash). Unity Hub가 켜져 있어야 하고, 실패한 테스트가 있으면 0이 아닌 코드로 끝납니다.

| 스크립트 | 내용 |
| --- | --- |
| `Tools/run-flowfield-tests.sh` | FlowField 전체. `--fast`는 Play Mode 없는 빠른 묶음, `--category 이름`은 그 분류만 |
| `Tools/run-transformpath-tests.sh [필터]` | TransformPath EditMode 테스트. 필터(정규식)에 맞는 테스트만 |
| `Tools/run-optimizetool-tests.sh [필터]` | OptimizeTool EditMode 테스트. 메뉴로만 시작하는 측정은 건너뜀으로 나옴 |

- **개발 환경 참고:** `ToyProject/Packages/manifest.json`에는 MCP for Unity 패키지(`com.coplaydev.unity-mcp`, GitHub. 개발 중 Editor 조작 자동화에 씀)가 있어 처음 열 때 git과 네트워크가 필요합니다. 세 도구는 이 패키지를 쓰지 않으므로 지워도 됩니다.
- 코드 메시지(예외, 로그, Inspector 문구, 주석, 샘플 화면 문구)는 영어이고, README와 기술 문서 본문은 한국어입니다.

## 라이선스

[MIT](LICENSE). Unity 패키지와 `ToyProject/Assets/Settings`의 URP 템플릿 설정처럼 프로젝트가 참조하는 외부 내용은 각자의 라이선스를 따릅니다.
