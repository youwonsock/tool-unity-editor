# TransformPath 기술 참고

[README](../README.md)와 [Usage](Usage.md)를 보완하는 구현 요약입니다. README는 결과, 설계, 빠른 시작과 핵심 규칙을, Usage는 API 표를 담고, 예외 종류와 경계 사례는 이 문서에 있습니다. 긴 항목은 규칙을 먼저 적고 경계 사례를 그 아래에 나눠 적었습니다.

## 어셈블리

| 어셈블리 | 폴더 | 내용 |
| --- | --- | --- |
| `Common.TransformPath` | `Script/` | 계약, Provider, Route, 재생, 이벤트, Queue, 실행 기반, `PathDataLineRenderer`, 그룹 동기화 데이터 |
| `Common.TransformPath.Editor` | `Script/Editor/` | Inspector, 연결점과 그룹 동기화, Scene View 미리보기 |
| `Common.TransformPath.Samples` | `Samples/Scripts/` | 샘플 씬의 컨트롤러·UI·카메라·수신기, 원 모양(`TransformPathCircleShape`)과 간격 정책(`TransformPathGapPolicy`). UGUI 참조 |
| `Common.TransformPath.Tests` | `Dev/Tests/` | EditMode 테스트. 런타임과 Inspector 도구의 규칙(`PathEditorToolTests`)을 함께 확인하므로 두 어셈블리의 내부에 접근합니다 |
| `Common.TransformPath.Tests.Fixtures` | `Dev/Tests/Fixtures/` | 테스트가 붙이는 컴포넌트(시험용 원 모양, 범위 밖 거리를 거부하는 직선 모양, 이벤트 수신기). Unity는 Editor 어셈블리의 컴포넌트를 붙이지 않으므로 런타임 어셈블리이며, `UNITY_INCLUDE_TESTS`일 때만 컴파일합니다 |

시스템과 에디터는 `Script/` 폴더 하나입니다. 샘플과 테스트는 시스템을 참조만 하고, 시스템은 이들을 모릅니다. 샘플과 테스트 고정 어셈블리에는 내부 접근을 주지 않으므로 공개 API만으로 만들어집니다. 샘플의 `TransformPathCircleShape`와 테스트 고정 어셈블리의 원은 이렇게 `PathShapeProvider`를 다른 어셈블리에서 상속할 수 있음을 컴파일로 보입니다.

`Script/` 아래 시스템 코드는 역할로 나눕니다: `Core`(계약, 상수, 이벤트 정의), `Geometry`, `Providers`, `Playback`, `Queue`, `Execution`(Driver, Boundary), `Components`, `Sync`, `Utilities`.

## 구조 규칙

1. **상태 소유자는 하나입니다.** 재생 상태는 `PathPlayback`, Queue 순서와 계산은 `QueuedPathManager`, 경로 데이터는 Provider만 바꿉니다. 다른 타입은 읽기만 하고 사본을 두지 않습니다. `PathPlayback`의 상태 머신, 이동 루프, 구간 전환은 같은 상태를 함께 바꾸므로 한 클래스에 두고, 위치에 딸린 값(구간, 진행률, Speed·Duration, 다음 이벤트)은 `PathPlaybackCursor`가, 이벤트가 하는 일은 `PathEventEffects`가 맡습니다.
2. **변경 판정은 Provider가 한 번만 합니다.** `PathProviderBehaviour.Rebuild`가 이전 게시와 비교해 `Revision`과 `DefinitionRevision`을 올리고, 소비자는 이 두 값만 비교합니다.
3. **순수 계산과 Unity 연결을 나눕니다.** `PathPolyline`, `PathRoute`, `PathPlaybackCursor`, `PathPlayback`, `PathEventEffects`, Queue 계산은 MonoBehaviour와 정적 상태(알림 순서 큐 제외)에 기대지 않아 EditMode 테스트로 검증합니다. 컴포넌트는 직렬화, 생명주기, Transform 적용만 맡습니다.
4. **검증은 경계에서 한 번만 합니다.** 공개 명령의 입력과 Provider 빌드만 검증합니다.
5. **공통 값과 헬퍼는 한 곳에 둡니다.** 상수는 `PathConstants`, 수치 검증과 곡선 복사는 `PathValueUtility`, 정렬은 `PathSortUtility`, 1회 오류 보고는 `PathConfigurationErrorReporter`입니다.
6. **인터페이스는 교체할 이유가 있을 때만 둡니다.** 공개 인터페이스는 `IPathEventReceiver` 하나입니다. `IPathProvider`는 내부 계약이며(테스트의 가짜 Provider가 씁니다), 공개 시그니처는 `PathProviderBehaviour`를 받습니다. 밖에서 경로를 더하는 지점은 추상 클래스 `PathShapeProvider` 하나이고, 내부 계약은 이 클래스가 봉인한 구현으로 채웁니다. Route 갱신과 Aggregate 구성은 Provider 종류를 확인하지 않고 이 계약과 Route의 구간만 봅니다. Aggregate가 실행할 이벤트는 Provider가 `WholeRouteEvents`로 알려 주며, `MultiPathData`와 모양에는 없습니다.
7. **확장 지점은 정해 둔 두 곳뿐입니다.** 사용자 정의 경로는 `PathShapeProvider`, Queue 간격은 `PathQueueSpacingPolicy`를 상속합니다. 그 밖의 공개 타입은 컴포넌트(`PathFollower`, `PathQueueMember`, `QueuedPathManager`, `PathData`, `MultiPathData`, `PathDataLineRenderer`, `PathWaypointSyncRegistry`), 설정과 요청(`PathPlaybackRequest`, `PathMovementSettings`, `PathEventSettingSO`, `PathEventEntry`, `PathSegmentAuthoring`, `PathWaypointSyncGroup`, `PathQueueStatus`), 수신기와 enum입니다. 기반 클래스 `PathProviderBehaviour`와 `PathRuntimeBehaviour`는 `private protected` 생성자로 다른 상속을 막고, `PathShapeProvider`만 `protected` 생성자로 상속을 엽니다. 이벤트의 런타임 복사본(`PathEventDefinition` 등)은 내부 타입이며, 바깥에서는 `PathData.GetAuthoringEvent`로 작성 데이터를 읽습니다.

## 수명 규칙

- **실행 순서:** `PathRuntimeDriver`가 매 프레임 세 단계를 실행합니다. 효과(Follower의 값 보간과 지연 이벤트) → Queue(Manager의 계산과 멤버의 제한 기록) → 이동(Follower). Driver는 단계마다 목록을 따로 두어 Follower는 효과와 이동, Manager는 Queue 단계에서만 순회합니다. 같은 단계에서는 등록 순서를 따릅니다.
- **프레임 고정:** Tick 시작에 대상, PlaybackId, 등록 버전을 복사하고 실행 직전에 다시 비교합니다. 그 프레임에 등록하거나 재생이 바뀐 대상은 다음 프레임부터 실행합니다.
- **외부 코드:** 공개 명령과 Tick은 `PathExecutionBoundary.Enter()`로 작업을 엽니다. 가장 바깥 작업이 끝나면 쌓인 리스너와 수신기를 선입선출로 호출합니다. 호출 중 생긴 알림은 큐 끝에 붙어 중첩되지 않습니다. 호출 직전에 구독 여부를 다시 확인하고, 한 번에 10만 건을 넘으면 오류를 기록하고 남은 알림을 버립니다. 알림마다 `PathSignal`(인자 0~2개)이 리스너 배열과 대기 중인 인자를 갖고, Boundary는 어떤 신호가 다음인지 순서만 담은 정적 큐 하나를 둡니다. 여러 Follower와 Queue 사이의 발행 순서를 지키려면 순서 큐가 하나여야 하기 때문입니다. 발행 시점의 리스너 배열을 함께 담으므로 발행 뒤에 구독한 리스너는 그 알림을 받지 않습니다.
- **PlaybackId:** 재생을 시작할 때마다 새로 발급하고 Seek와 Pause에서는 유지합니다. 재생이 끝나면 0입니다. 움직이는 재생을 `Play`로 바꾸면 상태가 `Moving` 그대로라 `StateChanged`도, 바뀐 재생의 `Completed`도 없고 `PlaybackId`만 바뀝니다.
- **실패 격리:** Tick 예외는 `Faults`에 모으고 `OnTickFault`로 해당 재생을 정리합니다. 다른 대상은 계속 실행하고 `PathRuntimeDriverBehaviour`가 예외를 기록합니다.
- **완료 순서:** 구간의 이벤트는 모두 끝에 닿기 전에 실행됩니다. 그 뒤 재생 효과 정리 → CharacterController 복원 → `StateChanged(Completed)` → `Completed`.
- **Driver host:** 숨긴 장면 오브젝트(`HideInHierarchy`, DontDestroyOnLoad)라 Play Mode를 끝내면 함께 지워집니다. Play Mode에서 스크립트를 다시 불러오면 Awake 없이 `OnEnable`만 불리므로, 컴포넌트는 `OnEnable`에서도 초기화합니다(두 번째 호출은 아무것도 하지 않습니다).
- **Awake 전 시작:** Unity는 Awake와 OnEnable을 컴포넌트마다 차례로 부르므로, 같은 오브젝트에서 앞에 있는 컴포넌트의 `OnEnable`이나 다른 오브젝트의 Awake가 Follower나 Manager의 Awake보다 먼저 재생을 시작할 수 있습니다. Play Mode에서 켜진 Follower는 초기화가 필요한 명령(`Play`, `Seek`, `SeekSegment`, `SetSpeed`, `SetDuration`, `TriggerEvent`)에서, Manager는 `StartQueuedPlayback`에서 스스로 초기화하고, Manager를 지정하지 않은 멤버는 그때 부모의 Manager를 찾습니다.
- **전환 한도:** 한 Tick의 구간 전환은 65회까지입니다. 남은 시간은 다음 Tick으로 넘기되 그 Tick의 deltaTime까지만 넘기므로, 매 프레임 한도에 닿는 Follower도 시간이 쌓이지 않아 나중에 몰아서 움직이지 않습니다. 넘긴 시간은 Pause, Stop, Seek와 Queue가 막을 때 버립니다.

## 경로와 재생

- `PathData`는 Transform 제어점, 또는 `SetControlPoints`로 받은 좌표를 곡선별로 샘플링한 `PathPolyline`을 발행합니다. 좌표는 직렬화하지 않는 목록에 두고, 있으면 `CopyControlPoints`, 빌드, Scene View 미리보기가 Transform 목록 대신 씁니다. `SetPathPoints`가 이 목록을 비웁니다. 좌표의 개수와 유한성은 `SetControlPoints`가, Transform의 것은 `CopyControlPoints`가 검사하므로 기하 빌더는 구간 수와 곡선 종류만 봅니다. 새 빌드가 발행된 샘플과 같으면(샘플마다 Vector3 비교, `1e-5` 이내) 발행된 샘플을 그대로 둡니다. 그래서 그보다 작은 이동을 여러 번 해도 발행된 샘플과의 차이가 쌓여 넘는 순간 새 리비전으로 발행됩니다. 위치는 누적 거리로 보간하므로 진행률이 일정하면 샘플 사이에서 속도가 일정합니다. `Linear`는 제어점을 모두 꼭짓점으로 넣고 각 변을 길이 비율로(최소 1칸) 나누므로 모서리를 깎지 않습니다. 스플라인은 매개변수로 샘플링하므로 샘플 수가 적으면 구간마다 속도가 달라집니다(테스트는 500샘플에서 편차가 1% 미만인지 확인합니다). `SplineInterpolating`은 균일 Catmull–Rom이라, 긴 구간 사이의 짧은 구간처럼 제어점 간격이 크게 다르면 구간이 끝을 넘었다가 되돌아옵니다. 직선 위의 점 0, 10, 10.5, 20에서도 그렇습니다. `SplineInterpolatingCentripetal`은 구간 길이의 제곱근을 매개변수 간격으로 쓰므로(centripetal, α = 0.5) 같은 점에서도 넘치거나 꼬이지 않고, 제어점을 모두 지나는 것은 같습니다. centripetal 곡선은 `1e-5` 이내로 붙은 두 제어점을 같은 위치로 봅니다. 그 사이 구간은 샘플을 받지 않고, 양옆 구간도 같은 기준으로 그 점을 이웃으로 보지 않으므로 정확히 같은 위치일 때와 모양이 같습니다. 두 Catmull–Rom 곡선은 `Linear`처럼 제어점을 모두 샘플로 넣고 각 구간에 길이 비율로(최소 1칸) 샘플을 나누므로, 긴 구간 옆의 짧은 구간이 긴 구간만큼 샘플을 가져가지 않습니다. 구간 길이는 곡선을 16개 현으로 재므로, 휘거나 균일 곡선처럼 넘쳤다 되돌아오는 구간도 실제로 지나는 거리만큼 받습니다(직선 위의 점 0, 10, 10.5, 20에서 0.5 구간은 1.73을 지납니다). 길이가 없는 구간은 샘플을 받지 않습니다. 균일 곡선은 같은 위치의 두 제어점 사이에서도 나갔다 돌아오는 고리를 그리므로 그 구간은 샘플을 받습니다. 구간 안에서는 매개변수 간격이 같습니다. `SplineApproximating`은 제어점을 지나지 않으므로 전체 매개변수를 고르게 나눕니다. 제어점이 모두 한 위치(첫 점에서 `1e-5` 이내)에 있거나 전체 길이가 `1e-5` 이하인 경로는 빌드에 실패합니다. 한 위치인지는 샘플이 아니라 제어점에 묻습니다: `SplineApproximating`은 제어점이 같아도 가중치 합의 반올림 오차만큼 떨어진 샘플을 내고, 그 오차가 샘플 수만큼 더해지면 실제 길이처럼 보이기 때문입니다.
- **변경 없는 Rebuild:** Provider는 작성 데이터를 발행한 것과 먼저 비교하고 다를 때만 새로 만듭니다. 그래서 아무것도 바뀌지 않은 `Rebuild`는 관리 힙에 할당하지 않습니다(`PathAllocationTests`가 0회를 확인합니다). 기하는 빌드 버퍼의 샘플을 발행된 샘플과 비교한 뒤에만 배열로 만듭니다. 이동 설정과 이벤트는 작성 값이 발행한 사본을 만든 값과 정확히 같은지 봅니다(근사 비교 없음). 이미 검증을 통과한 사본을 그대로 쓰는 것이므로, 조금이라도 다르면 새로 만들어 다시 검증합니다. 이벤트 에셋은 지연 이벤트까지 따라가며 비교하고, 순환하는 에셋은 끝이 있는 사본과 일치할 수 없어 새로 만드는 쪽에서 오류가 됩니다. `MultiPathData`는 구간을 임시 목록에 읽어 구성이나 구간 경로의 리비전이 달라졌을 때만 배열로 만들고, 구간 경로의 구독도 작성된 경로가 달라졌을 때만 다시 합니다. 정확히 같지는 않아 새로 만들었어도 발행본과 같은 것으로 치는 정의(근사 비교로 같은 이동 설정, 같은 이벤트)는 리비전을 올리지 않고 발행본을 그대로 둡니다. 그래서 기하와 마찬가지로, 너무 작아 무시된 변화는 발행본에 대해 쌓이다가 기준을 넘는 순간 발행됩니다.
- **기하가 바뀐 Rebuild의 할당:** 발행물을 새로 만들어야 하므로 할당합니다. `PathData`는 3번(샘플 배열, 누적 거리 배열, `PathPolyline`)이고, 그 경로를 재생하는 Follower는 다음 이동 Tick에 Route를 새로 받으며 3번 더 할당합니다(`PathAllocationTests`의 측정: 매 프레임 바뀌는 경로의 Rebuild와 한 프레임에 6번). 모양은 0번이고, 구간 경로 하나가 바뀐 2구간 `MultiPathData`는 그 경로의 3번을 포함해 9번입니다. 크기는 샘플 수에 비례합니다: 점마다 12 + 4바이트이므로 500샘플이면 두 배열이 약 8 KB입니다(측정이 아니라 계산한 값). 이 배열은 재사용하지 않습니다. 발행된 `PathPolyline`이 바뀌지 않는다는 것을 Route와 선 그리기가 전제하고, `MultiPathData`의 구간 배열은 이전 리비전의 Route가 읽기 때문입니다. 경로를 매 프레임 바꾸는 장면은 이 할당을 감안합니다. 이 횟수는 Edit Mode 테스트에서 구독자 없이 잰 것이며 `PathAllocationTests`가 상한으로 고정합니다. `PathChanged` 구독자(선 그리기, 그 경로를 구간으로 쓰는 `MultiPathData`)가 있으면 알릴 때 리스너 목록을 읽느라 한 번 더 할당하고, `MultiPathData`의 9번 가운데 3번은 Awake가 돌지 않은 구간 경로의 목록이라 Play Mode에서는 생기지 않습니다. 프로브는 여러 묶음 가운데 가장 조용한 값을 씁니다: 매 호출 생기는 할당만 모든 묶음에 나타나기 때문입니다.
- `MultiPathData`는 `PathData`만 구간으로 받습니다. 자식의 `PathChanged`를 구독해 자식이 바뀌면 다시 빌드합니다. 빌드할 때 아직 빌드되지 않은 자식을 먼저 빌드해, Awake 순서에 기대지 않습니다. Play Mode의 Awake는 점이 아직 없는 구간 경로(런타임에 `SetControlPoints`로 받는 경로)가 있으면 실패할 빌드 대신 구간 경로를 구독만 해 둡니다. 그 경로가 점을 받아 발행하면 그때 빌드하고(아직 아무도 빌드하지 않은, 점 있는 다른 구간 경로도 함께 빌드), 그 전에 재생에 쓰이면 그때 빌드합니다. 빌드 중에는 자기 구간 경로의 알림을 무시하므로, 처음 빌드한 경로의 알림처럼 빌드 중에 알림이 오면 구간 경로를 다시 읽습니다(최대 세 번). 마지막에 구간 경로가 모두 준비되었는지 확인하므로, 그런 알림의 리스너가 앞 경로를 망가뜨려도 준비된 것으로 발행하지 않습니다. 여러 번 읽을 때는 마지막 읽기만 발행본과 비교하고 반영합니다. 앞 읽기가 본 것은 발행된 적이 없으므로 다음 빌드의 비교 기준이 되지 않습니다. 빌드 도중 같은 Provider의 `Rebuild`가 다시 불리면(시퀀스가 처음 빌드한 구간 경로의 리스너가 그 시퀀스를 다시 빌드하는 경우) 진행 중인 빌드 안에서 돌지 않고 그 빌드가 끝난 뒤에 한 번 더 돕니다(한 번의 `Rebuild`에 최대 세 번). 안에서 돌면 바깥 빌드가 안쪽 빌드의 임시 목록을 이어 써 구간이 두 번 들어갑니다. 경로 자신의 이동 설정을 쓰는 구간은 그 경로가 빌드할 때 이미 검증한 발행본을 받으므로 다시 검증하지 않습니다.
- Provider는 빌드에 실패하거나 파괴되면 준비 상태를 잃고 `PathChanged`로 알립니다. 이 경로를 쓰는 Follower는 다음 이동 Tick에서 멈추고, Queue는 멤버를 내보내며, MultiPathData는 오류를 다시 기록하지 않고 사용 불가가 됩니다. 실패 전과 같은 내용으로 복구되어도 알리므로 MultiPathData가 함께 돌아옵니다. Unity는 한 번도 켜지지 않은 오브젝트의 `OnDestroy`를 부르지 않으므로 `IsReady`는 Unity의 null 비교로도 파괴를 확인합니다. 그런 경로를 재생하던 Follower는 알림 없이도 다음 이동 Tick에서 멈춥니다(`RouteUnavailable`). MultiPathData는 구간 경로 하나가 그렇게 사라지면 준비되지 않은 것으로 보므로 Sequence와 Aggregate 재생, Queue도 같습니다. 이 확인은 빌드할 때 아직 깨어나지 않은 구간 경로만 합니다. 깨어난 경로는 자기 `OnDestroy`로 알리므로, Play Mode에서 `IsReady`는 구간 수와 상관없이 일정한 비용입니다.
- `PathShapeProvider`는 코드로 그린 모양입니다. `TryBuild`를 봉인해 ① `TryPrepare`(길이, 모양 변경 여부) ② 길이가 유한한 양수인지 ③ `Evaluate(0)`과 `Evaluate(length)`를 미리 불러 예외와 유한하지 않은 값을 빌드 실패로 바꾸기 ④ 이동 설정 검증 순서로 빌드합니다. Play, Seek, 회전 정렬은 Tick 밖에서 샘플하므로, 그때 던지면 명령이 반쯤 끝난 상태가 되기 때문에 ③을 둡니다. ③은 양 끝만 확인하므로 `Evaluate`는 0..길이의 어느 거리에서도 던지지 않아야 합니다. 중간에서 던지면 Seek는 진행률을 옮긴 뒤 예외를 내고 Transform은 이전 위치에 남습니다. 기하 리비전은 첫 빌드, `shapeChanged`, 길이 변화, 그리고 실패한 빌드 다음의 첫 성공에서 오릅니다(실패한 빌드가 `TryPrepare`의 보관 값을 이미 바꿨을 수 있습니다). 정의 리비전은 첫 빌드와 이동 설정 변경에서 오릅니다. arc-length 균일성은 base가 강제할 수 없고, `Evaluate`는 `TryPrepare`가 보관한 값만 읽어야 빌드 하나가 한 덩어리로 발행됩니다. Tick 중의 예외는 Follower를 멈추며(Ready) 따로 fault 상태는 없습니다. base가 쓰는 Unity 메시지(`Awake`, `OnDestroy`)는 `protected virtual`이라, 하위 클래스가 같은 이름을 선언하면 CS0114 경고가 나고 override해서 base를 불러야 합니다. `shapeChanged`는 하위 클래스가 보관한 값과 정확히 비교해 정해야 합니다. `Vector3`의 `==`처럼 작은 차이를 같다고 보면, `Evaluate`가 읽는 보관 값은 바뀌는데 리비전은 오르지 않아 Follower가 새 모양을 받지 못합니다(샘플의 원 모양이 그랬습니다).
- `PathData.MovementSettings`는 빌드 뒤에는 게시된 값을 돌려줍니다. 값을 대입하면 한 번이라도 빌드된 경로는 다시 빌드하고(`RebuildIfRequested`), 빌드 전이면 첫 빌드에 반영됩니다. `CurveType`, `SegmentCount`도 같습니다.
- `PathRoute`는 구간 배열(샘플러, 시작 거리, 길이, 이동 설정, 속도 보존, 이벤트)입니다. Single과 Sequence는 Provider가 리비전별로 하나를 캐시해 Follower들이 함께 쓰고, Aggregate는 Provider 전체를 한 구간으로 만듭니다.
- `PathPlaybackCursor`는 위치, 잔여 시간, Speed, Duration을 소유합니다. 한 걸음은 다음 이벤트, Queue 상한, 구간 끝 가운데 가까운 곳을 한계로 정해 그곳까지만 가고, 닿으면 위치를 한계에 정확히 맞추고 닿은 이유(`EPathStep`)를 돌려줍니다. 한계는 진행률로 고른 뒤 시간이나 거리로 바꾸므로, 시간 곡선을 거치며 조금 못 미친 이벤트도 닿은 것으로 봅니다. 끝에 닿았는지를 EPSILON 비교로 정하지 않고, 마지막 구간의 전체 1은 정확히 로컬 1이라 긴 Sequence도 끝납니다. 경과 시간과 거리는 double입니다. 기하가 바뀌면 거리를 새 길이 비율로 double에서 늘리거나 줄이므로, 긴 경로를 느리게 가는 Follower도 경로가 매 프레임 바뀌는 동안 계속 움직입니다.
- TimeBased는 기하가 바뀌어도 경과 시간을 그대로 둡니다. `SetDuration`(이벤트 보간 포함)은 지난 시간의 비율을 지키므로 시간 곡선의 평평한 구간에서도 시간을 잃지 않습니다. `PreservePreviousSpeed`로 이어받은 값도 `0.001..9999`로 제한합니다. SpeedBased는 Speed가 9999를 넘지 않고, TimeBased는 그 속도에 필요한 Duration을 같은 범위로 자르므로 9999초보다 오래 걸릴 구간은 이어받은 속도보다 빠르게 갑니다. 이전 속도가 0.001보다 작으면 구간 자신의 값을 씁니다.
- `PathMovementSettings`는 생성할 때 시간 곡선을 한 번 복사해 밖으로 내주지 않습니다. 그래서 여러 Follower가 방어 복사 없이 공유합니다. TimeBased의 빈 곡선은 선형으로 해석합니다. 선형 곡선(기본값과 그 복사본)은 시간과 진행률이 같아 곡선을 계산하지 않습니다. 다른 곡선의 역함수(진행률에서 시간)는 이분 탐색이며, 다음 이벤트나 멈춘 상한처럼 한계가 그대로인 동안에는 다시 계산하지 않습니다.
- 재생 세션은 첫 `Play`부터 컴포넌트가 파괴될 때까지 남습니다. 재생이 끝난 뒤의 `Seek`는 위치만 옮기고, `SetSpeed`와 `SetDuration`은 값만 바꾸며, 어느 쪽도 재생을 다시 시작하지 않습니다.
- **시작 진행률:** `PathPlaybackRequest.StartingAt(progress)`는 같은 요청의 사본에 시작 위치(전체 진행률, `0..1`로 고정)를 담고, 유한하지 않은 값은 그 자리에서 던집니다. `Play`는 Route를 처음에 놓은 뒤 Seek과 같은 코드로 그 위치에 옮기므로 규칙이 Play 뒤 Seek과 같습니다. 그 위치와 그 이전(`1e-5`)의 이벤트는 건너뛰고, Sequence의 뒤 구간에서 시작하면 그 구간에 이동해 들어간 것처럼 이동 값을 정하며(Preserve Previous Speed 구간은 첫 구간의 속도를 이어받음), `SegmentChanged`는 보내지 않고, `1`은 다음 이동 Tick에 완료합니다. 다른 점은 한 번의 시작이라는 것뿐입니다: `MotionEpoch`가 한 번만 오르고 `StateChanged`도 한 번입니다. 시작이 0(구간 진행률 `1e-5` 이내)이면 옮기지 않으므로 위치 0의 이벤트가 그대로 실행됩니다. Loop의 다음 바퀴는 0에서 시작합니다. Queue 시작에서는 멤버가 그 진행률로 줄에 들어갑니다. Play On Start에는 시작 위치 설정이 없습니다.
- **Play On Start:** `PathFollower.Start`가 지정한 Provider를 자체 이동 설정으로 재생합니다(`PathPlaybackRequest.Own`). 같은 오브젝트의 `PathQueueMember`에 Manager가 있으면 Queue 밖에서 재생하지 않도록 경고하고 건너뛰며, Provider가 준비되지 않으면 Follower를 context로 오류를 기록하고 돌아갑니다.
- CharacterController는 재생 중 꺼 두고 끝나면 복원하며, Inspector에서 끌 수 있습니다. 꺼 둔 사실은 직렬화하므로, 움직이는 Follower를 복제한 사본이나 Play Mode 스크립트 리로드 뒤의 Follower는 재생이 없으니 초기화할 때 다시 켭니다. 이동 Tick은 재생이 끝나거나 멈췄을 때만 복원을 확인합니다. 움직이는 동안에는 꺼 둔 채이므로 매 프레임 볼 것이 없습니다. Follower는 한 Tick에 위치를 한 번 샘플해 방향 계산에 다시 쓰고, 위치와 회전을 `SetPositionAndRotation` 한 번으로 씁니다.
- `RotateToPathDirection`은 지속 회전을, `AlignRotationToPathDirection`은 선택한 축의 일회 정렬을 제어합니다.
- `PathDataLineRenderer`는 Provider 종류를 확인하지 않고 내부 계약(`CopyLinePoints`)으로 선의 점을 받습니다. `PathData`는 발행한 샘플을, `MultiPathData`는 구간 경로의 샘플을 이어서(앞 구간의 끝과 같은 위치에서 시작하는 구간은 그 점을 한 번만), 모양은 arc length를 **Shape Steps**칸으로 고르게 나눠 줍니다. 점 버퍼는 커지기만 하고 LineRenderer는 그중 앞의 `positionCount`개만 읽습니다. 모양의 `Evaluate`가 양 끝 사이에서 던지면 선을 숨기고 한 번만 기록하며, 다시 그릴 수 있게 되면 선이 돌아옵니다. 직렬화 필드는 `_pathData`에서 `_provider`로 바뀌었고 `FormerlySerializedAs`로 기존 씬과 prefab의 참조를 그대로 읽습니다. 꺼진 컴포넌트는 그리지 않습니다. 모양 선의 마지막 점은 `Evaluate(length)` 그대로입니다(32비트 float 계산에서는 `length * i / steps`가 길이를 한 칸 넘을 수 있습니다). `Provider` 속성으로 코드에서 경로를 주거나 바꿀 수 있으며, 이전 경로의 구독을 풀고 새 경로를 그립니다. null이면 선을 숨깁니다. 코드로 붙인 컴포넌트에 경로를 줄 틈을 두려고, Play Mode의 Awake는 경로가 있을 때만 초기화하고 경로가 없다는 오류는 Start에서 냅니다. 컴포넌트를 다시 켜면 **Show On Enable** 값이 `SetVisible`로 정한 것을 덮습니다.

### 명령과 예외

- `PathFollower`의 명령은 `TriggerEvent`(반환값 없음)를 빼고 상태나 값이 바뀌었는지를 `bool`로 반환합니다. `Play`는 항상 `true`입니다. Queue의 `StartQueuedPlayback`·`StartFreePlayback`은 그 `Play`의 값을 돌려주고, `Hold`·`ReleaseHold`·`Leave`·`ConfigureRoute`는 반환값이 없습니다.
- `PathPlaybackRequest.Own(provider, loop)`은 `Single`·`Sequence`·`Shape`와 같은 요청을 기반 타입 `PathProviderBehaviour`로 만듭니다. `CurrentProvider`, `RouteProvider`처럼 타입 없이 받은 Provider를 다시 재생할 때 씁니다.
- 이름이 같아도 뜻이 다른 값: `PathData.SegmentCount`는 곡선을 샘플링하는 칸 수(작성 값, 빌드 전에도 읽음)이고 `MultiPathData.SegmentCount`는 빌드된 구간 수(준비 전에는 던짐)입니다. `PathFollower.Speed`·`Duration`은 현재 `MoveType`의 것만 의미가 있고, 다른 쪽은 이전에 쓰던 값이 남아 있습니다.
- `EPathQueueLeaveReason` 가운데 `QueueInvalidated`로 오는 것은 `ProviderInvalid`와 `ManagerReleased`뿐입니다. `Stopped`와 `Completed`로 빠진 멤버에게는 Follower의 `StateChanged`와 `Completed`가 그 끝을 알립니다.
- 명령이 검사해서 던지는 예외는 아무것도 바꾸지 않습니다. 모양의 `Evaluate`가 경로 중간에서 던지는 경우는 다르며, 위의 `PathShapeProvider` 항목에 적었습니다.
- 조건을 어기면 `InvalidOperationException`입니다. `Play`는 준비된 Provider와 켜진 Follower가 필요하고(꺼진 Follower는 움직이지 않으므로 던짐), `SetSpeed`·`SetDuration`은 현재 구간의 이동 방식과 맞을 때만 쓸 수 있습니다.
- `SetSpeed`·`SetDuration`의 값(`0.001..9999`)이나 `SeekSegment`의 구간 번호가 범위 밖이면 `ArgumentOutOfRangeException`입니다.
- Provider나 이벤트 에셋이 null이면 `ArgumentNullException`입니다.
- 이벤트 에셋이 잘못되었거나(지연 이벤트의 순환, 비어 있는 EventSetting, 곡선 없는 보간) `Aggregate`에 넘긴 이동 설정의 Time Curve가 잘못되었으면 `ArgumentException`이고, 그 설정의 값이 범위 밖이면 `ArgumentOutOfRangeException`입니다.
- `Seek`·`SeekSegment`의 진행률, `StartingAt`의 시작 진행률, `StartQueuedPlayback`의 최대 진행률은 `0..1`로 고정하고, 유한하지 않을 때만 `ArgumentOutOfRangeException`입니다.
- `SetControlPoints`는 점이 2개 미만이거나 유한하지 않으면 아무것도 바꾸기 전에 던집니다. 점이 없는 `PathData`는 Awake에서 빌드하지 않고 점을 받을 때 빌드합니다.
- 명령은 Follower의 Awake 전에 불러도 됩니다(켜진 Follower는 그때 초기화). 수명 규칙의 "Awake 전 시작"에 적었습니다.

### 콜백 규칙

- 콜백이 실행될 때는 이벤트 효과와 위치가 이미 반영되어 있습니다. 앞선 콜백이 상태를 바꿨을 수 있으니 인자보다 현재 상태를 읽습니다.
- 대기 중에 구독을 해제한 리스너는 호출되지 않고(두 번 구독하고 한 번 해제했으면 한 번 호출), 발행 뒤에 구독한 리스너는 그 알림을 듣지 않습니다.
- Provider(`PathData`, `MultiPathData`, `PathShapeProvider`)의 `PathChanged`만 예외로 변경 작업 안에서 바로 호출됩니다. 이 콜백의 예외도 기록만 됩니다.

### Seek

- 먼저 입력을 검증하고 Route를 갱신합니다. 일시정지 중 바뀐 기하는 이때 받고, 이동 설정·이벤트·구간 구성이 바뀌었거나 Provider가 준비되지 않았으면 `InvalidOperationException`입니다. 실패하면 아무것도 바뀌지 않습니다.
- 같은 위치면 `false`입니다. 같은 위치는 구간 진행률 `1e-5` 이내이므로 아주 긴 구간에서는 그만큼 넓습니다(10 km 구간이면 10 cm). 일시정지 중 바뀐 기하를 받았으면 같은 위치여도 `true`입니다. 위치가 바뀌면 잔여 시간을 버리고, Queue 멤버는 새로 출발할 때처럼 첫 결과와 재출발 지연을 기다립니다(`MotionEpoch`). Queue 단계 뒤에 도는 리스너(`Resumed` 등)에서 Seek해도 그 프레임에는 움직이지 않습니다. 그 프레임의 Queue 결과는 Seek 전 위치의 것이기 때문이며, 같은 리스너에서 `ReleaseHold`나 `Hold`를 불러도 다음 Queue 단계까지 기다립니다.
- 이벤트 커서는 목표 위치와 그 이전(같은 허용 오차 `1e-5`)을 건너뜁니다. 뒤로 Seek하면 다시 통과하는 이벤트는 또 실행됩니다. 다른 구간으로 Seek하면 그 구간에 이동해 들어간 것처럼 이동 값을 정합니다. 구간 자신의 Speed·Duration을 쓰고, Preserve Previous Speed 구간은 Seek 직전의 속도를 이어받으며, 값 보간은 취소합니다. Seek는 `SegmentChanged`를 보내지 않습니다.
- `Seek(1f)`는 즉시 완료하지 않고 다음 이동 Tick에서 판정합니다.
- 구간 경계는 `[start, end)`이며 마지막 구간의 끝 1은 허용합니다. 경계는 거리가 아니라 진행률로 정하므로, `GetSegmentStartDistance(k) / PathLength`로 Seek하면 float 오차와 상관없이 구간 k의 0에 갑니다.

자연스럽게 시작이나 구간 처음에 도달한 재생은 커서를 0으로 되돌리므로 위치 0의 이벤트도 실행됩니다.

### 경로 변경

이동 중인 다음 Tick에 리비전을 비교하므로 Pause 중에는 Resume이나 Seek까지 미룹니다. Queue 멤버는 Queue 단계에서 새 기하를 먼저 받고, 정의가 바뀌면 일시정지 중에도 Queue가 내보내 멈춥니다([Queue](#queue)).

| 변경 | 결과 |
| --- | --- |
| `Revision`만 바뀜 (기하, 길이) | 구간 로컬 진행률을 유지하고 새 Route로 이어서 재생 |
| `DefinitionRevision` 바뀜 (이동 설정, 이벤트, 구간 구성. 꺼진 값 변경의 값은 제외) | 정지. Aggregate도 같음 |
| Provider 준비 상태 무효 | 정지 |

## Queue

<img src="Images/transformpath-queue.png" alt="Queue 참여부터 프레임 계산과 이탈까지의 순서" width="80%">

- **참여:** `PathQueueMember.StartQueuedPlayback`이 Follower를 재생하고 Manager에 참여합니다. 참여 직후와 위치가 이어지지 않고 바뀐 뒤에는 첫 결과와 재출발 지연까지 기다립니다.
- **불연속(`MotionEpoch`):** 엔진은 Play(`StartingAt`으로 시작해도 한 번), 위치를 바꾼 Seek, Loop 이음매에서 `MotionEpoch`를 1 올립니다. 멤버와 Manager는 이 값 하나만 비교합니다. 값이 바뀌면 멤버는 새 출발처럼 첫 결과와 재출발 지연을 기다리고, Manager는 그 프레임 정렬 전에 멤버를 같은 진행률의 줄 뒤로 보냅니다. Queue 안에서 다시 `StartQueuedPlayback`해도 새 출발이므로 같은 진행률의 멤버 뒤로 갑니다. 그래서 `Completed` 리스너에서 바로 다시 시작하는 순환 Queue에서도 출발점에서 기다리던 멤버가 차례를 얻습니다. 다시 시작한 멤버의 자리는 그때 바로 바뀌므로 `GetMember`는 다음 Queue 단계 전에도 새 순서를 돌려줍니다. Seek로 옮긴 멤버와 끝난 멤버는 다음 Queue 단계에서 자리를 옮기거나 빠집니다.
- **계산:** Queue 단계에서 Manager가 재생이 끝났거나 다른 경로나 이전 정의를 재생하는 멤버를 빼고, 남은 멤버가 새 기하를 먼저 받게 한 다음(일시정지 포함) 진행률로 정렬한 뒤 앞 멤버부터 거리, 대기, 속도 배율, 진행 상한을 계산합니다(`PathQueueCoordinator`). 정렬은 할당 없는 삽입 정렬이고, 결과는 참여 순서대로 전달합니다.
- **간격 정책:** Manager는 정책 참조를 프레임마다 한 번 읽고, 멤버마다 한 번 `GetSpacing`을 불러 결과를 `PathQueueStatus.Spacing`에 담습니다. 인자 `resolvedSpacing`은 정책이 없을 때의 간격(`DefaultSpacing`, 또는 `UseManagerSpacing`을 끈 멤버의 `ActorSpacing`)입니다. 감속, 대기, 진행 상한, 멤버의 추가 간격이 모두 이 값을 씁니다. 감속은 그 간격 너머 Slowdown Range 동안 일어나므로, 정책이 간격을 넓혀도 감속이 함께 뒤로 옮겨 갑니다. 여러 Manager가 한 정책을 함께 쓸 수 있습니다. 정책이 도는 동안 Manager는 줄을 순회하고 있으므로 `Join`과 `ConfigureRoute`는 `InvalidOperationException`을 던지고, 멤버의 `StartQueuedPlayback`, `StartFreePlayback`, `Leave`는 아무것도 바꾸기 전에 던집니다. 정책이 멤버를 끄거나 파괴하면 그 멤버의 `Remove`는 순회가 끝난 뒤 실행되어, 꺼진 멤버가 줄에 남지 않습니다. 그 프레임의 결과에는 아직 앞 멤버로 남습니다. 정책이 Manager 자신을 끄거나 파괴해도 순회가 끝난 뒤 멤버를 `ManagerReleased`로 내보내고, 끈 뒤 다시 켰으면 그 뒤에 다시 초기화합니다. 잘못된 값(유한하지 않거나 음수)은 정책 이름을 담은 Tick 예외가 되어 실패 격리 규칙대로 Manager가 멤버를 `ManagerReleased`로 내보내고 그 재생을 멈춥니다.
- **완화:** `PathQueueWait.Step`이 수동 대기, 재출발 지연, 추가 간격, 속도 보간을 계산하고, 멤버가 그 결과를 Follower의 이동 제한으로 기록합니다. 기하를 먼저 받으므로 경로가 매 프레임 바뀌어도 멤버가 막히지 않습니다.
- **멤버:** 멤버는 같은 GameObject의 Follower 하나만 쓰고(`DisallowMultipleComponent`), 멤버와 Follower가 켜져 있을 때만 참여합니다. 꺼진 Follower는 움직이지 않아 뒤 멤버를 영원히 막으므로 시작이 던집니다. 꺼지거나 파괴되면 조용히 떠나고 Follower의 제한을 풀어, Follower는 제한 없이 계속 재생합니다. Follower가 꺼지면 재생이 멈추고 멤버는 다음 프레임에 `Stopped`로 빠집니다. 재생 제어(Pause, Seek, Stop)는 `member.Follower`로 합니다. Manager는 멤버를 인스턴스 ID로 찾으므로(`UnityEngine.Object`의 비교) 파괴된 멤버도 자기 항목을 지웁니다.
- **Pause와 Hold:** 일시정지한 멤버는 줄에 남아 뒤 멤버를 막고(`IsBlocked`와 `Blocked`), 재개하면 첫 결과부터 기다립니다. `Hold`는 Queue에 남은 채 대기를 요청하며 `ReleaseHold`, `Leave`, `StartFreePlayback` 전까지 남습니다. Queue 밖에서 부르거나 멤버가 Queue를 떠난 뒤(완료와 정지 포함)에는 다음 Queue 시작부터 적용됩니다.
- **최대 진행률:** 그 지점에서 멈추고 완료하지 않습니다. 넘어선 멤버는 그 자리에서 기다립니다.
- **Loop:** 멤버는 이음매에서 그 프레임의 남은 시간을 버리고 멈춘 뒤(Seek와 같은 `PathMotionLimit.WaitOnDiscontinuity`), 새 출발처럼 줄 맨 뒤에서 첫 결과와 재출발 지연을 기다립니다. 이음매 너머의 간격은 보지 않습니다.
- **이탈:** 재생이 끝나거나 멈추면 다음 Queue 단계에서 빠집니다(`Completed`, `Stopped`). `Leave`는 재생을 유지한 채 빠집니다. 경로가 준비되지 않거나 Manager가 해제되면 이 경로의 재생을 멈추고 `QueueInvalidated`(`ProviderInvalid`, `ManagerReleased`)를 보냅니다. 경로의 정의(이동 설정, 이벤트, 구간 구성)가 바뀌면 이전 정의를 재생하는 멤버만 `ManagerReleased`로 빠지고 멈춥니다. 경로가 파괴되면 모든 멤버를 `ProviderInvalid`로 내보내고 그 경로를 잊습니다. 아래는 경계 사례입니다.
  - **`Leave`의 알림:** 대기 중이었으면 `Resumed`가, 속도 배율이 1이 아니었으면 `SpeedChanged`가 바로 옵니다.
  - **완료 뒤의 `Stop`:** 완료한 Follower를 `Completed` 리스너에서 `Stop`해도 끝난 이유는 `Completed`로 남습니다.
  - **일시정지한 멤버:** 경로가 준비되지 않거나 Manager가 해제되면 일시정지 중이어도 멈춥니다. 재생은 움직이는 동안에만 정의 변경을 보므로, 정의가 바뀐 일시정지 멤버는 Queue가 아래 기준으로 내보내야 합니다.
  - **정의 변경의 기준:** Follower가 가진 Route의 정의 리비전이 Provider와 다른 멤버만 빠집니다. 새 정의로 다시 시작한 멤버는 남습니다.
  - **이미 다른 경로를 재생하는 Follower:** `ProviderInvalid`로 빠지지만 멈추지 않습니다.
  - **스스로 먼저 멈춘 Follower:** 이동 단계에서 정의 변경이나 Provider 무효를 먼저 보고 스스로 멈춘 Follower는 그 이유(`RouteChanged`, `RouteUnavailable`)를 기록하므로, Queue는 같은 변경을 프레임 시점과 상관없이 `ManagerReleased`나 `ProviderInvalid`로 보고합니다.
  - **Manager 해제나 `ConfigureRoute`가 경로 파괴와 겹칠 때:** 지난 Queue 단계 뒤에 이전 경로가 파괴되었거나(`DestroyImmediate`, 지난 프레임의 `Destroy`) 무효가 되었으면 멤버는 `ManagerReleased`가 아니라 `ProviderInvalid`로 빠집니다. `Destroy`는 프레임 끝에 처리되고 그때까지 경로는 준비된 채로 남으므로, 같은 프레임에 경로와 Manager를 함께 `Destroy`하면 어느 순서로 불러도 `ManagerReleased`입니다.
  - **모든 멤버를 내보낼 때(Manager 해제, 경로 무효·파괴, `ConfigureRoute`):** 지난 Queue 단계 뒤에 이미 끝난 재생은 자기 이유(`Completed`, `Stopped`)로 빠지고 `QueueInvalidated`를 받지 않으며, 이미 다른 경로로 옮긴 Follower는 `ProviderInvalid`로 빠지고 멈추지 않습니다.
- **막힘:** 앞 멤버까지가 간격 이하이면 막힌 것(`PathQueueStatus.IsBlocked`)입니다. 진행 상한과 같은 식(진행률 차이와 간격 / 경로 길이)으로 판정하고 진행률 `1e-6`을 여유로 둡니다. 상한에 정확히 멈춘 멤버는 읽어 온 진행률의 float 오차로 거리가 간격을 아주 조금 넘을 수 있지만, 이 여유로 경로 길이와 상관없이 막힌 것으로 판정하고 `Blocked`를 보냅니다.
- **감속:** 앞 멤버와의 거리가 간격에서 간격 + Slowdown Range 사이일 때 속도 배율을 최소 배율에서 1까지 감속 곡선으로 올립니다. 범위가 0이면 간격에서 바로 멈춥니다. 곡선이 비어 있으면(직렬화된 빈 곡선 포함) 선형입니다. 간격에 닿기 전에는 배율이 0.01 아래로 내려가지 않으므로, 최소 배율 0에 시작이 평평한 곡선(EaseInOut 등)이어도 간격까지 와서 막힌 것으로 판정됩니다.
- **Route 구성:** Inspector의 Route 항목(**Route Provider Object**)은 Initialize 때 이미 빌드된 경우에만 바로 쓰고, 아니면 첫 `StartQueuedPlayback`이나 첫 Queue 단계에서 빌드해 구성합니다. 런타임에 점을 받는 Route(점 없는 `PathData`, 그런 구간 경로를 가진 `MultiPathData`)는 점이 올 때까지 Queue 단계에서 빌드하지 않아 오류를 남기지 않고, 경로가 빌드된 다음 Queue 단계에 구성합니다. Route가 지정되어 있으면 요청의 Provider가 그것과 같아야 하고, 다르면 파괴된 이전 경로의 멤버를 내보내기 전에 던집니다. 멤버 하나의 새 기하 샘플이 던지면 그 Follower만 멈추고(다음 프레임에 `Stopped`) 나머지는 계속합니다.
- **기본값:** 간격 1.5, 감속 범위 1.5, 최소 속도 배율 0.1, 재출발 지연 0.1초, 추가 간격 0.3, 속도 보간율 5이며 Inspector에서 바꿉니다. `StartQueuedPlayback(request)`는 Inspector에 지정한 Manager, 없으면 시작할 때 부모에 있는 Manager로 시작합니다. 부모의 Manager를 필드에 기억하지 않으므로 다른 Manager 밑으로 옮기거나 그 밑에 복제한 멤버는 그 Manager로 시작하고, 어느 Manager 밑에도 없으면 Manager가 없어 시작할 때 던집니다(Play On Start는 혼자 재생합니다). 계층 밖에서도 한 Manager를 쓰려면 `Manager`에 지정합니다. 부모는 꺼진 오브젝트까지 찾고 멤버 자신의 상태를 Manager보다 먼저 확인하므로, 꺼진 멤버는 Manager 아래에 있으면 Manager가 없다는 오류 대신 꺼져 있다는 오류로 던집니다. `StartQueuedPlayback(null, …)`처럼 Manager 인자에 null을 넘기면 `ArgumentNullException`입니다.
- **대기 알림:** `Blocked`와 `Resumed`는 Queue 단계에서 관찰한 대기 상태의 변화와 짝을 이룹니다. 대기가 한 Tick 안에 끝나면 둘 다 오지 않습니다. `Hold`의 알림은 다음 Tick에 옵니다. 정지와 완료는 `StateChanged`와 `Completed`로, 경로 무효와 Manager 해제는 `QueueInvalidated`로 대기의 끝을 알리며, 그때는 `Resumed`가 오지 않습니다. 꺼지거나 파괴되어 조용히 떠난 멤버도 알린 대기를 잊습니다. 그래서 나중의 `Leave`나 `StartFreePlayback`이 지난 대기의 `Resumed`나 `SpeedChanged`를 보내지 않고, 다시 참여하면 새 대기의 `Blocked`가 옵니다.
- **다루지 않는 것:** Queue는 같은 경로 위의 진행 거리만 봅니다. Loop 이음매의 간격, 물리 충돌, 교차 경로 회피는 처리하지 않습니다.

## 이벤트

- 작성 위치는 `0..0.995`이고 같은 위치는 작성 순서를 따릅니다. 위치 0의 이벤트도 재생 시작 후 첫 이동에서 실행됩니다.
- `PathEventDefinition`은 `PathEventSettingSO`의 불변 복사본이며, 만들 때 한 번 검증합니다(목표값 `0.001..9999`, 보간 시간과 지연 0 이상, 보간에는 곡선 필요, 지연 체인 순환 금지). 잘못된 이벤트가 있으면 경로 빌드가 실패합니다.
- 한 이벤트의 처리 순서는 이름 알림 예약 → Lifecycle(Pause 또는 Resume) → 현재 이동 방식의 값 변경 → 지연 이벤트 예약입니다. Pause 이벤트는 값을 바꾸지 않습니다. 알림은 경계 뒤에 전달되므로 수신기는 효과가 적용된 상태를 봅니다. 수신기가 `EventReached`보다 먼저 호출됩니다.
- 이벤트는 자기 위치에서 실행됩니다. 이동 한 걸음이 그 위치에서 멈추고, 그 위치까지의 이벤트를 작성 순서대로 꺼내 실행한 뒤 남은 시간으로 이어갑니다. 꺼낸 뒤 실행하므로 Pause 이벤트도 지난 것이 되고, 같은 위치의 나머지 이벤트는 재개한 뒤 시간 없이 실행됩니다.
- **Pause 주인:** `PathFollower.Pause()`로 멈춘 재생은 `Resume()`으로만 풀립니다. 이벤트의 Resume(지연 이벤트와 `TriggerEvent` 포함)은 이벤트가 멈춘 재생만 깨웁니다. 이벤트로 멈춘 재생에 `Pause()`를 부르면 `false`를 돌려주지만 명령 Pause로 바뀝니다.
- **지연 이벤트:** 지연 이벤트는 게임 시간을 씁니다. 상태나 값을 바꾸는 이벤트는 앞 이벤트가 남긴 지연을 취소하고, 지연 이벤트끼리는 취소하지 않습니다. 아래는 세부 규칙입니다.
  - **취소하는 이벤트:** 경로에서 닿거나 `TriggerEvent`로 실행한 이벤트가 Lifecycle, 작성된 값 변경, 자기 지연 이벤트 중 하나를 가지면 앞 이벤트가 남긴 지연이 취소되고, 이름만 알리는 이벤트는 취소하지 않습니다. 지연 이벤트로 실행된 이벤트는 취소하지 않으므로 한 이벤트의 지연 목록에 Pause와 그 뒤의 Resume을 함께 둘 수 있습니다.
  - **지연 0 항목:** 그 이벤트의 일부로 보아, 앞 항목이 상태나 값을 바꿔도 목록 순서대로 바로 실행하고, 지연이 있는 항목은 그대로 예약합니다. 그래서 `[0초 Pause, 2초 Resume]`도 2초 뒤 재개하고, 결과가 프레임 속도에 따라 달라지지 않습니다.
  - **같은 프레임에 만료된 지연:** 만료 시각 순서(같으면 예약 순서)대로 그 프레임의 효과 단계에서 모두 실행합니다. 효과 단계는 이동보다 먼저 돌기 때문에, 그 프레임의 이동에서 닿은 이벤트가 이미 만료된 지연 이벤트를 취소하지 않습니다. 그래서 `[1초 속도 변경, 1초 Pause]`가 만료된 프레임에 그 뒤에 있는 이벤트에 닿아도, 프레임 속도와 상관없이 Pause가 취소되지 않습니다.
  - **프레임 단위 확인:** 만료 시각은 프레임 단위로만 확인하므로, 만료 지점보다 한 프레임 이동 거리 안쪽 앞에 있는 이벤트는 프레임 속도에 따라 만료 전에 닿기도 하고 닿지 않기도 합니다.
- **시간을 세기 시작하는 때:** 지연과 값 보간은 시작한 다음 효과 단계부터 셉니다. 효과 단계는 Driver의 `Update`(실행 순서 -100)에서 돌기 때문에, 그보다 먼저 실행되는 `Start`, `FixedUpdate`, 물리 콜백이나 더 이른 실행 순서의 스크립트에서 시작한 효과는 그 프레임의 시간도 세어 최대 한 프레임 일찍 끝납니다. 지연 이벤트가 예약한 지연은 그 지연 이벤트가 실행된 효과 단계 다음부터 세므로, 지연이 이어질 때마다 만료 뒤 넘어선 시간(한 프레임 이하)만큼 늦어집니다.
- 값 보간은 시작한 구간 안에서만 이어집니다. Sequence의 다음 구간에 들어가거나(Seek 포함) `Pause`가 불리면(이미 멈춰 있어도) 취소하므로, 다음 구간은 즉시 변경 뒤처럼 자기 값(Preserve Previous Speed면 이어받은 속도)으로 시작합니다. Single과 Aggregate의 Loop는 한 구간이라 보간이 이어집니다. Pause 이벤트도 같이 취소합니다. `SetSpeed`·`SetDuration`은 같은 채널의 보간을 취소하므로 다음 Tick에 보간이 명령 값을 덮어쓰지 않습니다. 이벤트의 즉시 값 변경(보간 시간 0)도 같은 채널의 보간을 끝냅니다. 그래서 보간 도중에 닿은 즉시 변경이나, 한 지연 목록에서 보간 뒤에 둔 즉시 변경의 값이 남습니다. 새 보간은 진행 중인 보간을 대신합니다.
- `TriggerEvent(setting)`은 전달한 에셋의 현재 값을 바로 실행하며, 경로에 등록된 복사본에는 다음 빌드 전까지 반영되지 않습니다.
- `CancelEventEffects`는 작업을 연 뒤 `PathPlayback.CancelEffects`가 남은 효과가 있을 때만 값 보간과 지연 이벤트를 비웁니다. 현재 값, 상태, 신호는 바꾸지 않고, 비운 것이 있었는지를 반환합니다.
- 재생이 끝나면 지연 이벤트와 값 보간을 함께 정리합니다. 재생이 없을 때(완료 뒤) `TriggerEvent`로 실행한 값 변경은 보간 없이 목표값을 바로 적용하고, 지연 이벤트는 예약하지 않습니다. 움직이지 않는 재생에서는 보간의 최종값만 의미가 있고, 지연을 진행할 재생도 없기 때문입니다.
- 엔진(`PathPlayback`)은 이벤트를 언제 지나는지만 정하고, 이벤트가 하는 일(이름 알림, Pause와 Resume, 값 보간, 지연 이벤트)은 `PathEventEffects`가 맡습니다. 효과는 좁은 내부 인터페이스 `IPathEffectTarget`으로만 엔진을 읽고 조작합니다. 콜백은 경계 뒤에 실행되므로, 이벤트가 실행되는 동안 재생을 바꾸는 것은 효과가 직접 부른 Pause, Resume, 값 적용뿐입니다.

## Editor

- **동기화 구조:** `PathEditorChangeMonitor`가 Hierarchy, 속성, Undo/Redo, 리로드 변경을 모으고, `PathTrackedTargets`가 Linker별 대상 목록을 그 변경에서만 다시 찾습니다. `MultiPathAutoLinker`(연결점)와 `PathWaypointSyncLinker`(그룹 동기화)는 동기화 규칙만 가집니다. 연결점 순회는 `PathLinkEditorUtility.SyncJoints` 하나이며, 자동 연결(움직인 쪽을 따라감)과 **Force Sync All Path Points**(뒤 구간 시작을 앞 구간 끝에 맞춤)가 함께 씁니다. 아래는 세부 규칙입니다. 속성 변경(Inspector에서 값을 고치는 것)은 추적 중인 대상을 다시 읽기만 하고, 대상을 씬에서 다시 찾는 것은 구조 변경(Hierarchy, 컴포넌트 추가·삭제, 씬과 Prefab 열기)과 Undo/Redo뿐입니다. 그룹 Linker는 `PathWaypointSyncRegistry` 자신의 변경에만 반응합니다.
  - **대상:** 열린 씬과, Prefab Mode면 열린 Prefab의 내용에서 찾습니다. Transform 이동만으로는 대상 캐시를 지우지 않아 이전 위치와 비교할 수 있습니다. 같은 InstanceID가 다시 발견됐는데 추적 항목의 참조가 죽어 있으면 새 항목으로 바꿉니다(그대로 두면 다음 구조 변경까지 그 대상을 따라가지 않습니다). 연결점을 볼 때 점 목록이 마지막으로 읽은 것과 다르면(다시 읽기 전에 폴링이 먼저 온 경우) 그 연결점은 건너뛰고 다시 읽기를 요청합니다. 새 점을 이전 점의 스냅샷과 비교하면 교체를 드래그로 읽어 반대쪽 점을 끌어가기 때문입니다. Play Mode를 나온 뒤에도 대상은 계속 추적됩니다(`PathPlayModeTests`).
  - **처음 본 대상:** 씬이나 Prefab을 열거나 스크립트를 다시 불러와 처음 찾은 대상은 스냅샷만 찍고 점을 옮기지 않으므로, 여는 것만으로 씬이나 Prefab이 바뀌지 않습니다.
  - **연결점을 맞추는 때:** 뒤 구간 시작을 앞 구간 끝에 맞추는 정렬은 편집으로 구간 구성(구간 목록과 각 구간 PathData의 점 목록)이 바뀌었거나 Auto Link를 켰을 때만 합니다. 그래서 점을 추가·삭제하거나 **Create Path Points**, **Refresh Path Points from Children**을 쓰면 그 MultiPathData의 연결점을 맞춥니다. Auto Link를 다시 켜면 그 순간 스냅샷을 다시 찍으므로, 꺼 둔 동안 옮긴 점을 움직임으로 따라가지 않고 첫 동기화가 뒤 구간 시작을 앞 구간 끝에 맞춥니다.
  - **Undo/Redo:** Undo/Redo 뒤에는 두 Linker 모두 스냅샷만 다시 찍습니다. 구간 구성이 함께 되돌려졌어도 같으며, 되돌린 위치를 움직임으로 따라가지 않고 연결점도 다시 맞추지 않으므로 Redo가 남습니다. 편집 때 맞춘 연결점은 그 편집과 함께 Undo 이력에 있어 Redo로 돌아옵니다. 한 번의 Undo가 한 MultiPathData의 구간 목록과 다른 MultiPathData의 점을 함께 되돌려도 모든 대상이 같은 방식으로 받습니다.
- `PathDataScenePreviewCache`는 런타임의 `PathPolyline`을 만들어 살아 있는 경로의 미리보기를 재사용하고, 삭제된 경로의 항목을 지웁니다. PlayMode 전환과 리로드에서 비웁니다.
- Inspector 클래스는 배치만 맡습니다. `PathDataEditor`는 `PathDataGizmoDrawer`(Scene View 미리보기)와 `PathPointTools`(지면 스냅, 점 생성, 자손에서 갱신. 자손에서 갱신은 이름이 `PathPoint`로 시작하는 자손이 2개 미만이면 점 목록을 바꾸지 않고 경고합니다. 점 생성은 열지 않은 Prefab 에셋에서 꺼집니다: 에셋에는 씬 오브젝트를 자식으로 붙일 수 없습니다)를, `MultiPathDataEditor`는 `PathSegmentListDrawer`(구간 목록: PathData, 이동 출처, 속도 보존. 빈 목록에 추가한 첫 구간의 Override 값은 생성자와 같은 5이고, 새 구간은 경로 자신의 이동으로 시작합니다. 여러 MultiPathData를 함께 편집하면 Unity의 기본 목록을 쓰고, 적용한 뒤 대상마다 같은 규칙을 채웁니다. 끝에 덧붙인 구간과, 경로를 그대로 둔 채 한 구간만 Override로 바꾼 경우만 해당하며 앞 구간이 값까지 그대로일 때만 덧붙인 것으로 보므로 순서 변경, 삭제, 가운데에 끼운 복제는 값을 건드리지 않습니다(끼운 지점부터 끝까지의 구간이 모두 같으면 덧붙인 것과 구별되지 않습니다). 비교에는 경로, 이동 출처, 속도 보존, Mode, 값, 시간 곡선이 들어갑니다), `PathSegmentMovementPanel`(선택 구간 이동, 일괄 이동 설정), `PathDrawingTools`(미리보기 크기, 구별 색)를 씁니다.
- 지면 스냅은 경로마다 `Physics.SyncTransforms`로 콜라이더를 현재 Transform에 맞춘 뒤(Edit Mode는 물리 단계가 없고 자동 동기화가 꺼져 있을 수 있어, 그 전에 옮긴 지면을 놓칩니다) 경로가 속한 씬의 물리 씬에 Raycast하므로, Prefab Mode에서는 메인 씬이 아닌 Prefab 내용의 콜라이더에 붙습니다. In Context면 Prefab 내용에 지면이 없는 점만 주변 씬에서 찾고, 열지 않은 Prefab 에셋은 메인 씬에서 찾습니다. Trigger 콜라이더는 지면으로 보지 않습니다. Ray는 각 점의 0.5 m 위에서 아래로 쏩니다. 지면보다 조금 아래(0.5 m 이내)에 있거나 지면에 딱 붙은 점도 지면을 찾고, 대신 점 바로 위 0.5 m 안의 표면은 그 점의 지면이 됩니다. 점 자신(과 자식)의 콜라이더는 지면으로 보지 않습니다. 닫힌 외곽처럼 같은 Transform이 목록에 두 번 있으면 한 번만 옮기고 한 번만 셉니다.
- 연결점과 웨이포인트 그룹은 같은 규칙(`PathPointSync`)을 씁니다. 스냅샷보다 가장 많이 움직인 점을 기준으로 나머지를 옮기고, 동률이면 앞 멤버를 따릅니다. 연결점은 [다음 경로 시작점, 이전 경로 끝점] 두 멤버 그룹이라 동률이면 시작점을 따릅니다. 이미 같은 위치면 옮기지 않습니다. 동기화는 점만 옮기고 경로를 다시 빌드하지 않습니다(Edit Mode에서는 빌드를 읽는 곳이 없고, Play Mode에서는 경로가 스스로 빌드합니다). 빈 그룹 목록에 "+"로 추가한 첫 그룹은 켜진 채 시작하고, 붙여 넣은 그룹은 자기 상태를 유지합니다. 같은 위치로 보는 기준은 `PathPointSync.SAME_POSITION_SQR`(거리 `0.001`의 제곱) 하나입니다. 옮긴 점은 스스로 Undo에 기록되고 dirty로 표시되며, 그 점을 쓰는 `PathData`는 직렬화 데이터가 그대로이므로 표시하지 않습니다. 같은 `PathData`가 연속된 구간은 연결점이 없어 건너뛰고 구간마다 한 번만 경고합니다.
- 미리보기 설정 필드는 Player에서도 직렬화합니다. Editor와 Player의 데이터 레이아웃이 같아야 하기 때문이며, Player에서는 읽지 않습니다.
- 이동 설정 UI와 Rebuild·이벤트 정렬 도구는 `PathInspectorGUI`에 있습니다. 이동 값은 `0.001..9999`로 제한하며, 값 칸을 고칠 때만 제한해 여러 오브젝트의 Mode만 바꾸면 각자의 값이 남습니다. Rebuild 버튼은 직렬화 데이터를 바꾸지 않으므로 Undo 기록과 씬 dirty를 남기지 않습니다. **Rebuild Sequence**는 구간 PathData를 먼저 빌드해, 선택 구간 패널에서 바꾼 경로 이동 값을 Play Mode에서도 반영합니다. 구간을 Override로 바꾸면 방금까지 쓰던 경로 자신의 이동 설정으로 시작합니다(PathData가 있을 때. 여러 대상을 함께 편집하면 대상마다 자기 경로의 설정). `MultiPathData`의 미리보기 크기 적용과 구별 색 지정은 버튼으로만 실행합니다. 씬의 점이나 직렬화 데이터를 바꾸는 버튼은 Play Mode에서 꺼집니다(Play Mode가 끝나면 버려질 변경이기 때문입니다): 이 두 버튼, 웨이포인트 그룹의 Align, `MultiPathData`의 **Force Sync All Path Points**와 이벤트 정렬, `PathData`의 **Snap to Ground**·**Create Path Points**·**Refresh Path Points from Children**·이벤트 정렬. **Snap to Ground**는 목록에서 빠진 점(None)을 건너뜁니다.
- Scene View는 이벤트 위치와 이름을 표시만 합니다. 이벤트 진행률은 Inspector에서 편집합니다.
- `PathShapeProviderEditor`는 모든 모양의 Inspector로, 모양의 필드 다음에 `PathData`와 같은 이동 설정 UI(`PathInspectorGUI.DrawMovementSection`)와 **Rebuild Runtime Path**를 둡니다. `PathShapeGizmoDrawer`는 모양을 128점으로 샘플한 선과 시작점을 그립니다. Edit Mode에서는 그릴 때마다 `Rebuild`해 현재 설정을 보여 주고, Play Mode에서는 발행된 모양만 그립니다. Play Mode에 들어갈 때는 `PathPlayModeBuildReset`이 열린 씬의 모든 Provider(꺼진 오브젝트 포함)를 빌드 전 상태로 되돌립니다. 씬 리로드를 끈 프로젝트에서는 Unity가 직렬화하지 않는 필드를 그대로 두기 때문이며, 되돌리지 않으면 Edit Mode에서 그리려고 한 빌드나 Rebuild 버튼의 빌드가 Play Mode의 첫 빌드를 대신하고, 이미 한 번 보고한 빌드 오류가 Play Mode에서 다시 기록되지 않습니다. 되돌려도 리비전은 이어서 오르고 `PathChanged`는 보내지 않으며, `SetControlPoints`로 Edit Mode에서 준 좌표도 함께 지웁니다. 샘플이 던지면 같은 모양은 다시 그릴 수 있을 때까지 한 번만 기록합니다.

<p align="center">
  <img src="Images/editor-ui-multipath-inspector.png" alt="MultiPathData Inspector" width="48%">
  <img src="Images/editor-ui-waypoint-inspector.png" alt="PathWaypointSyncRegistry Inspector" width="48%">
</p>

## 검증

- EditMode 테스트: `Tools/run-transformpath-tests.sh`(macOS, Windows의 Git Bash). `Tools/run-transformpath-tests.sh PathQueueTests`처럼 이름을 주면 맞는 테스트만 돌립니다. 테스트마다 알림 순서 큐를 새로 쓰고(`PathBoundaryIsolatedTest`), 끝날 때 열린 작업이나 전달되지 않은 알림이 남으면 실패합니다.
- `PathPlayModeTests`는 Edit Mode 테스트 안에서 실제 Play Mode에 들어가 확인합니다(FlowField 테스트와 같은 방식이며, 이 프로젝트처럼 Enter Play Mode Options에서 도메인과 씬 리로드가 꺼져 있어야 전환을 넘어 테스트가 이어집니다). Edit Mode에서 빌드에 실패한 모양의 오류가 Play Mode에서 다시 기록되는지, Edit Mode에서 빌드된 꺼진 오브젝트의 경로가 Play Mode에서 현재 점으로 다시 빌드되는지, 샘플 씬이 오류와 빠진 참조 없이 재생되고 선이 그려지며 Queue 멤버가 출발점부터 간격을 두고 놓이는지를 봅니다. 이 테스트는 열려 있는 씬을 새 씬으로 바꿉니다.
- 작업 트리 대신 다른 커밋을 시험하려면 `UNITY_TREE`로 넘깁니다. 해시, 브랜치 이름, `HEAD` 모두 이 checkout 기준으로 풉니다.

## UML 갱신

원본은 `Docs/*.puml`이고, 렌더링한 PNG를 `Docs/Images`에 저장해 문서에 넣습니다. Graphviz 없이 PlantUML 1.2024.6으로 렌더링합니다. Docs 폴더에서 실행합니다.

```sh
java -Djava.awt.headless=true -Djava.io.tmpdir="$TMPDIR" -jar plantuml-1.2024.6.jar \
  -tpng -charset UTF-8 -o Images \
  transformpath-frame.puml transformpath-structure.puml transformpath-queue.puml
```

시스템에 Java가 없으면 Unity에 들어 있는 JDK(`<Unity.app>/../PlaybackEngines/AndroidPlayer/OpenJDK/bin/java`)를 씁니다. 임시 폴더에 쓸 수 없으면 종료 코드 0으로 0바이트 PNG가 나오니 파일 크기를 확인합니다. 한글은 macOS의 `Apple SD Gothic Neo` 글꼴로 렌더링합니다.
