# TransformPath

Transform 제어점, Vector3 좌표, 코드로 그린 모양(`PathShapeProvider`)으로 경로를 만들고 단일 경로, 연결 경로, Queue 이동을 재생하는 시스템입니다. 네임스페이스는 `Common.TransformPath`입니다.

| 항목 | 내용 |
| --- | --- |
| 개발 | 유원석 (You Won Sock) · [GitHub](https://github.com/youwonsock) |
| 환경 | Unity 2023.2.20f1, C# (샘플 표시는 URP, UGUI) |
| 곡선 | `Linear`(제어점이 꼭짓점), `SplineApproximating` (B-Spline), `SplineInterpolating` (Catmull–Rom), `SplineInterpolatingCentripetal` (centripetal Catmull–Rom. 제어점 간격이 고르지 않아도 넘치지 않음) |
| 이동 방식 | `TimeBased`: Duration과 TimeCurve · `SpeedBased`: 거리와 속도 |
| 예제 | `Samples/Scenes/TransformPathSample.unity`, `Samples/Prefabs/TransformPathShowcase.prefab` |

구현 세부는 [TechnicalNotes.md](Docs/TechnicalNotes.md)에 있습니다. 코드 메시지(예외, 로그, Inspector 문구·Tooltip·Header·HelpBox, XML·코드 주석, 샘플 화면 문구)는 모두 영어입니다. README와 TechnicalNotes 본문은 한국어이고, 인용하는 UI·로그 문구는 영어 원문 그대로 적습니다.

## 다른 프로젝트로 옮기기

- `Assets/_TransformPath/Script/` 폴더를 `.meta`와 함께 복사합니다. 시스템(`Common.TransformPath`)과 에디터(`Common.TransformPath.Editor`) 어셈블리가 들어 있습니다.
- 추가 패키지는 필요 없습니다. CharacterController를 쓰므로 기본 Physics 모듈이 켜져 있어야 합니다. Unity 2023.2.20f1 빈 프로젝트(기본 모듈만)에 `Script/`만 복사해 두 어셈블리가 경고와 오류 없이 컴파일되는 것을 확인했습니다.
- `Samples/`(샘플 씬·스크립트·이벤트 에셋. UGUI가 필요하고, 키 입력에 Input Manager를 쓰므로 **Active Input Handling**이 Input Manager나 Both여야 함)와 `Dev/`(테스트)는 옮기지 않아도 됩니다. 문서가 필요하면 이 README와 `Docs/`를 함께 옮깁니다.

## 시작하기

1. 샘플 씬을 실행해 Normal, Multi, Queue, Shape 레인을 확인합니다. macOS 입력 소스가 한글이면 샘플의 글자 키가 동작하지 않습니다.
2. GameObject에 `PathData`를 추가하고 Inspector의 **Create Path Points**로 제어점을 2개 이상 만듭니다.
3. Movement에서 Duration이나 Speed(`0.001..9999`)를 지정합니다. Play Mode에서 `PathData`는 Awake에서 스스로 빌드합니다.
4. 이동할 GameObject에 `PathFollower`를 추가하고 재생을 시작합니다. 코드 없이 시작하려면 Inspector의 **Play On Start**를 켜고 Provider(`PathData`, `MultiPathData`, `PathShapeProvider`)를 지정합니다. Start에서 Provider 자체의 이동 설정으로 재생하며, 같은 오브젝트의 `PathQueueMember`가 Manager를 쓰면(Inspector에 지정했거나 부모에 있으면) 경고를 남기고 건너뜁니다(`StartQueuedPlayback`으로 시작합니다).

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

## 구조

<img src="Docs/Images/transformpath-frame.png" alt="TransformPath 재생 시작부터 완료까지의 프레임 흐름" width="55%">

<img src="Docs/Images/transformpath-structure.png" alt="TransformPath 주요 타입의 구조" width="100%">

- **Provider** (`PathData`, `MultiPathData`, `PathShapeProvider`)는 검증한 기하와 이벤트를 한 번에 발행합니다. 무엇이든 바뀌면 `Revision`을 올리고, 이동 설정·이벤트·구간 구성이 바뀌면 내부 정의 리비전도 올립니다. 재생은 기하 변경에는 이어지고 정의 변경에는 멈춥니다.
- **PathFollower**는 Transform에 위치를 적용하고, 재생은 내부의 `PathPlayback`, 이벤트 효과는 `PathEventEffects`가 맡습니다. Single, Sequence, Shape, Aggregate 재생은 모두 구간 배열 하나(`PathRoute`)로 표현됩니다.
- **QueuedPathManager**가 매 프레임 멤버를 정렬해 간격을 계산하고, **PathQueueMember**가 그 결과를 완화해 Follower의 이동을 제한합니다.
- **PathRuntimeDriver**가 효과 → Queue → 이동 순서로 한 프레임을 실행하고, **PathExecutionBoundary**가 콜백 시점을 정합니다.

## 핵심 규칙

처음 쓸 때 알아 둘 규칙입니다. 예외 종류와 경계 사례는 [TechnicalNotes](Docs/TechnicalNotes.md)에 있습니다.

- **경로를 바꾸면 다시 빌드합니다.** 런타임에 제어점이나 `PathEventSettingSO`를 바꾼 뒤에는 `path.Rebuild()`를 호출합니다. `MovementSettings`, `CurveType`, `SegmentCount` 속성은 한 번이라도 빌드된 경로라면 바꿀 때 스스로 다시 빌드합니다. 아무것도 바뀌지 않은 `Rebuild`는 할당하지 않습니다.
- **기하 변경에는 이어지고 정의 변경에는 멈춥니다.** 제어점만 움직였으면 재생이 새 모양 위에서 이어집니다. 이동 설정·이벤트·구간 구성이 바뀌면 그 경로의 재생이 멈춥니다. 꺼져 있는 속도·Duration 변경의 값만 고친 것은 바뀐 것으로 보지 않습니다.
- **재생 명령은 바뀌었는지를 `bool`로 돌려주고, 조건을 어기면 아무것도 바꾸지 않고 던집니다.** `PathFollower`의 명령 가운데 `TriggerEvent`만 반환값이 없습니다(Queue의 `Hold`, `ReleaseHold`, `Leave`, `ConfigureRoute`도 반환값이 없습니다). 이동 값은 `0.001..9999`이고 진행률은 `0..1`로 고정합니다.
- **콜백은 작업이 끝난 뒤에 옵니다.** `StateChanged`, `SegmentChanged`, `Completed`, `EventReached`, Queue 알림, 이벤트 수신기는 그것을 일으킨 작업이 끝난 뒤 순서대로 호출됩니다. 콜백 안에서 모든 명령을 쓸 수 있고, 콜백의 예외는 Console에 기록만 됩니다.
- **Pause에는 주인이 있습니다.** `PathFollower.Pause()`로 멈춘 재생은 `Resume()`으로만 풀리고, 이벤트의 Resume은 이벤트가 멈춘 재생만 깨웁니다.
- **새 재생은 `PlaybackId`로 구분합니다.** 움직이는 Follower에 다시 `Play`하면 상태가 `Moving` 그대로라 `StateChanged`도, 바뀐 재생의 `Completed`도 오지 않습니다.

## 재생 API

| 요청 | 이동 설정 |
| --- | --- |
| `PathPlaybackRequest.Single(pathData, loop)` | 경로의 설정 |
| `PathPlaybackRequest.Sequence(multiPathData, loop)` | 구간별 설정 |
| `PathPlaybackRequest.Shape(shape, loop)` | 모양의 설정 |
| `PathPlaybackRequest.Aggregate(provider, settings, loop)` | 지정한 설정으로 Provider 전체를 한 경로처럼. `PathData`의 이벤트는 실행하고 `MultiPathData`와 모양은 이벤트 없이 |
| `PathPlaybackRequest.Own(provider, loop)` | Provider 자신의 설정(위 세 가지와 같음). `CurrentProvider`나 `RouteProvider`처럼 기반 타입으로 받은 Provider를 타입을 가리지 않고 재생할 때 |

요청은 `Provider`, `Loop`, `StartProgress`로 읽을 수 있습니다. 어느 요청이든 `.StartingAt(0..1)`을 붙이면 처음이 아니라 전체 진행률의 그 위치에서 시작합니다(예: `PathPlaybackRequest.Single(path).StartingAt(0.3f)`). `Play` 뒤에 `Seek`한 것과 같되 한 번의 시작입니다.

| 명령 | 내용 |
| --- | --- |
| `Play`, `Stop`, `Pause`, `Resume` | `Play`는 준비된 Provider와 켜진 Follower가 필요 |
| `Seek(0..1)`, `SeekSegment(index, local)` | 그 위치와 그 이전의 이벤트는 실행하지 않음. `SeekSegment`는 Sequence 전용 |
| `SetSpeed(value)`, `SetDuration(value)` | 현재 구간의 이동 방식과 맞을 때. 같은 채널의 이벤트 값 보간을 취소 |
| `TriggerEvent(setting)` | 이벤트 에셋을 지금 실행 |
| `CancelEventEffects()` | 이벤트가 남긴 값 보간과 지연 이벤트를 취소 |

상태는 `State`, `Progress`(전체), `SegmentProgress`, `SegmentIndex`, `PlaybackId`로 읽습니다. 명령별 예외와 Seek의 세부 규칙은 TechnicalNotes의 [명령과 예외](Docs/TechnicalNotes.md#명령과-예외), [Seek](Docs/TechnicalNotes.md#seek)에 있습니다.

| 조회와 설정 | 내용 |
| --- | --- |
| `PathFollower` | `IsMoving`, `CurrentProvider`, `MoveType`, `Speed`, `Duration`, `HasPendingEventEffects`(값 보간이나 지연 이벤트가 남았는지), `RotateToPathDirection`(지속 회전), `AlignRotationToPathDirection(axes)`(일회 정렬). `Speed`와 `Duration`은 현재 `MoveType`의 것만 의미가 있음 |
| `PathData` | `CurveType`, `SegmentCount`(곡선을 샘플링하는 칸 수), `MovementSettings`, `SetPathPoints`, `SetControlPoints`, `CopyControlPoints`, `SamplePointCount`, `GetSamplePoint`, `AuthoringEventCount`, `GetAuthoringEvent`, `SortPathEventsByNormalizedTime`, `MaxEventNormalizedTime`, `ClampPathEventNormalizedTime` |
| `MultiPathData` | `SegmentCount`(빌드된 구간 수. 준비 전에는 던짐), `GetSegmentPath`, `GetSegmentMovement`, `GetSegmentStartDistance`, `GetSegmentLength`, `SetSegments`, `AuthoringSegmentCount`, `GetAuthoringSegment` |
| `PathDataLineRenderer` | `Provider`(코드로 경로를 주거나 바꿈), `Init`, `Release`, `IsInitialized`, `Refresh`, `SetVisible`. Provider(`PathData`, `MultiPathData`, `PathShapeProvider`)의 선을 LineRenderer로 그리고, 경로가 바뀌면 다시 그림. 모양은 **Shape Steps**(기본 128)칸으로 그림. 컴포넌트를 다시 켜면 **Show On Enable** 설정대로 보이거나 숨음 |
| `PathShapeProvider` | `MovementSettings`. 하위 클래스가 `TryPrepare`, `Evaluate`를 구현 |
| `PathMovementSettings` | `PathMovementSettings.Time(duration, curve)`, `PathMovementSettings.Speed(speed)`로 만듦. `MoveType`, `Value`(Duration 또는 Speed), `CopyTimeCurve()` |
| `PathSegmentAuthoring` | `SetSegments`에 넘기는 구간. `new PathSegmentAuthoring(path, preservePreviousSpeed)`는 경로 자신의 이동, `new PathSegmentAuthoring(path, movement, preservePreviousSpeed)`는 이 구간만의 이동(Override). `Path`, `MovementSource`, `PreservePreviousSpeed` |
| 공통 (`PathData`, `MultiPathData`, `PathShapeProvider`) | `IsReady`, `PathLength`, `Revision`, `PathChanged`, `Rebuild()`, `Sample(progress)` |

`SetControlPoints(positions)`는 Transform 목록 대신 월드 좌표로 경로를 만듭니다. 좌표는 직렬화하지 않으며, `SetPathPoints`를 부르면 Transform 목록으로 돌아갑니다. 점이 없는 `PathData`는 점을 받을 때 빌드하므로, 런타임에 점을 받는 경로를 `MultiPathData`의 구간이나 Queue의 Route로 미리 지정해 둘 수 있습니다.

## 사용자 정의 경로

`PathShapeProvider`를 상속하면 제어점 대신 코드로 경로를 그립니다. 이동 설정(Mode, Speed·Duration, Time Curve)은 Inspector에서 정하고, 하위 클래스는 두 메서드만 구현합니다.

- `TryPrepare(out length, out shapeChanged, out error)`: 현재 설정으로 모양을 계산해 `Evaluate`가 쓸 값을 보관하고, 길이(유한한 양수)와 이전 빌드에서 모양이 바뀌었는지 알립니다.
- `Evaluate(distance)`: 0..길이의 arc-length 위치. `TryPrepare`가 보관한 값만 읽고, 0..길이의 어느 거리에서도 던지지 않아야 합니다.

지킬 것은 네 가지입니다.

- 모양이 읽는 값을 바꾼 뒤에는 `Rebuild()`를 호출합니다. Play Mode에서는 Awake에서 스스로 빌드합니다.
- 거리는 arc length여야 합니다. 아니면 속도가 고르지 않습니다.
- `Awake`나 `OnDestroy`를 선언할 때는 override해서 base를 부릅니다.
- `shapeChanged`는 보관한 값과 정확히 비교해 정합니다. `Vector3`의 `==`처럼 작은 차이를 같다고 보는 비교를 쓰면, 보관한 값은 바뀌는데 변경은 알리지 않게 됩니다.

`Evaluate`가 던질 때의 동작은 TechnicalNotes의 [경로와 재생](Docs/TechnicalNotes.md#경로와-재생)에 있는 `PathShapeProvider` 항목에 적었습니다. 샘플의 Shape 레인은 공개 API만으로 만든 원 `TransformPathCircleShape`를 `PathFollower`의 **Play On Start** 설정만으로 시작합니다(RESET은 코드로 다시 재생합니다).

## Queue

```csharp
_member.StartQueuedPlayback(_manager, PathPlaybackRequest.Single(_path));
```

- **멤버:** `PathQueueMember`는 `PathFollower`와 같은 GameObject에 하나만 두고 그 Follower만 씁니다. 멤버와 Follower가 켜져 있을 때만 참여합니다.
- **경로:** 멤버와 Manager는 같은 Provider 인스턴스를 씁니다. Manager의 **Route Provider Object**에 미리 지정하거나, 첫 시작의 요청이 정합니다.
- **Manager:** `StartQueuedPlayback(request)`는 멤버의 **Manager**, 비어 있으면 그때 부모에 있는 Manager로 시작합니다.
- **멈출 지점:** 세 번째 인자로 최대 진행률을 지정하면 그 지점에서 멈추며 완료되지 않습니다.
- **재생 제어:** Pause, Seek, Stop은 `member.Follower`로 합니다.
- **다루지 않는 것:** Queue는 같은 경로 위의 진행 거리만 봅니다. Loop 이음매의 간격, 물리 충돌, 교차 경로 회피는 처리하지 않습니다.

| 명령 | 의미 |
| --- | --- |
| `StartFreePlayback(request)` | Queue를 떠나 일반 재생 |
| `Hold`, `ReleaseHold` | Queue에 남은 채 대기, 해제 |
| `Leave` | 재생을 유지하고 Queue만 떠남 |
| `Follower.Pause`, `Follower.Resume` | 멈춘 멤버도 줄에 남아 뒤 멤버를 막음(`Blocked`를 보냄) |

| 조회와 설정 | 내용 |
| --- | --- |
| `PathQueueMember` | `Follower`, `Manager`, `ActiveManager`(참여 중인 Manager), `IsInQueue`, `IsBlocked`, `IsHeld`, `CurrentSpeedMultiplier`, `ActorSpacing`, `UseManagerSpacing`, `EnableGradualSlowdown`, `EnableOvertakeProtection` |
| `QueuedPathManager` | `IsInitialized`, `ConfigureRoute(provider)`, `RouteProvider`, `RouteRevision`, `MemberCount`, `GetMember(index)`(앞에서부터), `TryGetMemberStatus`, `DefaultSpacing`, `SpacingPolicy`, `EnableGradualSlowdown`, `SlowdownRange`(간격 너머 감속 거리), `MinSpeedMultiplier` |
| `PathQueueStatus` | `TryGetMemberStatus`가 주는 그 프레임의 계산 결과. `Ahead`(앞 멤버), `DistanceToAhead`, `Spacing`(정책을 거친 간격), `IsBlocked`, `SpeedMultiplier`, `MaxProgress` |

**알림:** `Blocked`·`Resumed`·`SpeedChanged`로 대기 상태를, `QueueInvalidated`로 경로 무효와 Manager 해제를 알립니다. 멤버가 어떤 이유로 언제 빠지는지는 TechnicalNotes의 [Queue](Docs/TechnicalNotes.md#queue)에 있습니다.

**간격 정책:** `PathQueueSpacingPolicy`(ScriptableObject)를 상속해 `GetSpacing(member, ahead, resolvedSpacing)`을 구현하고 Manager의 **Spacing Policy**에 지정하면, 멤버마다 앞 멤버와의 간격을 정합니다. 유한한 0 이상의 값을 돌려주고, 그 안에서 줄을 바꾸는 명령(`Leave`, `StartQueuedPlayback` 등)은 부르지 않습니다. 샘플의 Queue 레인은 `TransformPathGapPolicy` 에셋(`Samples/Settings/Queue/TransformPathLeaderGap.asset`)으로 선두 바로 뒤의 간격만 두 배로 넓힙니다.

<p align="center">
  <img src="Docs/Images/feature-queue-running.png" alt="Queue 레인이 간격을 유지하며 이동하고 선두 바로 뒤만 간격 정책으로 두 배 떨어진 화면" width="48%">
  <img src="Docs/Images/feature-queue-blocked.png" alt="BLOCK LEADER로 선두를 막아 뒤따르는 Agent가 간격을 두고 대기하는 화면" width="48%">
</p>

## 이벤트

`PathData`의 이벤트(`0..0.995` 위치)는 빌드 때 복사되어 위치순으로 실행됩니다. 이벤트 에셋(`PathEventSettingSO`)은 다음을 담습니다.

- **Lifecycle**: `Pause`는 재생을 멈추고, `Resume`은 이벤트가 멈춘 재생을 재개합니다.
- **속도 변경, Duration 변경**: 현재 구간이 SpeedBased면 속도 변경만, TimeBased면 Duration 변경만 적용합니다. 보간 시간과 곡선을 지정할 수 있습니다.
- **지연 이벤트**: 게임 시간으로 지연한 뒤 다른 이벤트 에셋을 실행합니다. Pause 뒤 자동 재개는 지연된 Resume 이벤트로 만듭니다. Lifecycle, 값 변경, 지연 이벤트 가운데 하나라도 가진 새 이벤트는 앞 이벤트가 남긴 지연 이벤트를 취소하고, 이름만 알리는 이벤트는 취소하지 않습니다.

이벤트는 자기 위치에서 실행됩니다. 이동은 그 위치에서 멈춰 이벤트를 실행한 뒤 남은 시간으로 이어지므로, Pause 이벤트는 정확히 그 위치에서 멈추고 값 변경은 그 지점부터 적용됩니다. 같은 위치의 이벤트는 작성 순서대로 실행합니다.

이름 알림은 `IPathEventReceiver`를 `PathFollower`의 **Event Receiver**에 연결하거나 `EventReached`를 구독해 받습니다. 취소와 보간의 세부 규칙은 TechnicalNotes의 [이벤트](Docs/TechnicalNotes.md#이벤트)에 있습니다.

<p align="center">
  <img src="Docs/Images/feature-path-events.png" alt="Pause 이벤트에서 멈춘 화면" width="48%">
  <img src="Docs/Images/feature-path-events-resumed.png" alt="지연 뒤 Resume으로 다시 이동하는 화면" width="48%">
</p>

## 기능

**경로:** 왼쪽은 `Linear`, 오른쪽은 `SplineApproximating` 경로를 끝 부근으로 Seek한 화면입니다.

<p align="center">
  <img src="Docs/Images/feature-path-linear.png" alt="Linear 경로 재생 화면" width="48%">
  <img src="Docs/Images/feature-playback-seek.png" alt="SplineApproximating 경로에서 끝 부근으로 Seek한 화면" width="48%">
</p>

**연결 경로:** `MultiPathData`가 여러 `PathData`를 구간별 이동 설정과 함께 잇습니다. 전체와 구간 진행률을 각각 Seek할 수 있습니다.

<p align="center">
  <img src="Docs/Images/feature-multipath-sequence.png" alt="MultiPath 구간 재생 화면" width="48%">
  <img src="Docs/Images/feature-multipath-seek.png" alt="MultiPath Seek 화면" width="48%">
</p>

**Editor 작성:** 제어점은 Scene View에서, 이벤트는 Inspector에서 편집합니다.

- **연결점과 그룹 동기화:** 움직인 점을 따라 이어진 점을 옮깁니다. Undo/Redo를 지원하고 Prefab Mode에서도 동작하며, 씬이나 Prefab을 여는 것만으로는 점을 옮기지 않습니다.
- **Snap to Ground:** 경로가 있는 씬의 콜라이더에 점을 붙입니다(Trigger 제외).
- **Refresh Path Points from Children:** 이름이 `PathPoint`로 시작하는 자손을 점으로 씁니다.
- **Apply Drawing Sizes To All Paths**, **Assign Distinct Path Colors:** `MultiPathData` Inspector에서 구간 경로의 미리보기 모양을 맞춥니다.
- **모양 미리보기:** `PathShapeProvider`는 샘플한 모양을 Scene View에 그립니다(오른쪽 화면 가장자리의 원).

각 도구의 세부 규칙은 TechnicalNotes의 [Editor](Docs/TechnicalNotes.md#editor)에 있습니다.

<p align="center">
  <img src="Docs/Images/feature-editor-authoring.png" alt="Scene View의 경로 작성 화면" width="48%">
  <img src="Docs/Images/feature-editor-multipath.png" alt="Scene View의 MultiPath 연결점 편집 화면" width="48%">
</p>
