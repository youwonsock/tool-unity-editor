# FlowField

같은 목적지로 가는 이동 주체가 많을 때, 주체마다 경로를 찾는 대신 격자 전체에 "이 칸에서는 어느 쪽으로 가라"를 한 번 계산해 두는 방향장(flow field) 시스템입니다. 이동 주체는 자기 위치로 방향과 속도 배율을 조회만 합니다.

- **두 공간:** 바닥을 걷는 주체용 `Surface2D`(지면 Raycast, 8방향, 경사·단차)와 나는 주체용 `Volume3D`(정육면체 칸, 26방향)를 같은 API로 다룹니다.
- **변하는 씬:** Goal, 움직이는 장애물, 속도·방향 Modifier가 바뀌면 바뀐 영역만 Physics로 다시 확인하고, 계산은 프레임 예산과 워커 스레드로 나눠 진행합니다.
- **미리 굽기:** Editor에서 필드 전체(`StaticBaked`)나 바닥과 장애물만(`BakedBase`) Asset으로 저장해 런타임 계산을 줄입니다.

| 항목 | 내용 |
| --- | --- |
| 개발 | 유원석 (You Won Sock) · [GitHub](https://github.com/youwonsock) · qazwsx233434@gmail.com |
| 환경 | Unity 2023.2.20f1, C#, Burst Job (샘플 표시는 URP 16.0.6, UGUI) |
| 예제 | `Samples/Scenes/FlowFieldSample.unity` (Surface2D, 물리 에이전트 1,000개), `FlowFieldVolume3DSample.unity` (Volume3D), `FlowFieldComponentsSample.unity` (컴포넌트만으로 구성한 가장 작은 예제) |
| 규모 | Surface2D 최대 10만 칸, Volume3D 최대 100만 칸(설정 검사가 넘는 격자를 거부). 더 넓은 공간은 [World 영역](Docs/TechnicalNotes.md#world-영역)으로 잇습니다 |
| 테스트 | Editor 회귀 테스트 312개 (`Dev/Tests`)와 규모 측정 |
| 문서 | 설정·Bake·API·실패 규칙은 [Usage.md](Docs/Usage.md), 구현 세부는 [TechnicalNotes.md](Docs/TechnicalNotes.md) |
| 라이선스 | [MIT](../../../LICENSE) |

<p align="center">
  <img src="Docs/Images/demo-surface2d.gif" alt="Surface2D: 물리 에이전트 1,000개가 동쪽 경사로로 돌아가다가, 서쪽 경사로의 게이트를 열자 다시 빌드된 필드를 따라 서쪽으로 방향을 바꾸는 모습" width="100%">
</p>
Surface2D 에이전트 1,000개가 미로를 지나 위층 Goal로 갑니다. 서쪽 경사로의 게이트가 막혀 동쪽으로 돌아가던 군중이, 게이트를 열자 다시 빌드된 필드를 따라 서쪽 경사로로 방향을 바꿉니다(2배속, 게임 시간을 고정해 캡처). Volume3D는 아래 [화면](#화면)에 있습니다.

## 결과 요약

| | 결과 | 조건 |
| --- | --- | --- |
| `TrySample` | 한 번 **약 1~2 µs**, 호출당 할당 없음. 격자 크기에는 거의 상관없고, 반영 대기 중인 장애물 변화가 있으면 약 0.5 µs 늘지만 그 수(8~64개)에는 상관없음. 에이전트 1,000개면 FixedUpdate당 약 1~2 ms(호출 시간 × 1,000으로 계산) | 두 공간 모드, Editor(Mono) |
| Volume3D 갱신 | 100만 칸에서 Goal·장애물 이동이 **3~4프레임(50~67 ms)** 뒤 반영, 메인 스레드는 합계 0.4 ms 이하 | 60 fps, 프레임 예산 2 ms |
| Surface2D 갱신 | 10만 칸에서 Goal·장애물 이동이 **5프레임(83 ms)** 뒤 반영(다른 실행에서는 9프레임까지), 가장 긴 프레임 2.1 ms. 단, 첫 빌드와 바닥 형상 변경은 **한 프레임 23~27 ms**로 예산을 넘음([한계](#한계)) | 60 fps, 프레임 예산 2 ms |
| 성능 개선 | 측정으로 찾은 병목을 고쳐 Surface2D 10만 칸의 가장 긴 프레임 **93 ms → 23~27 ms**, 불확실 영역 64개일 때 조회 **37~73 µs → 2 µs 미만**, Modifier가 없을 때 Volume3D 100만 칸 메모리 **112 MB → 81 MB**. 결과는 비트 단위로 같음 | 같은 측정, 아래 [개선 전후](#개선-전후) |
| 메모리 | Surface2D 칸당 약 190 B(10만 칸 18 MB), Volume3D 칸당 85 B(100만 칸 81 MB, Modifier가 있으면 칸당 32 B 더). 추가 Goal 하나는 칸당 55~175 B, Agent 유형 하나는 47~149 B 더 | 다음 빌드용 예비 배열 포함 |
| 검증 | 회귀 테스트 312개 통과. 필드 해시, Bake 결과, Burst가 컴파일하기 전 관리 코드로 돈 Job도 같은 비트를 내는지 포함. 측정한 갱신 프레임에서 GC 0번 | Editor |

수치는 Apple M4 Pro, Unity Editor에서 2026-11-30에 쟀습니다. 조건과 전체 표는 아래 [성능](#성능)에 있습니다.

## 문제와 접근

**문제:** 수백, 수천 개의 주체가 같은 곳으로 갈 때 주체마다 경로를 찾으면(A\*, NavMeshAgent) 비용이 주체 수에 비례하고, Goal이나 장애물이 바뀔 때마다 모두 다시 찾아야 합니다. NavMesh는 바닥 위 이동만 다루므로 나는 주체에는 다른 방법이 필요합니다.

**접근:** Goal에서 거꾸로 넓혀 가는 탐색(BFS) 한 번으로 모든 칸의 다음 칸을 정해 두면, 주체가 몇 개든 조회는 칸 하나를 읽는 일입니다. `FlowFieldManager` 하나가 다음 순서로 필드를 만들고 게시합니다.

1. **입력:** Goal, 장애물, Modifier의 변화는 API 호출과 컴포넌트 통지로 받습니다. 통지가 바뀐 곳을 알려 주므로 씬을 폴링하지 않습니다(선택 기능인 미등록 장애물 sweep만 주기적으로 조회합니다).
2. **칸 만들기:** Surface2D는 `RaycastCommand` 묶음으로 바닥 높이와 법선을 얻어 경사·단차로 걸을 수 있는 칸과 이웃 연결을 정하고, Collider가 닿는 칸을 막습니다. Volume3D는 64칸씩 `OverlapBox` 한 번으로 후보 Collider를 모으고, 후보가 닿는 칸만 칸 상자로 막힘을 확인합니다. 장애물이 움직이면 그 영역만 다시 확인합니다.
3. **풀이:** Goal에서 BFS를 Burst Job으로 워커 스레드에서 돌려 칸마다 다음 칸과 방향을 정합니다.
4. **합성:** Goal 영향 밖의 칸에는 Default Direction을 쓰고, 그 위에 Modifier(속도 배율, 방향 노이즈)를 Priority 순서로 덮습니다.
5. **게시:** 완성된 필드만 바꿔 끼웁니다. 다음 빌드가 도는 동안에도 조회는 이전 필드로 답하고, 내용이 실제로 바뀌었을 때만 `Revision`과 `FieldChanged`가 움직입니다.
6. **샘플:** `TrySample(position)`은 게시된 값을 읽은 뒤 안전 규칙으로 고칩니다. 알렸지만 아직 반영되지 않은 영역(불확실 영역)에서는 멈추고, 새로 막힌 칸 안에서는 밖으로 내보내며, 낙차나 격자 밖으로 이끄는 방향은 멈춥니다.

같은 파이프라인 위에 세 가지를 더 얹었습니다.

- **추가 Goal:** 여러 목적지를 두고 가장 가까운 목적지로 답합니다.
- **Agent 유형:** 크기와 등반 능력이 다른 주체마다 다른 필드를 만듭니다.
- **World 영역:** Additive 장면에 걸친 여러 Manager를 하나의 탐색으로 잇습니다.

### 한계

- 경로는 칸 해상도의 8·26방향입니다. 경로 다듬기, 높이 보정, 주체 사이의 회피, 충돌은 이동 시스템의 몫입니다.
- Surface2D의 바닥·장애물·Goal 범위 단계는 Physics 결과를 한 스냅샷으로 얻으려고 한 프레임에 돌므로, 큰 격자에서는 그 프레임이 예산을 넘습니다(10만 칸에서 첫 빌드와 바닥 형상 변경 때 약 23~27 ms, Goal·장애물 이동 때 약 2 ms). 이 프레임은 워커 스레드에서 도는 Job의 끝을 기다리므로, 워커 스레드가 느린 순간에는 50~65 ms까지 길어졌습니다.
- `TrySample`은 불확실 영역을 칸마다 표시한 배열로 확인합니다. 새 필드가 게시되어 영역이 줄면, 그 뒤 첫 `TrySample`이 남은 영역의 칸을 다시 표시합니다. 넓은 영역이 남아 있으면 그 호출 한 번이 그 칸 수만큼 걸립니다.
- 장애물 변화는 그 영역만 Physics로 다시 확인하지만, Goal이나 장애물이 바뀐 빌드의 풀이(BFS)는 격자 전체를 다시 돕니다.
- 추가 Goal과 Agent 유형마다 필드 한 벌을 더 가지므로 메모리가 그 수에 비례합니다(Surface2D 10만 칸에서 Goal 하나 16 MB, 유형 하나 14 MB).
- Agent 유형마다 지면 scan과 장애물 조회를 따로 하므로, 유형 하나가 첫 빌드와 바닥 형상 변경에 예산을 넘는 프레임을 한 번 더 만듭니다. Ryzen 7 5800X에서 Surface2D 10만 칸의 첫 빌드는 메인 스레드 합계가 유형 없이 54~83 ms, 유형 하나를 더하면 110~174 ms, 둘이면 168~246 ms였고(따로 잰 두 번의 범위, 한 번 안에서는 유형 수에 비례), 가장 긴 프레임은 한 번 안에서 유형 수와 상관없이 같았습니다(37~43 ms와 62~68 ms). 유형들이 지면 Raycast 결과를 나눠 쓰게 하지는 않았습니다. 지면 scan 전체가 그 프레임의 절반쯤(20~33 ms)이지만 유형마다 다른 경사·단차 판정이 그 안에 들어 있고, 세션마다 빌드를 시작하는 프레임이 달라 "지면과 장애물을 한 프레임의 Physics로" 규칙을 풀어야 하기 때문입니다.
- Volume3D에서 빌드 도중 Goal을 지우면 그 빌드가 가져간 배열은 예비로 돌아오지 않아 다음 빌드가 새로 할당합니다(같은 기기의 100만 칸에서 약 29 MB, 메인 스레드 약 4 ms. 다섯 번 모두 빌드 도중에 지운 것을 확인한 측정입니다). 평소의 Goal 이동은 할당이 없습니다.
- World 영역은 Goal이 계속 움직이면 먼 영역이 옛 필드에 머물 수 있고, Goal을 옮긴 직후 잠시 새 위치와 이웃의 옛 필드가 섞입니다. 세부는 TechnicalNotes의 [World 영역](Docs/TechnicalNotes.md#world-영역)에 있습니다.

## 설계 결정

| 결정 | 이유 |
| --- | --- |
| 파이프라인은 Session 하나, 공간마다 다른 계산만 Builder(전략) | 두 공간 모드가 같은 수명, 상태 전이, 이벤트, 실패 규칙을 갖습니다. 동작 시나리오 테스트는 Session 수준의 상태만 읽으므로 Builder 내부를 바꿔도 그대로 씁니다 |
| 완성된 필드만 게시하고, 교체된 배열은 다음 빌드에 재사용 | 빌드 중에도 조회가 끊기지 않고, 계속 움직이는 Goal에도 결과가 이어집니다. 큰 배열을 빌드마다 새로 할당하지 않습니다 |
| 프로젝트 전체에 프레임 예산 하나(기본 2 ms), BFS는 워커 스레드 | Manager가 여러 개여도 메인 스레드 비용이 예산 하나를 나눠 쓰고, 가장 무거운 풀이는 메인 스레드를 막지 않습니다 |
| 폴링 대신 통지, 반영 전까지는 그 영역에서 정지 | 바뀌지 않은 씬에 비용을 쓰지 않습니다. 옛 필드를 따라 새 장애물 쪽으로 걸어 들어가지 않습니다 |
| Burst Job이 관리 배열에 직접 씀 (GC 핀 고정) | NativeArray에서 복사하지 않고 게시하며, 조회와 Bake는 Native 수명을 다루지 않습니다 |
| 공간별 칸 읽기는 struct cell view, 안전 규칙은 한 벌 | 규칙 안에 공간 분기가 없고, 조회에 할당이나 박싱이 없습니다 |
| 잘못된 설정은 Init에서 예외, 실행 중 오류는 Fault 상태 | Inspector, Bake, Init이 같은 검사(`TryValidate`, Bake는 Asset에 상관없는 규칙을 뺀 `TryValidateBakeSettings`)와 문구를 씁니다. 실행 중에는 예외 대신 `RequestRebuild()`로 재시도할 수 있는 상태가 됩니다 |
| NavMesh 대신 방향장 | 같은 Goal로 가는 군중은 필드 한 번으로 모두 답하고, 바닥이 없는 3D 공간도 같은 방식으로 다룹니다. 주체마다 목적지가 다르다면 NavMesh가 맞습니다 |

## 성능

`Dev/Tests`의 `FlowFieldScaleBenchmark`로 2026-11-30에 지금 코드를 쟀습니다. Apple M4 Pro, Unity 2023.2.20f1 Editor Play Mode(Mono + Burst)입니다.

<details>
<summary>측정 조건</summary>

- **씬:** 빈 씬에 상자 장애물을 seed로 흩뿌렸습니다. 모두 `RuntimeDynamic`, 1 m 칸입니다.
- **프레임:** 런타임 드라이버를 끄고 테스트가 Scheduler를 60 fps 한 프레임마다 한 번(예산 2 ms) 진행합니다. 프레임의 나머지 시간은 워커 스레드에 남깁니다.
- **Burst:** Job은 측정 전에 동기로 컴파일하고, 안전 검사는 켜진 Editor 기본 설정입니다.
- **반영까지:** 입력부터 필드가 그 입력을 반영할 때까지입니다. 한 프레임은 16.7 ms이고, 진행 시간이 더 길면 그만큼입니다.
- **집계:** 5회 반복의 중앙값입니다(첫 빌드는 3회). 가장 긴 프레임은 반복마다 가장 긴 프레임 하나를 골라 그 중앙값을 적었습니다.
- **GC:** 진행마다 `GC.CollectionCount(0)`과 관리 힙을 잽니다. 표의 Goal·장애물 이동과 바닥 형상 변경은 모든 프레임에서 GC가 0번이었습니다. GC는 Volume3D 100만 칸 첫 빌드(45 MB를 할당)에서만 한 번 돌았고, 가장 긴 프레임 밖이었습니다.
- **반복 실행:** 같은 코드로 두 번 돌려, 두 값이 다른 칸은 범위로 적었습니다. Surface2D 10만 칸의 Goal·장애물 이동은 합성을 프레임 예산에 맞춰 여러 프레임에 나눠 하므로 그 프레임 수가 실행마다 달라, 같은 런타임 코드의 다른 실행에서는 Goal 이동이 9프레임까지 걸렸습니다.
- **Player:** Player와 IL2CPP에서는 재지 않았습니다.

</details>

### 빌드와 갱신

| 규모 | 상황 | 반영까지 | 메인 스레드 합계 | 가장 긴 프레임 |
| --- | --- | ---: | ---: | ---: |
| Surface2D 158×158 (24,964칸, 상자 75개) | 첫 빌드 | 2프레임 (33 ms) | 8.0~8.7 ms | 6.3~6.8 ms |
| | Goal 이동 | 2프레임 (33 ms) | 2.2 ms | 1.8~1.9 ms |
| | 등록 장애물 이동 | 2프레임 (33 ms) | 2.4~2.5 ms | 1.8~1.9 ms |
| | 바닥 형상 변경 | 2프레임 (33 ms) | 7.8~8.2 ms | 5.7~6.3 ms |
| Surface2D 316×316 (99,856칸, 상자 302개) | 첫 빌드 | 6프레임 (106~107 ms) | 30 ms | 23 ms |
| | Goal 이동 | 5프레임 (83 ms) | 8.0 ms | 2.1 ms |
| | 등록 장애물 이동 | 5프레임 (83 ms) | 9.3~9.6 ms | 2.1 ms |
| | 바닥 형상 변경 | 6프레임 (107~111 ms) | 32~37 ms | 23~27 ms |
| Volume3D 50³ (125,000칸, 상자 25개) | 첫 빌드 | 29프레임 (0.5초) | 55~56 ms | 2.1 ms |
| | Goal 이동 | 2프레임 (33 ms) | 0.1 ms 미만 | 0.1 ms 미만 |
| | 등록 장애물 이동 | 2프레임 (33 ms) | 0.3 ms | 0.3 ms |
| Volume3D 100³ (1,000,000칸, 상자 200개) | 첫 빌드 | 248~259프레임 (4.1~4.3초) | 0.50~0.52초 | 4.2~5.2 ms |
| | Goal 이동 | 3~4프레임 (50~67 ms) | 0.1 ms 미만 | 0.1 ms 미만 |
| | 등록 장애물 이동 | 4프레임 (67 ms) | 0.4 ms | 0.4 ms |

- **Volume3D:** 빌드 단계를 예산에 맞춰 나눕니다. 예산을 넘는 프레임은 한 번에 나눌 수 없는 일(전체 크기 배열 하나의 할당과 복사, 게시 전 내용 비교) 때문입니다. Goal과 장애물 이동은 장애물 결과를 재사용하거나 바뀐 영역만 다시 조회하므로 몇 프레임 안에 반영되고, 격자 전체의 BFS는 워커 스레드에서 돕니다.
- **Volume3D 첫 빌드:** 모든 칸을 Physics로 확인하는 일을 메인 스레드에서 2 ms씩 나눠 하므로 100만 칸에서 수 초가 걸립니다. 이 단계의 시간은 실행마다 크게 달라, 같은 런타임 코드로 따로 잰 네 번은 4.6~8.7초였습니다. 큰 공간은 `BakedBase`나 `StaticBaked`로 구워 이 확인을 건너뜁니다.
- **Surface2D:** 바닥, 장애물, Goal 범위 단계를 Physics 한 스냅샷으로 맞추려고 한 프레임에 돌립니다. 10만 칸에서는 첫 빌드와 바닥 형상 변경 때 약 23~27 ms 프레임이 한 번 생기고, Goal·장애물 이동 때 가장 긴 프레임은 약 2 ms입니다. 바닥 형상 변경은 `NotifyCellsDirty`로 알릴 때만 일어납니다.
- **바닥 형상 변경의 긴 프레임:** 바닥 형상 변경을 80번 더 돌려 보니 세 번은 그 프레임이 49~65 ms였습니다. 단계마다 시간을 재 보니 그때는 워커 스레드에서 도는 단계(ray 만들기, Raycast, hit 읽기, 지면 검사, Topology)가 모두 함께 2~4배 느려졌고, 메인 스레드에서만 도는 장애물 확인(약 4 ms)은 그대로였으며, GC는 없었습니다. 특정 단계의 코드가 아니라 그 순간 워커 스레드의 처리량이 떨어진 것으로 보이며, 이 프레임이 워커 스레드의 Job을 기다리는 구조라서 그만큼 길어집니다.

### `TrySample` 비용

무작위 위치 200,000곳에서 `TrySample`의 호출당 시간(µs)입니다. 두 번 돌린 범위입니다.

| 불확실 영역 | Surface2D 10만 칸 | Volume3D 100만 칸 |
| ---: | ---: | ---: |
| 0 | 1.48~1.54 | 1.09~1.22 |
| 8 | 1.81~1.84 | 1.62~1.81 |
| 64 | 1.81~1.82 | 1.69~1.82 |

- 비용은 격자 크기에 거의 상관없습니다(Surface2D 2.5만 칸 1.40~1.45 µs, 10만 칸 1.48~1.54 µs). 불확실 영역이 있으면 그 칸의 표시를 한 번 더 읽으므로 약 0.5 µs 늘지만, 영역 수에는 상관없습니다.
- 호출 20만 번 동안 GC는 한 번도 돌지 않았습니다. 관리 힙은 처음 영역이 생긴 측정에서만 칸당 4 B(10만 칸 0.4 MB, 100만 칸 4 MB)만큼 한 번 늘었고, 이는 칸 표시 배열의 할당입니다. 호출당 할당은 없습니다.
- 장애물 변화를 알리면 그 영역은 새 필드가 게시될 때까지 불확실 영역입니다. 그동안 그 영역에서는 멈춥니다.
- 샘플 씬(물리 에이전트 1,000개, 렌더링 포함)은 Editor Play Mode에서 약 220 fps로 돕니다(2026-11-30, 측정 테스트와 따로 잼).
- **묶음 조회:** `TrySampleMany`는 준비 확인과 최신 칸 받기를 묶음에 한 번만 하고, 칸 읽기와 안전 규칙은 위치마다 그대로 돕니다. 그래서 줄어드는 폭이 크지 않습니다. 다른 기기(Ryzen 7 5800X, Windows, 배치 실행한 Editor, 2026-12-05)에서 같은 위치 200,000곳을 번갈아 재니 위치당 Surface2D 10만 칸은 4.9 µs에서 3.7 µs로, Volume3D 100만 칸은 3.6 µs에서 3.3 µs로 줄었습니다. 위 표와 다른 기기이므로 절댓값이 아니라 두 경로의 비만 봅니다. 샘플 씬의 에이전트는 이 묶음 조회로 읽습니다.

### 메모리

| 규모 | 관리 힙 | 칸당 | 추가 Goal 하나 | Agent 유형 하나 |
| --- | ---: | ---: | ---: | ---: |
| Surface2D 24,964칸 | 4.7 MB | 197 B | 4.2 MB (칸당 175 B) | 3.5 MB (칸당 149 B) |
| Surface2D 99,856칸 | 18.3 MB | 192 B | 16.3 MB (칸당 171 B) | 13.8 MB (칸당 145 B) |
| Volume3D 125,000칸 | 10.2 MB | 85 B | 6.6 MB (칸당 55 B) | 5.6 MB (칸당 47 B) |
| Volume3D 1,000,000칸 | 81.1 MB | 85 B | 52.5 MB (칸당 55 B) | 44.8 MB (칸당 47 B) |

- **관리 힙:** Goal 이동과 장애물 이동을 마친 뒤 Manager가 늘린 관리 힙입니다. 게시 필드, 다음 빌드가 쓸 예비 배열, Surface2D의 작업 공간을 포함합니다.
- **추가 Goal 하나:** `Shared` Goal 하나를 더해 빌드하고 한 번 옮긴 뒤 늘어난 양입니다. Goal 층 한 벌과 다음 게시용 예비 층(Surface2D는 작업 공간도)입니다.
- **Agent 유형 하나:** 기본 유형만으로 새로 시작한 상태와 유형 하나(Clearance 0.5)를 더해 새로 시작한 상태의 차이입니다. 그 유형의 필드 한 벌이고, 새로 시작한 상태끼리 비교했으므로 그 유형이 갱신을 거치며 갖게 될 예비 배열은 들어 있지 않습니다.
- **Volume3D:** Modifier가 없으면 최종 방향·속도 배열이 기본 배열을 그대로 씁니다. Modifier가 등록되면 최종 배열과 그 예비로 칸당 32 B가 더 듭니다.
- 불확실 영역이 처음 생기면 칸당 4 B의 표시 배열이 더 생깁니다.

### 개선 전후

같은 측정으로 병목을 찾고 고쳤습니다. 모든 변경 뒤 회귀 테스트가 그대로 통과하고, 필드 해시와 Bake 결과가 비트 단위로 같습니다. 후는 위 표와 같은 실행입니다.

| 항목 | 전 | 후 |
| --- | ---: | ---: |
| Surface2D 10만 칸, 첫 빌드의 가장 긴 프레임 | 93 ms | 23 ms |
| Surface2D 10만 칸, 바닥 형상 변경의 가장 긴 프레임 | 93 ms | 23~27 ms |
| Surface2D 10만 칸, Goal 이동의 가장 긴 프레임 | 6.3~6.6 ms | 2.1 ms |
| Surface2D 10만 칸, 등록 장애물 이동의 가장 긴 프레임 | 5.6~8.2 ms | 2.1 ms |
| `TrySample`, 불확실 영역 0개 (두 모드) | 1.8~2.0 µs | 1.1~1.5 µs |
| `TrySample`, 불확실 영역 64개 (두 모드) | 37~73 µs | 1.7~1.8 µs |
| Volume3D 100만 칸, 메모리 (Modifier 없음) | 112 MB (칸당 117 B) | 81 MB (칸당 85 B) |
| Volume3D 100만 칸, Goal 이동의 메인 스레드 합계 | 0.8 ms | 0.1 ms 미만 |

<details>
<summary>무엇을 바꿨나</summary>

1. **찾기:** 단계마다 시간을 재 보니 10만 칸 바닥 scan의 약 90 ms 가운데 실제 Raycast는 8~10 ms였고, 나머지는 ray를 만들고 hit을 읽는 관리 코드 루프와 scan 결과 검사였습니다. Goal 이동에서는 메인 스레드에서 한 줄로 도는 Topology Job이 3~5 ms였습니다.
2. **바닥 scan:** ray 만들기, hit 읽기, 결과 검사를 칸마다 나눠 워커 스레드에서 돌립니다. 이 Job은 일부러 Burst로 컴파일하지 않았습니다. Surface2D의 다른 Job은 float 연산을 단계마다 반올림하는 규칙으로 Burst와 관리 코드가 같은 비트를 내게 맞췄지만, 바닥 scan의 높이·법선 계산은 그 규칙 없이 메인 스레드에서 돌던 관리 코드입니다. 그 코드를 그대로 워커 스레드에서 돌려야 비트가 그대로이고, 커밋된 Bake Asset과 필드 해시가 바뀌지 않습니다.
3. **Topology:** 칸마다 독립인 정수 계산이라 병렬 Job으로 바꿨습니다.
4. **불확실 영역:** `TrySample`마다 모든 영역과 겹침을 확인하던 것을 칸마다 표시한 배열을 읽도록 바꿨습니다. 표시는 영역이 바뀔 때 다시 찍습니다. 영역이 없을 때는 칸 중심 계산도 하지 않게 되어, 영역 0개의 비용도 줄었습니다. seed를 고정한 영역 변화로 모든 칸의 답이 예전 규칙과 같은지 확인하는 테스트를 더했고, 검토에서 찾은 경우(합친 영역의 모서리가 float 반올림으로 한 ulp 안쪽으로 들어오는 경우)도 테스트로 고정했습니다.
5. **추가 Goal:** Surface2D 추가 Goal이 게시마다 배열을 모두 새로 할당하던 것을, 직전에 대체된 층의 배열에 복사하도록 바꿨습니다(Volume3D와 같은 방식).
6. **Volume3D 최종 필드:** Modifier가 없으면 최종 방향·속도 배열이 기본 배열을 그대로 쓰게 했습니다. 100만 칸에서 Goal 이동마다 하던 16 MB 복사와, 그만큼의 최종 배열과 예비 배열이 없어졌습니다. 한 배열이 기본과 최종으로 두 번 쓰이지 않도록 예비 배열 규칙을 고쳤고, Modifier 등록·변경·해제와 Goal 이동, 영역 알림, 다시 빌드를 seed로 섞은 storm 뒤의 필드가 새로 만든 필드와 같은지 확인하는 테스트를 더했습니다.
7. **바닥 형상 변경:** 격자 전체의 장애물을 다시 확인할 때 확인 높이를 칸마다 다시 훑지 않고, 바닥을 검사할 때 같은 칸들로 구해 둔 높이 범위를 씁니다.

</details>

## 시작하기

1. `Samples/Scenes/FlowFieldSample.unity`(Surface2D) 또는 `FlowFieldVolume3DSample.unity`(Volume3D)를 Play합니다. 조작법은 화면에 나옵니다. 코드 없이 컴포넌트만으로 붙이는 방법은 `FlowFieldComponentsSample.unity`에 있습니다. Goal은 `FlowFieldGoalTarget`, 움직이는 문은 `FlowFieldDynamicObstacle`, 느린 구역은 `FlowFieldSpeedModifier`이고, 컨트롤러는 에이전트를 만들고 `TrySampleMany`로 움직이기만 합니다. macOS 입력 소스가 한글이면 샘플의 글자 키가 동작하지 않습니다.
2. 새 씬에서는 GameObject에 `FlowFieldManager`를 붙이고 Space Mode, Bake Bounds Local, Cell Size, Ground Layer(Surface2D), 장애물 Layer를 정합니다. Manager는 회전 없이 단위 Scale로 둡니다.
3. Play Mode에서는 `Awake`가 스스로 `Init()`합니다. 설정이 잘못되면 Inspector가 미리 보여 준 것과 같은 문구로 `InvalidOperationException`을 던집니다.
4. 움직이는 장애물에는 `FlowFieldDynamicObstacle`, 움직이는 Goal에는 `FlowFieldGoalTarget`을 붙입니다. 알리지 않은 변화는 반영되지 않습니다.
5. 이동 주체에서 `TrySample()`을 호출합니다. Scene View에서 방향장을 보려면 Manager Inspector의 "Add Display Settings"를 누릅니다.

```csharp
using Common.FlowField;
using UnityEngine;

public sealed class FlowFieldReadmeMover : MonoBehaviour
{
    [SerializeField] private FlowFieldManager _flowField = null;
    [SerializeField, Min(0f)] private float _moveSpeed = 3f;

    private void FixedUpdate()
    {
        IFlowFieldProvider provider = _flowField;
        Vector3 velocity = Vector3.zero;

        if (_flowField != null
            && provider.TrySample(transform.position, out FlowFieldSample sample)
            && sample.HasCell
            && sample.SpeedMultiplier > 0f)
        {
            velocity = sample.Direction * (_moveSpeed * sample.SpeedMultiplier);
        }

        transform.position += velocity * Time.fixedDeltaTime;
    }
}
```

`TrySample()`이 false면 초기화 전·Fault·결과 없음·격자 밖·잘못된 좌표이므로 멈춥니다([실패 규칙](Docs/Usage.md#실패-규칙)). true여도 Goal 도착, 장애물, 안전 규칙 때문에 속도 배율이 0일 수 있습니다.

## 사용법

### 컴포넌트

| 컴포넌트 | 하는 일 |
| --- | --- |
| `FlowFieldManager` | 설정을 직렬화하고 계산 세션을 가집니다. 조회(`IFlowFieldProvider`)와 입력(`IFlowFieldController`) API를 구현합니다. 끄면 결과를 버리고 멈추며, 다시 켜면 처음부터 빌드합니다 |
| `FlowFieldDynamicObstacle` | 켜져 있는 동안 지정한 Collider를 등록하고, Bounds가 바뀌면 프레임당 한 번 이동을 알립니다 |
| `FlowFieldGoalTarget` | 켜져 있는 동안 자기 위치를 Goal로 정하고, 움직이면 다시 정합니다 |
| `FlowFieldSpeedModifier`, `FlowFieldNoiseModifier` | Trigger Collider 안 칸의 속도 배율을 곱하거나, 방향을 위치마다 고정된 각도로 돌립니다. Priority가 낮은 것부터 합성합니다 |
| `FlowFieldWorld` (Asset) | Manager들을 영역으로 묶어 격자가 닿는 곳에서 잇습니다. World Goal과 영역을 넘는 장애물·Modifier 등록을 맡습니다 |
| `FlowFieldDisplaySettings` | Scene View 표시 옵션입니다. 계산은 바꾸지 않습니다 |

### 런타임 API

`FlowFieldManager`가 `IFlowFieldController`(입력)와 그 기반인 `IFlowFieldProvider`(조회)를 구현합니다. 이동 시스템은 `IFlowFieldProvider`만 받으면 됩니다. 명령은 입력을 받아 두기만 하고, 계산은 Scheduler가 프레임마다 진행합니다.

| 하는 일 | 호출 |
| --- | --- |
| 조회 | `TrySample(position, out sample)` → `Direction`, `SpeedMultiplier`, `SurfaceNormal`. 여러 위치는 `TrySampleMany(positions, samples, sampled)`로 한 번에 읽습니다(위치마다 같은 결과). 상태는 `State`, `IsReady`, `IsRebuilding`, `IsFaulted`, 변화는 `FieldChanged`, `StateChanged`, `Revision` |
| Goal | `SetGoal(FlowFieldGoalRequest.Position(position, radius))`, `FlowFieldGoalRequest.Target(transform)`, `FlowFieldGoalRequest.None` |
| 추가 Goal | `AddGoal(kind, request)`의 핸들로 `TrySample(position, handle, out sample)`, `TrySampleNearestShared(position, out sample, out handle)` |
| Agent 유형 | `TryGetAgentType(name, out type)`의 유형으로 `TrySample(position, type, out sample)` |
| 장애물 | `RegisterDynamicObstacle` → `NotifyDynamicObstacleMoved` → `UnregisterDynamicObstacle`. 등록하지 않은 변화는 `NotifyObstacleRegionDirty(bounds)` |
| Modifier | `RegisterVectorModifier`, `NotifyModifierChanged`, `UnregisterVectorModifier` (`IFlowFieldVectorModifier`를 직접 구현할 수 있음) |
| 다시 빌드와 수명 | `RequestRebuild()`(Fault 재시도 포함), `NotifyCellsDirty()`(바닥 형상 변경), `Release()` → `SetSpaceMode()` → `Init()` |
| 빌드 예산 | `FlowFieldBuildSettings.BudgetMilliseconds` (기본 2 ms, 프로젝트 전체) |

Manager 설정 항목, Bake 절차, API마다의 세부 동작, 상태마다 각 호출이 돌려주는 값과 예외 문구는 [사용 규칙](Docs/Usage.md)에 있습니다.

### Bake

1. Bake Mode를 `StaticBaked`나 `BakedBase`로 두고 씬을 저장합니다.
2. Edit Mode에서 Manager Inspector의 "Bake / ReBake FlowField"(또는 `Tools/FlowField/Bake All Managers In Open Scenes`)를 누릅니다.
3. 씬 옆 `<씬 이름>/` 폴더에 Asset을 만들고 Manager에 연결합니다.

`StaticBaked`는 Physics와 BFS 없이 필드 전체를 로드하고, Default Direction과 Modifier만 로드한 뒤 합성합니다. `BakedBase`는 바닥과 장애물 막힘만 가져와 Goal과 장애물 변화는 런타임에 계산합니다.


## 화면

**Surface2D:** 왼쪽은 서쪽 경사로의 게이트가 막혀 동쪽으로 돌아가는 기본 흐름, 오른쪽은 게이트를 열고 다음 Goal로 바꾼 뒤의 흐름입니다.

<p align="center">
  <img src="Docs/Images/feature-surface2d-runtime-baseline.png" alt="Surface2D: 서쪽 경사로가 막혀 물리 에이전트 1,000개가 미로를 돌아 동쪽 경사로로 가는 모습" width="48%">
  <img src="Docs/Images/feature-surface2d-runtime-rebuild.png" alt="Surface2D Goal·장애물 변경 후 화면" width="48%">
</p>

**Scene View 미리보기:** 왼쪽은 Surface2D의 방향장, 오른쪽은 Volume3D의 가운데 Y 단면입니다. 표시 표본을 줄여도 계산 해상도는 바뀌지 않습니다.

<p align="center">
  <img src="Docs/Images/feature-surface2d-editor-overview.png" alt="Surface2D Scene View 방향장 미리보기" width="44%">
  <img src="Docs/Images/feature-volume3d-editor-slice.png" alt="Volume3D 가운데 Y 단면 Scene View 방향장" width="44%">
</p>

**Volume3D:** 왼쪽은 Bounds 안 모든 칸의 방향이 장애물을 입체적으로 돌아 Goal로 모이는 Scene View 표시, 오른쪽은 그 필드를 따라 막대를 넘어 위쪽 Goal로 올라가는 비행 에이전트 64개입니다. 코너가 막힌 대각선 이동은 막습니다.

<p align="center">
  <img src="Docs/Images/feature-volume3d-editor-full-volume.png" alt="Volume3D: Bounds 안 모든 칸의 방향이 장애물을 입체적으로 돌아 Goal로 모이는 Scene View 표시" width="39%">
  <img src="Docs/Images/demo-volume3d.gif" alt="Volume3D: 비행 에이전트 64개가 막대를 넘어 위쪽 Goal로 올라가는 모습" width="51%">
</p>

## 테스트

`Window > General > Test Runner`의 EditMode에서 `Common.FlowField.Tests`를 실행합니다(312개, 약 25분). 시나리오가 샘플 씬을 열고 Play Mode에 직접 들어가므로, Enter Play Mode Options의 도메인·씬 다시 불러오기가 꺼져 있어야 합니다(이 프로젝트의 설정).

| 분류 | 확인하는 것 |
| --- | --- |
| `Gate` | 두 샘플 씬 × Bake Mode 셋의 필드 해시가 기준값과 같은지, Edit Mode Bake 결과가 커밋된 Asset과 같은지, Burst와 관리 코드의 float 결과가 비트 단위로 같은지, 입력·수명 storm 뒤의 필드가 새로 만든 필드와 같은지 |
| `Protocol`, `SpaceMode` | 빌드 단계, 풀이 중 Stop·Release, 거부·폐기된 빌드, 증분 결과와 새 결과의 일치, Space Mode 편집과 Fault 재시도 |
| `Safety` | 움직이는 샘플이 막힘, 지면 없음, 격자 밖, 낙차로 향하지 않는지, 불확실 영역의 칸 표시가 영역 규칙과 같은지 |
| `Obstacles`, `Modifiers` | 등록·해제·파괴·순간이동, 불확실 영역, 미등록 장애물 sweep, 한 번의 조회 상한(4,096)을 넘는 장애물 수, Modifier Priority |
| `Goal`, `Agents`, `World` | 추가 Goal, Agent 유형, World 영역의 경계 걸음 수와 장면 스트리밍, World Bake |
| `EditorBake` | Editor 미리보기, Bake 거부·대상·복제·다시 Bake |

- 규칙으로 정할 수 없는 기대값(필드 해시, 셀 수)은 기록값으로 고정합니다. Edit Mode storm은 seed와 단계 번호로 같은 실행을 다시 만듭니다.
- **빠른 묶음:** Play Mode에 들어가지 않고 Bake도 기다리지 않는 fixture는 `Fast` 분류도 가집니다(약 30초). 코드를 고친 뒤 먼저 이 묶음을 돌립니다.
- **배치 실행:** `Tools/run-flowfield-tests.sh`가 작업 폴더의 스냅샷에서 전체를 돌리므로 열어 둔 Editor를 닫지 않아도 됩니다. `--fast`는 빠른 묶음만, `--category 이름`은 그 분류만 돌립니다(macOS, Windows의 Git Bash).
- 규모 측정(`FlowFieldScaleBenchmark`)은 `Tools > FlowField > Benchmark > Measure Scale`로 시작합니다. 결과는 `Library/FlowFieldBenchmarks/scale.json`과 Console에 남습니다. 어셈블리 전체를 실행하면 이 측정은 건너뜀(Ignored)으로 표시됩니다.

분류마다의 세부는 TechnicalNotes의 [회귀 테스트](Docs/TechnicalNotes.md#회귀-테스트)에 있습니다.

## 다른 프로젝트로 옮기기

- `Assets/_FlowField/Script/` 폴더를 `.meta`와 함께 복사합니다. 시스템(`Common.FlowField`)과 에디터(`Common.FlowField.Editor`) 어셈블리가 들어 있습니다.
- 패키지: Burst(1.8.13), Collections(1.4.0), Mathematics(1.2.6), Physics 모듈. 괄호는 이 프로젝트가 쓰는 버전입니다.
- `Samples/`(샘플 씬·스크립트)와 `Dev/`(테스트와 측정)는 옮기지 않아도 됩니다. 샘플을 옮기면 URP, UGUI와 레이어 8번 `FlowFieldGround`, 9번 `FlowFieldObstacle`, 10번 `FlowFieldAgent`가 필요합니다. 씬이 레이어를 번호로 저장하므로 번호도 같아야 합니다.
- 시스템은 폴더 위치에 기대지 않습니다. Bake Asset은 씬 옆에 만들어집니다.

## 구조

<img src="Docs/Images/flowfield-uml.png" alt="FlowField 요청부터 조회까지의 핵심 흐름" width="40%">

<img src="Docs/Images/flowfield-structure.png" alt="FlowField 주요 타입의 구조" width="100%">

<sub>PlantUML 원본: [Docs/flowfield-uml.puml](Docs/flowfield-uml.puml)(흐름), [Docs/flowfield-structure.puml](Docs/flowfield-structure.puml)(구조). 빌드와 게시 순서는 [Docs/flowfield-pipeline.puml](Docs/flowfield-pipeline.puml)에 있습니다.</sub>

- **Manager**(`FlowFieldManager`)는 직렬화 설정과 Unity 콜백을 맡고, 설정 스냅샷과 공개 API 호출을 Session에 넘깁니다.
- **Session**(`FlowFieldSession`)은 두 공간 모드가 같이 쓰는 파이프라인입니다. 수명, 이벤트, 빌드 루프, 등록부, 실패 규칙이 한 벌입니다.
- **Builder**(`FlowFieldSurfaceBuilder`, `FlowFieldVolumeBuilder`)는 공간마다 다른 계산을 빌드 객체(`IFlowFieldBuild`)로 Session에 넘깁니다. Builder는 Session을 모르고 `IFlowFieldBuildHost`로 등록부만 읽습니다.
- **Scheduler**(`FlowFieldBuildScheduler`)는 모든 Session을 프레임당 예산 하나로 돌아가며 진행합니다.
- **Sampler**(`FlowFieldSampler`)는 공간별 cell view를 골라 게시 값을 읽고 공통 안전 규칙을 적용합니다.
- **Execution Boundary**(`FlowFieldExecutionBoundary`)는 이벤트를 가장 바깥 작업이 끝난 뒤 전달하므로, 핸들러 안에서 어떤 명령을 불러도 진행 중인 빌드가 깨지지 않습니다.

```
_FlowField/
  Script/
    Runtime/
      Api/           공개 계약: IFlowFieldProvider, IFlowFieldController, 요청·샘플 타입
      Components/    FlowFieldManager(partial 5개), 장애물·Goal·Modifier 컴포넌트
      Pipeline/      Session, Scheduler, Sampler와 안전 규칙, 등록부, 게시 필드
      Strategies/    Surface/, Volume/: Builder, Burst Job, Bake 데이터
      World/         World 영역과 World Goal
      Shared/        격자, 배열 재사용, 공용 계산
    Editor/          Inspector, Bake, Scene View 표시        Common.FlowField.Editor
  Samples/           샘플 씬, 에이전트, UI                    Common.FlowField.Samples
  Dev/Tests/         회귀 테스트와 규모 측정                  Common.FlowField.Tests
  Docs/              Usage, TechnicalNotes, PlantUML, 이미지
```

처음 읽는다면 다음 순서를 권합니다.

1. `FlowFieldManager.Api.cs`: 공개 API가 Session으로 넘어가는 곳
2. `FlowFieldSession.Pipeline.cs`: 빌드 시작, 단계, 게시
3. `FlowFieldSurfaceBuilder.Build.cs`: Surface2D 빌드 단계 (Job은 `Jobs/FlowFieldSurfaceJobs.cs`)
4. `FlowFieldSampleSafetyRule.cs`: `TrySample`의 안전 규칙
5. `FlowFieldBuildScheduler.cs`: 프레임 예산

코드 메시지(예외, 로그, Inspector 문구, XML·코드 주석, 샘플 화면 문구)는 모두 영어이고, README, Usage, TechnicalNotes 본문은 한국어입니다.

## 측정 재현

`Tools > FlowField > Benchmark > Measure Scale`을 실행합니다(약 3분).

- Editor를 열지 않고 돌리려면 `FLOWFIELD_BENCHMARK=1 Tools/run-flowfield-tests.sh --category Benchmark`를 씁니다. 결과는 스냅샷 폴더의 `ToyProject/Library/FlowFieldBenchmarks/scale.json`에 남습니다.
- 빈 씬으로 Play Mode에 들어가 네 규모의 씬을 만들어 재고 나옵니다.
- 열린 씬을 닫으므로, 저장하지 않은 변경은 먼저 저장합니다.
- 결과는 `Library/FlowFieldBenchmarks/scale.json`(규모마다 상황별 중앙값, 가장 긴 프레임의 GC 횟수와 할당량, 조회 비용, 메모리)과 Console에 남습니다.
