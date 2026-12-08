# GPU 실행 문제 진단·실행 스크립트 보완

2026-11-18 KST. ROOT: `E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab`.

저장 설정은 Qwen3/GpuPreferred/SQLite였다. GPU 자체는 NVIDIA 드라이버와 nvidia-smi에서 확인됐고, 실제 CUDA 추론도 성공했다. 확인 시점에 실행 중인 TxSemanticLab 프로세스는 없어 사용자가 직전에 연 EXE 경로는 직접 확인하지 못했다. 대신 기존 실행 스크립트와 동일 패키지 구성의 두 배포를 비교해 같은 CPU 대체 증상을 재현했다.

## 확인된 원인

기존 `Start-ApprovedEmploymentRules.ps1`은 `-Gpu`를 붙이지 않으면 CPU 전용 배포 `bin/Release/net10.0-windows`를 실행했다. 이 배포에서 GPU 우선을 선택하면 CUDA 런타임이 추가되는 것이 아니라 GPU 초기화 실패 후 CPU 대체가 발생한다. 제가 앞서 기본 실행 명령만 안내한 점도 이 혼동을 만들었다.

합성 입력 “Reply with exactly OK and nothing else.”만 사용한 실제 Qwen 진단 결과:

| 배포 | 실제 장치 | CPU 대체 | CUDA 행렬 연산 이벤트 |
|---|---|---|---:|
| CPU 전용 | CPUExecutionProvider | 발생 | 0 |
| CUDA | CUDAExecutionProvider | 없음 | 394 |

CPU 배포의 원시 오류는 `Cuda interface not available: ... onnxruntime-genai-cuda.dll ... missing (Error 126)`이었다. 정책상 CPU 대체 사유는 `GpuAttemptFailed:InitializationFailed`로 기록됐다. CUDA 배포는 실제 생성에 성공했고 프로파일에서 CUDA MatMul 계열 연산394개가 확인됐다. 단순 GPU 메모리 복사 이벤트만으로 성공 처리하지 않았다. 이번 진단으로 GPU 하드웨어/CUDA 설치 문제를 재현하지는 못했다.

## 수정과 실행

실행 스크립트가 저장된 장치 정책을 존중하도록 보완했다.

- 저장 정책이 GpuPreferred이면 기본 실행도 CUDA 배포를 선택한다.
- Cpu이면 기존 CPU 배포를 선택한다.
- `-Gpu`는 CUDA 배포를 명시적으로 선택하는 기존 옵션으로 유지한다. 앱의 저장 정책을 강제로 바꾸지는 않는다.
- `-CheckOnly`에 Build·ConfiguredDevice를 표시한다. 현재 설정에서 옵션 없는 실행과 -Gpu 모두 CUDA/GpuPreferred 경로를 선택함을 확인했다.

```powershell
./tools/Start-ApprovedEmploymentRules.ps1 -CheckOnly
./tools/Start-ApprovedEmploymentRules.ps1
# CUDA 배포를 명시하려면
./tools/Start-ApprovedEmploymentRules.ps1 -Gpu
```

기존 CPU EXE를 직접 열면 같은 문제가 생길 수 있다. 프로그램을 다시 실행한 뒤 새 질문의 실제 사용 장치가 GPU(CUDA)인지 확인한다. 과거 질문의 장치 표시는 당시 실행 기록이므로 바뀌지 않는다. CUDA 배포를 열어도 앱 설정이 Cpu라면 실제 추론은 CPU이며, 배포 선택과 장치 정책을 구분한다.

## 실제 검증과 보존

- CPU 배포 진단 테스트1개 통과(7초): GPU 실패와 CPU 대체를 실제 재현.
- CUDA 배포 진단 테스트1개 통과(8초): 실제 CUDA 생성·행렬 연산과 CPU 대체 없음 확인.
- 두 테스트 프로젝트 빌드 경고0/오류0, PowerShell 파서와 현재 설정의 CheckOnly 검사 통과.
- 사내 PDF·질문·RDF를 진단 입력에 사용하지 않았다. 모델 가중치·결과·프로파일은 로컬에서만 사용했다.
- 승인 Rule·정답·미확정 조건·자동 적용 차단·운영 추론 코드는 변경하지 않았다. 새 코드는 로컬 GPU 진단 테스트와 실행 스크립트뿐이다.
- 앱 전체 Q01–Q15 평가나 실제 GUI 클릭을 다시 실행한 결과가 아니다. Q14 통합 답변의 새 전체 모델 실행/지연시간은 여전히 별도 검증 대상이다.

산출물: `Data/verification/gpu-diagnosis/20261118/`. CPU/CUDA 각 `result.json`에 원시 GPU 오류·실제 provider·fallback·프로파일 계수를, `profiles-*`에 실제 연산 프로파일을 저장했다. `tests/TxSemanticLab.Test.Win/AI/LocalGpuDiagnosticTests.cs`는 LocalLlm/LocalGpuDiagnostic 범주로 명시적 로컬 환경 변수에 한해 실행한다. 기존 stage07 진단 결과를 덮어쓰지 않고 새 폴더에 기록했다.
