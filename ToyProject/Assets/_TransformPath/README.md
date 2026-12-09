# TransformPath

오브젝트를 경로 위로 움직이는 재생 시스템입니다. 경로는 Transform 제어점, Vector3 좌표, 코드로 그린 모양(`PathShapeProvider`)으로 만들고, 재생 중 멈춤·속도 변경·지연 재개 같은 연출과 줄 서기(Queue)를 같은 규칙으로 다룹니다.

- **세 가지 재생:** 단일 경로, 여러 경로를 구간별 이동 설정으로 잇는 연결 경로, 앞 오브젝트와 간격을 지키며 따라가는 Queue 이동.
- **경로 위 이벤트:** 정한 위치에서 정확히 멈추고, 속도를 바꾸고, 지연 뒤 다른 이벤트를 실행합니다.
- **Editor 작성:** Scene View에서 제어점을 편집하고, 연결점 동기화·지면 스냅·미리보기를 Undo와 함께 제공합니다.

| 항목 | 내용 |
| --- | --- |
| 개발 | 유원석 (You Won Sock) · [GitHub](https://github.com/youwonsock) · qazwsx233434@gmail.com |
| 환경 | Unity 2023.2.20f1, C#. 추가 패키지 없음 (샘플 표시는 URP, UGUI) |
| 곡선 | `Linear`, `SplineApproximating` (B-Spline), `SplineInterpolating` (Catmull–Rom), `SplineInterpolatingCentripetal` (centripetal Catmull–Rom) |
| 이동 방식 | `TimeBased`: Duration과 TimeCurve · `SpeedBased`: 거리와 속도 |
| 예제 | `Samples/Scenes/TransformPathSample.unity` (Normal, Multi, Queue, Shape 레인), `Samples/Prefabs/TransformPathShowcase.prefab` |
| 테스트 | EditMode 테스트 324개 (`Dev/Tests`, 실제 Play Mode에 들어가는 시나리오 포함) |
| 문서 | API와 사용 규칙은 [Usage.md](Docs/Usage.md), 예외 종류와 경계 사례는 [TechnicalNotes.md](Docs/TechnicalNotes.md) |
| 라이선스 | [MIT](../../../LICENSE) |

<p align="center">
  <img src="Docs/Images/demo-transformpath.gif" alt="TransformPath 샘플: Normal, Multi, Queue, Shape 레인의 오브젝트가 각자의 경로를 따라 움직이는 모습" width="100%">
</p>
샘플 씬의 네 레인입니다. 단일 경로, 구간마다 이동 설정이 다른 연결 경로, 간격을 지키는 Queue, 코드로 그린 원 모양을 한 Driver가 같은 프레임 순서로 움직입니다.

## 결과 요약

| | 결과 | 근거 |
| --- | --- | --- |
| 할당 | 아무것도 바뀌지 않은 `Rebuild` **0회**. 매 프레임 바뀌는 경로는 Rebuild와 재생을 합쳐 한 프레임 6회 | `PathAllocationTests`가 상한으로 고정 |
| 이벤트 위치 | 이동은 이벤트 위치에서 멈춰 이벤트를 실행한 뒤 남은 시간으로 이어지므로, Pause 이벤트는 **정확히 그 위치**에서 멈춤 | `PathPlaybackTests` (두 이동 방식) |
| 콜백 | 상태·완료·이벤트 알림은 일으킨 작업이 끝난 뒤 순서대로 전달. 콜백 안에서 모든 명령을 불러도 진행 중인 재생이 깨지지 않음 | 테스트마다 열린 작업과 남은 알림이 없는지 확인 |
| 경로 편집 | 제어점만 움직이면 재생이 새 모양 위에서 **이어지고**, 이동 설정·이벤트·구간 구성이 바뀌면 멈춤 | 모양 변경과 설정 변경을 다른 버전 번호(`Revision`, 정의 리비전)로 구분 |
| 곡선 | centripetal Catmull–Rom은 제어점 간격이 고르지 않아도 넘치지 않음. 스플라인은 500샘플에서 속도 편차 1% 미만 | `PathGeometryTests` |
| 검증 | 테스트 **324개 통과**. 샘플 씬이 오류와 빠진 참조 없이 재생되는지 포함 | 2026-12-09, `Tools/run-transformpath-tests.sh` |

## 문제와 접근

**문제:** 경로를 따라 움직이는 오브젝트가 많고 그 위에 멈춤·속도 변경·지연 재개 같은 연출과 줄 서기가 겹치면, 오브젝트마다 Coroutine이나 Tween으로 짠 코드는 상태가 여러 곳에 흩어지고, 콜백 안에서 다른 명령을 부를 때 순서가 깨집니다. Editor에서 경로를 고쳤을 때 재생 중인 오브젝트가 이어 가야 할지 멈춰야 할지도 정해야 합니다.

**접근:** 경로 데이터, 재생, 줄 서기의 상태 주인을 하나씩 두고, 한 Driver가 매 프레임 정해진 순서로 진행합니다.

1. **게시:** Provider(`PathData`, `MultiPathData`, `PathShapeProvider`)가 기하와 이벤트를 검증해 한 번에 게시합니다. 무엇이든 바뀌면 `Revision`을, 이동 설정·이벤트·구간 구성이 바뀌면 정의 리비전도 올립니다.
2. **Route:** Single, Sequence, Shape, Aggregate 재생은 모두 구간 배열 하나(`PathRoute`)로 표현되므로 재생 코드는 Provider 종류를 가리지 않습니다.
3. **재생:** `PathPlayback`이 상태 머신·이동·구간 전환을, `PathEventEffects`가 값 보간과 지연 이벤트를 맡습니다. `PathFollower`는 결과를 Transform에 적용합니다.
4. **프레임:** `PathRuntimeDriver`가 효과 → Queue → 이동 순서로 한 프레임을 실행합니다. Queue 단계에서 `QueuedPathManager`가 멤버를 진행률로 정렬해 앞 멤버와의 거리, 대기, 속도 배율을 계산하고, `PathQueueMember`가 그 결과를 완화해 Follower의 이동을 제한합니다.
5. **콜백:** `PathExecutionBoundary`가 알림을 모았다가 가장 바깥 작업이 끝난 뒤 선입선출로 전달합니다.

### 한계

- Queue는 같은 경로 위의 진행 거리만 봅니다. Loop 이음매의 간격, 물리 충돌, 교차 경로 회피는 처리하지 않습니다.
- 스플라인은 매개변수로 샘플링하므로 샘플 수가 적으면 구간마다 속도가 달라집니다.
- 균일 Catmull–Rom(`SplineInterpolating`)은 제어점 간격이 크게 다르면 구간 끝을 넘었다가 되돌아옵니다. 이때는 centripetal을 씁니다.
- 기하가 바뀐 Rebuild는 발행물을 새로 만들므로 할당합니다(500샘플 경로에서 배열 약 8 KB). 경로를 매 프레임 바꾸는 장면은 이를 감안합니다.

## 설계 결정

| 결정 | 이유 |
| --- | --- |
| 상태 주인은 하나: 재생은 `PathPlayback`, 줄은 `QueuedPathManager`, 경로는 Provider | 다른 타입은 읽기만 하고 사본을 두지 않으므로 같은 상태가 두 곳에서 어긋나지 않습니다 |
| 변경 판정은 Provider가 한 번, 소비자는 리비전 두 개만 비교 | "기하 변경은 이어지고 정의 변경은 멈춤"을 소비자마다 다시 판단하지 않습니다. 아무것도 바뀌지 않은 Rebuild는 할당하지 않습니다 |
| Tween 대신 프레임 Driver 하나 (효과 → Queue → 이동) | Queue가 같은 프레임의 진행률로 모든 멤버의 간격을 정한 뒤 이동하므로 결과가 컴포넌트의 Update 순서에 기대지 않고, 그 프레임에 등록하거나 바뀐 재생은 다음 프레임부터 실행합니다 |
| 콜백은 작업이 끝난 뒤 순서대로 | 핸들러 안에서 `Play`, `Stop`, `Seek`를 불러도 진행 중인 재생이 반쯤 바뀐 상태를 보지 않습니다. 콜백의 예외는 기록만 하고 다른 대상은 계속 실행합니다 |
| 순수 계산과 Unity 연결을 분리 | `PathPolyline`, `PathRoute`, `PathPlayback`, `PathEventEffects`, Queue 계산은 MonoBehaviour에 기대지 않아 EditMode 테스트로 검증합니다. 컴포넌트는 직렬화, 생명주기, Transform 적용만 맡습니다 |
| 확장 지점은 두 곳: `PathShapeProvider`, `PathQueueSpacingPolicy` | 사용자 정의 경로와 Queue 간격만 상속으로 바꾸고, 나머지 내부 계약은 봉인합니다. 샘플은 공개 API만으로 원 모양과 간격 정책을 만들어 이를 컴파일로 보입니다 |

## 시작하기

1. 샘플 씬을 실행해 Normal, Multi, Queue, Shape 레인을 확인합니다. 조작법은 화면의 Overview Board에 나옵니다. macOS 입력 소스가 한글이면 샘플의 글자 키가 동작하지 않습니다.
2. GameObject에 `PathData`를 추가하고 Inspector의 **Create Path Points**로 제어점을 2개 이상 만듭니다.
3. Movement에서 Duration이나 Speed(`0.001..9999`)를 지정합니다. Play Mode에서 `PathData`는 Awake에서 스스로 빌드합니다.
4. 이동할 GameObject에 `PathFollower`를 추가하고 재생을 시작합니다. 코드 없이 시작하려면 Inspector의 **Play On Start**를 켜고 Provider(`PathData`, `MultiPathData`, `PathShapeProvider`)를 지정합니다.

```csharp
using Common.TransformPath;
using UnityEngine;

public sealed class TransformPathReadmeExample : MonoBehaviour
{
    [SerializeField] private PathData _path = null;
    [SerializeField] private PathFollower _follower = null;

    private void Start()
    {
        if (!_path.IsReady)
        {
            Debug.LogError("Check the PathData control points and movement settings.", _path);
            return;
        }

        _follower.Play(PathPlaybackRequest.Single(_path));
    }
}
```

## 핵심 규칙

처음 쓸 때 알아 둘 규칙입니다. API 표는 [Usage.md](Docs/Usage.md), 예외 종류와 경계 사례는 [TechnicalNotes](Docs/TechnicalNotes.md)에 있습니다.

- **경로를 바꾸면 다시 빌드합니다.** 런타임에 제어점이나 `PathEventSettingSO`를 바꾼 뒤에는 `path.Rebuild()`를 호출합니다. `MovementSettings`, `CurveType`, `SegmentCount` 속성은 한 번이라도 빌드된 경로라면 바꿀 때 스스로 다시 빌드합니다.
- **재생 명령은 바뀌었는지를 `bool`로 돌려주고, 조건을 어기면 아무것도 바꾸지 않고 던집니다.** 이동 값은 `0.001..9999`이고 진행률은 `0..1`로 고정합니다.
- **Pause에는 주인이 있습니다.** `PathFollower.Pause()`로 멈춘 재생은 `Resume()`으로만 풀리고, 이벤트의 Resume은 이벤트가 멈춘 재생만 깨웁니다.
- **새 재생은 `PlaybackId`로 구분합니다.** 움직이는 Follower에 다시 `Play`하면 상태가 `Moving` 그대로라 `StateChanged`도, 바뀐 재생의 `Completed`도 오지 않습니다.

## 사용법 요약

- **재생:** `PathPlaybackRequest`의 `Single`, `Sequence`, `Shape`, `Aggregate`, `Own`으로 요청을 만들고 `.StartingAt(0..1)`로 시작 위치를 정합니다. `Play`, `Stop`, `Pause`, `Resume`, `Seek`, `SetSpeed`, `SetDuration`, `TriggerEvent`로 제어합니다. → [재생 API](Docs/Usage.md#재생-api)
- **사용자 정의 경로:** `PathShapeProvider`를 상속해 `TryPrepare`와 `Evaluate`(arc-length 위치) 두 메서드만 구현합니다. → [사용자 정의 경로](Docs/Usage.md#사용자-정의-경로)
- **Queue:** `member.StartQueuedPlayback(manager, request)`로 줄에 넣고, `Hold`, `Leave`, `StartFreePlayback`으로 대기·이탈합니다. 간격은 `PathQueueSpacingPolicy`로 멤버마다 정할 수 있습니다. → [Queue](Docs/Usage.md#queue)
- **이벤트:** 이벤트 에셋(`PathEventSettingSO`)이 Lifecycle(Pause/Resume), 속도·Duration 변경과 보간, 지연 이벤트를 담고, 이름 알림은 `IPathEventReceiver`나 `EventReached`로 받습니다. → [이벤트](Docs/Usage.md#이벤트)

## 화면

**경로:** 왼쪽은 `Linear`, 오른쪽은 `SplineApproximating` 경로를 끝 부근으로 Seek한 화면입니다.

<p align="center">
  <img src="Docs/Images/feature-path-linear.png" alt="Linear 경로 재생 화면" width="48%">
  <img src="Docs/Images/feature-playback-seek.png" alt="SplineApproximating 경로에서 끝 부근으로 Seek한 화면" width="48%">
</p>

**Queue:** 왼쪽은 간격 정책으로 선두 바로 뒤만 두 배 떨어져 이동하는 줄, 오른쪽은 선두를 막아(BLOCK LEADER) 뒤 멤버가 간격을 두고 기다리는 모습입니다.

<p align="center">
  <img src="Docs/Images/feature-queue-running.png" alt="Queue 레인이 간격을 유지하며 이동하고 선두 바로 뒤만 간격 정책으로 두 배 떨어진 화면" width="48%">
  <img src="Docs/Images/feature-queue-blocked.png" alt="BLOCK LEADER로 선두를 막아 뒤따르는 Agent가 간격을 두고 대기하는 화면" width="48%">
</p>

**이벤트:** Pause 이벤트 위치에서 멈춘 뒤, 지연된 Resume 이벤트로 다시 움직입니다.

<p align="center">
  <img src="Docs/Images/feature-path-events.png" alt="Pause 이벤트에서 멈춘 화면" width="48%">
  <img src="Docs/Images/feature-path-events-resumed.png" alt="지연 뒤 Resume으로 다시 이동하는 화면" width="48%">
</p>

**연결 경로:** `MultiPathData`가 여러 `PathData`를 구간별 이동 설정과 함께 잇고, 전체와 구간 진행률을 각각 Seek합니다.

<p align="center">
  <img src="Docs/Images/feature-multipath-sequence.png" alt="MultiPath 구간 재생 화면" width="48%">
  <img src="Docs/Images/feature-multipath-seek.png" alt="MultiPath Seek 화면" width="48%">
</p>

**Editor 작성:** Scene View의 제어점 편집과 `MultiPathData` 연결점 편집입니다. 도구 목록은 [Usage.md](Docs/Usage.md#editor-작성-도구)에 있습니다.

<p align="center">
  <img src="Docs/Images/feature-editor-authoring.png" alt="Scene View의 경로 작성 화면" width="48%">
  <img src="Docs/Images/feature-editor-multipath.png" alt="Scene View의 MultiPath 연결점 편집 화면" width="48%">
</p>

## 테스트

`Window > General > Test Runner`의 EditMode에서 `Common.TransformPath.Tests`를 실행합니다(324개). `PathPlayModeTests`는 실제 Play Mode에 들어가므로 Enter Play Mode Options의 도메인·씬 다시 불러오기가 꺼져 있어야 합니다(이 프로젝트의 설정).

- 테스트마다 알림 순서 큐를 새로 쓰고, 끝날 때 열린 작업이나 전달되지 않은 알림이 남으면 실패합니다.
- `Tools/run-transformpath-tests.sh`가 작업 폴더의 스냅샷에서 batchmode로 돌리므로 열어 둔 Editor를 닫지 않아도 됩니다. 이름(정규식)을 주면 맞는 테스트만 돌립니다(macOS, Windows의 Git Bash).

세부는 TechnicalNotes의 [검증](Docs/TechnicalNotes.md#검증)에 있습니다.

## 다른 프로젝트로 옮기기

- `Assets/_TransformPath/Script/` 폴더를 `.meta`와 함께 복사합니다. 시스템(`Common.TransformPath`)과 에디터(`Common.TransformPath.Editor`) 어셈블리가 들어 있습니다.
- 추가 패키지는 필요 없습니다. CharacterController를 쓰므로 기본 Physics 모듈이 켜져 있어야 합니다. Unity 2023.2.20f1 빈 프로젝트(기본 모듈만)에 `Script/`만 복사해 두 어셈블리가 경고와 오류 없이 컴파일되는 것을 확인했습니다.
- `Samples/`(UGUI 필요, 키 입력에 Input Manager를 쓰므로 **Active Input Handling**이 Input Manager나 Both여야 함)와 `Dev/`(테스트)는 옮기지 않아도 됩니다. 문서가 필요하면 이 README와 `Docs/`를 함께 옮깁니다.

## 구조

<img src="Docs/Images/transformpath-frame.png" alt="TransformPath 재생 시작부터 완료까지의 프레임 흐름" width="55%">

<img src="Docs/Images/transformpath-structure.png" alt="TransformPath 주요 타입의 구조" width="100%">

<sub>PlantUML 원본: [Docs/transformpath-frame.puml](Docs/transformpath-frame.puml)(프레임), [Docs/transformpath-structure.puml](Docs/transformpath-structure.puml)(구조), [Docs/transformpath-queue.puml](Docs/transformpath-queue.puml)(Queue).</sub>

```
_TransformPath/
  Script/
    Core/         공개 계약, 상수, 요청, 이동 설정, 이벤트 정의
    Geometry/     곡선 샘플링과 PathPolyline
    Providers/    PathData, MultiPathData, PathShapeProvider, 이벤트 에셋
    Playback/     PathFollower, PathPlayback, 커서, Route, 이벤트 효과
    Queue/        QueuedPathManager, PathQueueMember, 간격 계산과 정책
    Execution/    PathRuntimeDriver, PathExecutionBoundary, 신호
    Components/   PathDataLineRenderer
    Sync/         연결점 그룹 동기화 데이터
    Utilities/    값 검증, 정렬, 설정 오류 보고
    Editor/       Inspector, 연결점 편집, Scene View 미리보기   Common.TransformPath.Editor
  Samples/        샘플 씬, 레인 컨트롤러, UI                   Common.TransformPath.Samples
  Dev/Tests/      EditMode 테스트                              Common.TransformPath.Tests
  Docs/           Usage, TechnicalNotes, PlantUML, 이미지
```

처음 읽는다면 다음 순서를 권합니다.

1. `Providers/PathProviderBehaviour.cs`: 빌드, 변경 판정, 두 리비전
2. `Playback/PathRoute.cs`: 모든 재생을 표현하는 구간 배열
3. `Playback/PathPlayback.cs`: 상태 머신, 이동 루프, 구간 전환
4. `Execution/PathRuntimeDriver.cs`: 효과 → Queue → 이동의 프레임 순서
5. `Queue/PathQueueCoordinator.cs`: 줄 정렬과 간격·대기 계산
6. `Execution/PathExecutionBoundary.cs`: 작업이 끝난 뒤의 콜백 전달

코드 메시지(예외, 로그, Inspector 문구·Tooltip·Header·HelpBox, XML·코드 주석, 샘플 화면 문구)는 모두 영어이고, README, Usage, TechnicalNotes 본문은 한국어입니다.
