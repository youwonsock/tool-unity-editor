# OptimizeTool

런타임에 매 프레임 치르던 비용을 Unity Editor에서 미리 계산해 에셋으로 굽는 도구 두 가지입니다. 두 시스템은 서로 참조하지 않으며, 필요한 쪽만 다른 프로젝트로 옮길 수 있습니다.

- **Mesh 최적화:** 정적 Mesh를 Material별로 합치고, 고정된 시점에서 보이지 않는 면(Backface)과 가려진 오브젝트(Occlusion)를 미리 지운 Mesh 에셋으로 저장합니다.
- **Physics Recorder:** 물리 시뮬레이션을 물리 스텝마다 녹화해, 정해 둔 오차 안에서 재생되는 AnimationClip과 물리 없이 재생되는 Prefab으로 저장합니다.

| 항목 | 내용 |
| --- | --- |
| 개발 | 유원석 (You Won Sock) · [GitHub](https://github.com/youwonsock) · qazwsx233434@gmail.com |
| 환경 | Unity 2023.2.20f1, C#, URP 16.0.6 (샘플과 측정만 URP 사용) |
| 예제 | `Samples/Scenes/OptimizeToolSample.unity` (`1~4` Mesh 모드, `5` 물리 녹화) |
| 테스트 | EditMode 73개, 약 17초 (`Dev/Tests`, Play Mode의 녹화·Mesh 명령·샘플 씬 포함) |
| 문서 | 구현 세부와 동작 규칙은 [TechnicalNotes.md](Docs/TechnicalNotes.md) |
| 라이선스 | [MIT](../../../LICENSE) |

<p align="center">
  <img src="Docs/Images/feature-showcase-real-occlusion.png" alt="Occlusion 모드: 앞줄 3개가 가린 뒷줄 6개를 결합에서 빼서 삼각형 66.7% 감소" width="46%">
  <img src="Docs/Images/feature-physics-recorded-original-comparison.png" alt="녹화 당시 원본과 저장된 Prefab을 같은 시각에 재생해 161개 관찰 전부에서 최대 0.0048 m / 0.48° 차이를 확인" width="46%">
</p>

## 결과 요약

| | 결과 | 조건 |
| --- | --- | --- |
| Mesh 결합 | Draw Call **7,205 → 7**, CPU 프레임 **4.65 → 1.04 ms (−77%)** | 큐브 3,600개, Editor Play Mode |
| 물리 → 재생 | 바디 100개 **0.175 → 0.002 ms/프레임 (72~83배)**, 1,000개 **0.588 → 0.047 ms (12배)** | 4초 녹화, 60 fps 기준 |
| 녹화 정확도 | 모든 녹화 스텝에서 오차 ≤ 설정값(기본 5 mm / 0.5°) | 실제 Unity 재생으로 테스트 |
| 베이크 시간 | 큐브 3,600개 결합 0.12초, 저장과 씬 반영까지 0.3~0.5초 | Edit Mode |

수치는 Apple M4 Pro에서 2026-11-30에 쟀습니다. 조건과 전체 표는 아래 [성능](#성능)에 있습니다.

## 문제와 접근

### Mesh 최적화

**문제:** 카메라가 고정된 씬(모바일 캐주얼, 탑다운 시점 등)에 작은 정적 오브젝트가 수천 개 있으면, Renderer마다 컬링과 Draw Call 비용이 들고 카메라 반대편 면도 그립니다.

**접근:** `MeshCombiner`가 다음 순서로 Mesh 에셋을 만듭니다.

1. **입력 검증:** Layer·그림자·Probe 등 Renderer 설정이 같은 입력만 합칩니다. 결합하면 보존할 수 없는 데이터(PropertyBlock, 할당된 Lightmap, LODGroup)는 저장 전에 거부합니다.
2. **Occlusion:** 카메라에서 오브젝트의 표본 점(정점과 삼각형 중심)으로 Raycast해, 보이는 비율이 임계값보다 낮은 오브젝트를 뺍니다.
3. **Backface:** 삼각형의 World 법선과 시점 방향의 각도로 보이지 않는 면을 지웁니다. 원근 카메라는 삼각형마다 방향을 따로 재고, 음수 Scale은 법선을 역전치 행렬로 변환해 처리합니다.
4. **결합:** 같은 Material끼리 합칩니다. 일부 입력에만 있는 정점 채널(색, Tangent, UV)은 채워서 잃지 않고, 정점이 65,535개를 넘으면 32비트 인덱스를 씁니다.
5. **저장:** 기존 에셋은 GUID를 유지한 채 덮어써서 참조가 끊기지 않습니다. 중간에 실패하면 에셋과 씬을 모두 되돌리고, Edit Mode에서는 Undo 한 단계로 남습니다.

결합하지 않고 MeshFilter마다 Mesh를 제자리에서 바꾸는 `BackfaceCullMeshBaker`도 있습니다.

**한계:** 컬링은 베이크한 시점에 묶이므로 움직이는 카메라용 Mesh를 대신하지 못합니다. Occlusion은 Collider로 근사하며 픽셀 단위 판정이 아닙니다.

### Physics Recorder

**문제:** 무너지는 더미나 낙하처럼 연출용 물리를 매번 시뮬레이션하면 CPU를 쓰고, 실행할 때마다 결과가 조금씩 달라집니다.

**접근:** `PhysicsRecorder`가 Play Mode에서 녹화하고 Editor가 저장합니다.

1. **녹화:** 물리 스텝 직후(`WaitForFixedUpdate`)에 계층의 로컬 자세를 기록합니다. 첫 물리 스텝이 시각 0이고, 녹화 중 생긴 Rigidbody나 켜고 끈 오브젝트도 클립에 남습니다.
2. **키 축약:** 처음과 끝만 키로 둔 뒤, 허용치를 가장 많이 넘는 스텝에서 구간을 나누기를 반복합니다. 오차를 Unity가 실제로 재생하는 보간(성분별 선형 + 정규화)으로 재므로, 저장된 클립은 모든 녹화 스텝에서 허용치 안에 있습니다.
3. **재생 Prefab:** 복제본에서 Rigidbody·Collider·Joint·게임 스크립트를 `RequireComponent` 의존 순서대로 지워, 물리 없이 재생되는 Legacy Prefab을 만듭니다. Animator용 Generic 클립만 저장할 수도 있습니다.
4. **원본 대조:** `_saveReference`를 켜면 축약 전 관찰값(Reference)을 함께 저장해, 클립 정확도를 나중에 다시 확인할 수 있습니다. 샘플의 비교 화면이 이 데이터를 씁니다.

**한계:** 허용치는 Transform마다 로컬 값으로 보장하므로, 래그돌처럼 중첩된 계층에서는 월드 위치 오차가 부모를 따라 쌓일 수 있습니다. CPU를 메모리로 바꾸는 방식이라 바디가 많고 길게 녹화할수록 클립이 커집니다(아래 표).

## 설계 결정

| 결정 | 이유 |
| --- | --- |
| Runtime 어셈블리에는 설정과 녹화만, 계산과 저장은 Editor 어셈블리 | Player 빌드에 `UnityEditor` 코드가 들어가지 않고, 두 시스템을 따로 옮길 수 있습니다 |
| 녹화의 저장을 인터페이스(`IPhysicsRecordingExporter`)로 분리 | Runtime 코드가 Editor를 참조하지 않고도 저장을 요청하고, Editor 어셈블리가 `[InitializeOnLoad]`로 구현을 등록합니다 |
| 모든 저장을 트랜잭션으로 처리 | 실패해도 반쯤 쓴 에셋이 남지 않고, GUID를 유지해 씬과 Prefab의 참조가 이어집니다 |
| 오차를 실제 재생 보간으로 재는 키 축약 | 근사 공식이 아니라 재생 결과를 기준으로 하므로 허용치를 숫자로 보장하고 `Metrics`로 보고합니다 |
| Static Batching 대신 Mesh 에셋 | Static Batching은 원본 삼각형을 모두 유지하고 결과가 에셋으로 남지 않습니다. 이 도구는 고정 시점에서 보이지 않는 면을 지운 결과를 에셋으로 남겨 Prefab과 버전 관리에서 그대로 씁니다 |
| `GameObjectRecorder` 대신 전용 녹화기 | 물리 스텝에 맞춘 시각, 보장된 키 축약 오차, 물리를 뺀 재생 Prefab, 원본 대조 데이터를 한 번의 저장으로 함께 만듭니다 |

## 성능

표는 모두 Apple M4 Pro, Unity 2023.2.20f1, Metal에서 2026-11-30에 지금 코드로 잰 값입니다. 2026-10-24의 Player 측정은 따로 적고 출처를 밝혔습니다.

### Mesh 최적화: Renderer 수에 따른 변화

`Dev/Benchmark/Scenes/OptimizeToolScaleBenchmark.unity`, 같은 Material의 정적 큐브, 직교 카메라, 1920×1080 Game View, Editor Play Mode입니다. 모드마다 8라운드 × 240프레임의 중앙값이고, 변화율은 라운드를 짝지은 중앙값(95% 부트스트랩 구간)입니다.

| 큐브 | 모드 | Draw Call | 삼각형 | CPU 프레임 (ms) | Render 스레드 (ms) |
| ---: | --- | ---: | ---: | ---: | ---: |
| 225 | Original → Combined | 455 → 7 | 2,700 → 2,700 | 1.09 → 0.99 (−8%) | 0.59 → 0.39 |
| 900 | Original → Combined | 1,805 → 7 | 10,800 → 10,800 | 1.71 → 0.95 (−44%) | 1.16 → 0.38 |
| 3,600 | Original → Combined | 7,205 → 7 | 43,200 → 43,200 | 4.65 → 1.04 (−77%, [−79, −74]) | 3.46 → 0.40 |
| 3,600 | Backface | 7 | 7,200 | 0.98 (−80%) | 0.38 |
| 3,600 | Occlusion | 7 | 14,400 | 0.98 (−79%) | 0.37 |

- 결합의 이득은 Renderer 수에 비례합니다. 225개에서는 CPU 프레임이 8%만 줄어, 작은 씬에서는 효과가 작습니다.
- 남은 Draw Call 7개는 큐브와 관계없는 공통 패스입니다.
- 이 저밀도 큐브 씬은 GPU 부담이 작고, Editor의 GPU 시간은 Editor 창 렌더링이 섞여 흔들리므로 표에서 뺐습니다.
- 같은 3,600개 씬을 2026-10-24에 macOS Development Player(1920×1080, MSAA 4×)로 잰 결과는 Draw Call 7,205 → 7, CPU 프레임(GPU 완료 대기 포함) 7.10 → 3.36 ms, GPU 3.39 → 2.51 ms였습니다. 그때 측정한 결과 Mesh는 지금 코드가 다시 만든 Mesh와 바이트 단위로 같습니다(2026-11-30 재생성으로 확인).
- 같은 날 고밀도 큐브 225개(삼각형 1,106만 개) Player 측정에서는 GPU가 5.84 ms에서 Combined 4.79, Backface 1.67, Occlusion 1.82 ms로 줄었습니다. 고밀도 Mesh는 크기 때문에 Git에서 제외되어, 이 결과는 지금 코드와의 동일성을 확인하지 못했습니다.

### Physics Recorder: 시뮬레이션과 재생 비용

단위 큐브를 100개씩 층으로 떨어뜨린 4초 녹화입니다. 물리는 새 더미를 `Physics.Simulate`로 한 스텝씩, 재생은 저장된 Prefab을 `Animation.Sample`로 60 fps 프레임마다 돌려 Stopwatch로 쟀습니다. 렌더링은 빠져 있고, 5회 반복의 중앙값을 240프레임으로 나눴습니다. 실행마다 배수가 10% 안팎으로 달라집니다(바디 100개에서 72~83배).

| 바디 | 물리 (ms/프레임) | 재생 (ms/프레임) | 배수 | 키 | 클립 메모리 (MiB) | 최대 오차 |
| ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 100 | 0.175 | 0.0021 | 83배 | 1,161 | 0.23 | 4.99 mm / 0.494° |
| 400 | 0.359 | 0.0129 | 28배 | 16,355 | 2.7 | 5.00 mm / 0.500° |
| 1,000 | 0.588 | 0.0470 | 12배 | 66,957 | 10.9 | 5.00 mm / 0.500° |

- 바디가 많을수록 충돌이 복잡해져 키가 늘고, 배수는 줄며 메모리는 커집니다. 재생이 언제나 싸지만, 긴 녹화에서는 메모리 예산을 함께 봐야 합니다.
- 물리 비용은 바디가 잠들면 줄어드므로 4초 전체의 평균입니다.

### 베이크 시간

큐브 3,600개를 Edit Mode에서 처리한 시간입니다(4회 중 범위).

| 작업 | 시간 |
| --- | ---: |
| 결합 (메모리 결과만) | 0.12~0.14초 |
| Backface 포함 | 0.16~0.26초 |
| Occlusion 포함 (Raycast) | 0.25~0.28초 |
| 결합 + 저장 + 씬 반영 (원본 3,600개 비활성화와 Undo 기록) | 0.32~0.52초 |

## 시작하기

1. 비교용 결과(결합·베이크한 Mesh와 녹화 take)는 저장소에 들어 있어 따로 만들 필요가 없습니다. 샘플 배치나 설정을 바꿨을 때만 `Tools > OptimizeTool > Build Showcase Assets`로 다시 만듭니다. 선택 오브젝트는 필요 없습니다.
2. `Samples/Scenes/OptimizeToolSample.unity`를 Play합니다. `1~4`로 Original / Combined / Backface / Occlusion을, `5`로 PHYSICS 모드를 봅니다.
3. PHYSICS 모드에서 **RECORD**(`C`)는 6개 Rigidbody의 낙하 3.2초를 녹화하고, **COMPARE**(`P`)는 원본과 저장된 Prefab을 같은 시간축으로 재생해 최대 차이를 보여 줍니다.
4. `F`는 베이크 시점으로 카메라를 되돌립니다. 우클릭 자유 카메라로 다른 각도에서도 볼 수 있습니다.

샘플의 9개 큐브(앞줄 3개가 뒷줄 6개를 가림)에서 얻은 수량은 다음과 같고, `SampleLayoutGivesTheDocumentedCounts` 테스트가 같은 값을 다시 계산해 확인합니다.

| 모드 | Renderer | 정점 | 삼각형 | 삼각형 감소 |
| --- | ---: | ---: | ---: | ---: |
| Original | 9 | 216 | 108 | 0% |
| Combined | 1 | 216 | 108 | 0% |
| Backface | 1 | 60 | 30 | 72.2% |
| Occlusion | 1 | 72 | 36 | 66.7% |

## 사용법

### Mesh 도구

Inspector 버튼이나 아래 API(`Common.OptimizeTool.MeshOptimization.Editor`의 확장 메서드)로 실행합니다. Edit Mode와 Editor Play Mode에서 모두 동작하고, 별도 초기화 없이 호출합니다.

| API | 동작 |
| --- | --- |
| `MeshCombiner.CombineAndSaveMeshes()` | 결합 결과를 Mesh 에셋으로 저장하고 씬 출력(결과 Renderer, 원본 Renderer 끄기)을 적용합니다 |
| `MeshCombiner.BuildMeshes()` | 저장하지 않고 메모리 결과만 만듭니다. 반환값은 호출자가 `Dispose()`합니다 |
| `MeshCombiner.RestoreSources()` | 씬 출력을 지우고 원본 Renderer를 되돌립니다. 저장한 에셋은 남깁니다 |
| `BackfaceCullMeshBaker.BakeBackfaces()` | MeshFilter마다 보이는 삼각형만 남긴 사본을 저장하고 그 자리에 바꿉니다. 다시 구우면 기록한 원본에서 시작합니다 |
| `BackfaceCullMeshBaker.RestoreOriginalMeshes()` | 원본 Mesh를 돌려줍니다 |
| `MeshBuildPipeline.Build(sources, worldToLocal, settings)` | 컴포넌트 없이 MeshFilter 목록으로 결합합니다. 샘플과 벤치마크 빌더가 이 방식을 씁니다 |
| `MeshProcessing.*` | 파이프라인의 개별 연산(Readable 복사, 삼각형 선택, Backface, 변환, 결합, Occlusion 판정)입니다 |

```csharp
// Editor code that references Common.OptimizeTool.MeshOptimization.Editor
using (MeshBuildResult result = combiner.BuildMeshes())
{
    foreach (MeshBuildPart part in result.Parts)
        Debug.Log($"{part.Mesh.name}: {part.Mesh.vertexCount} vertices, {part.Materials.Count} materials");
}
```

<p align="center">
  <img src="Docs/Images/feature-meshcombiner-settings.png" alt="MeshCombiner Inspector: 입력·출력, Occlusion·Backface 컬링, 결합 옵션과 Combine and Save Meshes·Restore Sources 버튼" width="55%">
</p>

입력 규칙, 출력 이름, 덮어쓰기와 Undo, Play Mode 보호는 TechnicalNotes의 [Mesh 결합](Docs/TechnicalNotes.md#mesh-결합)과 [Backface 제자리 베이크](Docs/TechnicalNotes.md#backface-제자리-베이크)에 있습니다.

### PhysicsRecorder

Play Mode 코드에서 호출합니다. 저장은 Editor가 맡으므로 Player에서 `StartRecording`을 부르면 "PhysicsRecorder saves takes only in the Unity Editor." 예외가 납니다.

| API | 동작 |
| --- | --- |
| `StartRecording(duration, clipName)` | 설정을 고정하고 녹화를 시작합니다. 다음에 끝나는 물리 스텝이 시각 0입니다 |
| `StopRecording()` | 마지막으로 끝난 물리 스텝까지 저장하고 결과를 돌려줍니다 |
| `CancelRecording()` | 저장하지 않고 버립니다 |
| `Result` | `Succeeded`, `Error`, `Clip`, `Prefab`, `Reference`, `Metrics`(프레임·키 수, 최대 위치·회전 오차) |
| `TryGetTakeStartTime(out fixedTime)` | 녹화 시각 0의 `Time.fixedTimeAsDouble`. 녹화 시계에 맞춰 무언가를 시작할 때 씁니다 |

```csharp
recorder.StartRecording(3f);              // saved when the duration is reached
yield return new WaitWhile(() => recorder.IsRecording);
if (!recorder.Result.Succeeded) { Debug.LogException(recorder.Result.Error); yield break; }
PhysicsRecordingMetrics m = recorder.Result.Metrics;
Debug.Log($"{m.KeyCount} keys, max error {m.MaxPositionError * 1000f:F1} mm / {m.MaxRotationError:F2} deg");
```

표본 간격, 녹화 중 생긴 오브젝트, 활성 상태, 정지 track 생략, 클립 형식, 실패와 중단 규칙은 TechnicalNotes의 [PhysicsRecorder](Docs/TechnicalNotes.md#physicsrecorder)에 있습니다.

## 테스트

`Window > General > Test Runner`의 EditMode에서 `Common.OptimizeTool.Tests`를 실행합니다(73개, 약 17초). 명령줄에서는 저장소 루트의 `Tools/run-optimizetool-tests.sh`가 같은 테스트를 batchmode로 돌립니다([실행과 테스트](../../../README.md#실행과-테스트)).

| 범주 | 확인하는 것 |
| --- | --- |
| Shared | 경로 규칙, GUID를 유지한 교체, 다른 형식의 에셋이 차지한 경로 거부, 실패 시 파일과 `.meta` 복원, 만든 빈 폴더만 정리 |
| Mesh | 직교·원근·음수 Scale·관찰 방향의 Backface, 채널 채우기와 32비트 인덱스, Occlusion(뒤의 Collider, LayerMask), 결합·복원·Undo 한 단계·덮어쓰기·실패 롤백, Baker의 원본 재베이크와 Undo 뒤 재베이크, 라이트맵 타일 배치, 재빌드 때 입력에서 빠진 소스의 복원, Play Mode의 결합·복원과 Edit Mode 결과 보호, README 표의 수량(계산과 저장된 샘플 Mesh 둘 다) |
| Physics | 축약한 클립과 실제로 저장한 `.anim`을 Unity로 재생해 모든 track·녹화 스텝이 허용치 안인지, 활성 계단 커브, 종료 시각 보간, 의존 순서대로의 물리 제거, Play Mode 실제 녹화와 실패 경로, 비활성화·취소로 끝난 take, 덮어쓰기의 GUID 유지, Generic 형식, 녹화 중 생긴 바디 |
| Samples | 샘플 씬이 Play Mode에서 오류 없이 시작해 다섯 모드를 보여 주는지, 패널 버튼이 클릭 뒤 선택되어 Space·Enter로 다시 눌리지 않는지 |

물리 대 재생 측정(`PhysicsPlaybackBenchmark`)은 `Tools > OptimizeTool > Benchmark > Measure Physics vs Playback`으로 시작하고, 결과를 `Library/OptimizeToolBenchmarks/physics-playback.json`과 Console에 남깁니다. 어셈블리 전체를 실행하면 이 측정은 건너뜀(Ignored)으로 표시됩니다.

## 측정 재현

- **Mesh, Editor:** `Tools > OptimizeTool > Benchmark > Build Scale Benchmark Scene`으로 씬을 만들고 Play한 뒤 `Capture Editor Play Mode`를 실행합니다. Console에 나온 폴더를 `_OptimizeTool` 폴더에서 `python3 Docs/Performance/analyze_benchmark.py --output <폴더>/summary.json <폴더>`로 요약합니다(Windows에서는 `python3` 대신 `python`이나 `py -3`). 요약 파일을 `Assets` 아래에 쓰면 Unity가 에셋으로 가져오므로 캡처 폴더에 둡니다. 규모는 Play 중 `Q/E`로 바꿉니다.
- **Mesh, Player:** `Build macOS Development Player`(macOS 타깃, Apple Silicon)로 빌드한 앱을 `Docs/Performance/run_player_benchmark.py`로 돌리고 `summarize_player_benchmark.py`로 요약합니다. 실행 스크립트는 macOS에서만 돌고, 요약 스크립트는 OS를 가리지 않습니다. 조건과 결과 형식은 TechnicalNotes의 [벤치마크](Docs/TechnicalNotes.md#벤치마크)에 있습니다.
- **GPU, Player:** `Build GPU Benchmark Scene`과 `Build macOS GPU Benchmark Player`로 만든 앱을 `Docs/Performance/run_gpu_benchmark_suite.py --app <앱> --output <폴더>`로 돌립니다. macOS Command Line Tools가 필요하며, 절차는 같은 절에 있습니다.
- **물리 대 재생:** `Tools > OptimizeTool > Benchmark > Measure Physics vs Playback`을 실행합니다(약 30초, Play Mode에 들어갔다 나옵니다).

## 다른 프로젝트로 옮기기

`Assets/_OptimizeTool/Script/` 아래만 `.meta`와 함께 복사합니다.

| 옮길 시스템 | 복사할 폴더 | 필요한 내장 모듈 |
| --- | --- | --- |
| Mesh 최적화 | `Script/Shared` + `Script/MeshOptimization` | Physics(Occlusion Raycast) |
| Physics Recorder | `Script/Shared` + `Script/PhysicsRecording` | Physics, Physics 2D, Cloth, Particle System, Animation |

- 세 경우(각각, 둘 다) 모두 Unity 2023.2.20f1 빈 프로젝트에서 컴파일과 컴포넌트 추가를 확인했습니다.
- 공용 Editor 어셈블리 이름 `Common.OptimizeTool.Editor`가 옮길 프로젝트에 없어야 합니다.
- `Samples/`(UGUI, URP, 기존 Input Manager 필요)와 `Dev/`(벤치마크와 테스트)는 옮기지 않아도 됩니다.

## 구조

<img src="Docs/Images/optimizetool-structure.png" alt="OptimizeTool 두 시스템의 Runtime과 Editor 어셈블리, 공용 저장 규칙" width="80%">

<sub>PlantUML 원본: [Docs/optimizetool-structure.puml](Docs/optimizetool-structure.puml). 클래스별 역할과 호출 관계는 TechnicalNotes에 있습니다.</sub>

```
_OptimizeTool/
  Script/
    Shared/Editor/        Common.OptimizeTool.Editor                    에셋 저장 공용 규칙
    MeshOptimization/     Common.OptimizeTool.MeshOptimization          컴포넌트 설정과 씬 출력 상태
      Editor/             Common.OptimizeTool.MeshOptimization.Editor   결합·컬링·저장, Inspector
    PhysicsRecording/     Common.OptimizeTool.PhysicsRecording          녹화, 원본 관찰값, 재생 규칙
      Editor/             Common.OptimizeTool.PhysicsRecording.Editor   클립·Prefab 저장
  Samples/                샘플 스크립트, 씬, Prefab, 설정
  Dev/
    Tests/                Common.OptimizeTool.Tests                     EditMode 테스트와 물리 측정
    Benchmark/, Editor/   Common.OptimizeTool.Benchmark(.Editor)        Mesh 성능 측정, 규모 씬
  Docs/                   문서, 측정 Python 스크립트(Docs/Performance)
```

코드 메시지(예외, 로그, Inspector 문구, XML·코드 주석, 샘플 화면 문구)는 모두 영어이고, README와 TechnicalNotes 본문은 한국어입니다.
