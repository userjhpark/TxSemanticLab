# WinForms GPU 왕복 및 CPU 대체 검증 (2026-11-19)

실제 WinForms 창을 띄우고 모델 콤보박스와 TinyChat의 질문 제출 이벤트를 자동화했다. 화면 생성, 검색, 승인 RDF 조회, 추론, 카드 렌더링에는 운영과 동일한 경로를 사용했다. 로컬 PDF의 Q01을 Qwen에, Q09를 Phi에 제출했다. 이 시험은 두 문항을 반복하는 화면 검증이다.

| 전환 | 이전 GPU 메모리 → 종료 직후 최저 표본 | 제출부터 첫 답변 카드 표시까지 |
|---|---:|---:|
| 1차 Qwen → Phi | 6,463 → 728MiB | 17.24초 |
| 1차 Phi → Qwen | 7,808 → 538MiB | 12.45초 |
| 2차 Qwen → Phi | 4,736 → 538MiB | 19.31초 |
| 2차 Phi → Qwen | 7,752 → 417MiB | 15.51초 |
| Qwen → Phi, CUDA 초기화 실패 유도 | 6,154 → 417MiB | 47.74초 |
| Phi CPU 대체 → Qwen CUDA 복귀 | 시작 시 417MiB | 14.25초 |

정상 전환 네 번 모두 이전 추론 프로세스의 종료를 확인한 뒤 다른 PID를 시작했다. 메모리는 장치 전체를 100ms 간격으로 기록했다. 표는 질문 제출 직전 500ms의 중앙값과 이전 프로세스 종료 후 1초 내 최저 표본을 비교한다. 개별 프로세스 할당량과 순간 최저치는 이 자료로 판별할 수 없다.

CPU 대체 시험은 검증 프로세스의 환경에서 새 Phi 추론 프로세스에만 CUDA 장치가 보이지 않게 했다. PDF·RDF 생성의 CUDA 초기화가 실제로 실패했고 두 호출 모두 CPUExecutionProvider로 완료됐다. 화면에서 CPU 대체 표시와 문서 인용을 확인했다. 시험 환경값을 복원하고 다음 질문을 제출했을 때 Qwen 두 호출이 CUDA로 돌아왔다.

같은 창과 세션을 유지한 채 7건의 이력이 쌓였다. 매 응답 뒤 모든 이전 항목을 콤보박스와 좌측 질문 목록에서 다시 선택했다. 원래 질문과 세 답변 카드, 실제 모델·장치·시간 표시가 복원됐으며 복사 동작으로 전달되는 원문도 확인했다. 인용 근거를 로컬에서 열어 검증했고 승인 원본 321개 파일 해시가 일치했다. CPU·CUDA Release 빌드와 일반 회귀 445개가 통과했다.

- [전환별 측정](../Data/verification/winforms-gpu-roundtrip/20261119/summary.json)
- [GPU 장치 표본](../Data/verification/winforms-gpu-roundtrip/20261119/gpu.csv)
- [UI 실행 기록](../Data/verification/winforms-gpu-roundtrip/20261119/run/window-results.json)
- [CPU 대체 화면](../Data/verification/winforms-gpu-roundtrip/20261119/run/cpu-fallback.png)
- [GPU 복귀 화면](../Data/verification/winforms-gpu-roundtrip/20261119/run/gpu-restored.png)
