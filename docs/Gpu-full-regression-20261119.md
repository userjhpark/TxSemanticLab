# Qwen·Phi GPU 30건과 CPU 비교 (2026-11-19)

같은 PDF와 Q01–Q15를 Qwen3와 Phi4Mini에서 각각 한 번 실행했다. 방금 완료한 CPU 평가를 기준으로 삼고, GPU 평가는 같은 순서로 Qwen 15건 다음 Phi 15건을 실행했다. 검색 엔진은 SQLite였다. PDF, 문서 스냅샷, 질문·정답 세트, 검색 인덱스와 코퍼스, 승인 그룹과 개별 승인 세대가 일치했다. 모델 출처·리비전·설정 해시도 호출별로 일치했다. CPU 전용 Release와 CUDA Release를 비교했고, 운영 C# 소스 94개는 직전 평가와 해시가 같았다.

| 모델 | 평균 CPU → GPU | 중앙값 CPU → GPU | p95 CPU → GPU | GPU가 빨랐던 문항 |
|---|---:|---:|---:|---:|
| Qwen3 | 20.85 → 9.92초 (52.4% 감소) | 20.96 → 9.33초 | 25.55 → 18.14초 | 15/15 |
| Phi4Mini | 39.01 → 35.82초 (8.2% 감소) | 39.57 → 35.63초 | 51.75 → 42.52초 | 12/15 |

Phi는 Q09(35.48 → 37.29초), Q13(28.76 → 35.66초), Q15(35.71 → 37.59초)에서 CPU가 빨랐다. Q14는 Qwen 23.36 → 11.11초, Phi 43.24 → 42.52초였다. 두 실행에서 모델별 30회 호출 중 29회는 모델을 재사용했다. 시간은 세 답변을 만드는 질의 전체 시간이다. 별도로 수행한 고정 검색어 검색과 출처 확인 시간은 포함하지 않았다. p95는 최근접 순위 방식이므로 15개 표본의 최댓값이다. 문항당 단회 실행으로 장치 외에 실행 시점과 시스템 상태의 차이가 포함된다. 평가 원본의 기존 TimingProtocol 문구 중 호출마다 모델을 로드한다는 설명은 실제 ModelReused 기록과 다르다.

GPU 평가는 Qwen 30/30회, Phi 30/30회가 `Cuda`와 `CUDAExecutionProvider`로 기록됐다. 앱의 CPU 대체는 두 모델 모두 0회였다. 별도 합성 입력으로 Qwen → Phi → Qwen 순서의 CUDA 프로파일을 수집했다. GPU에서 실행된 MatMulNBits 노드 이벤트는 각각 788, 483, 788개였다. 이 진단에는 CPU에 배정된 GroupQueryAttention 노드도 포함됐으며, 이는 앱이 CPU 추론으로 다시 시도하는 동작과 구분된다. 프로파일은 사내 문항의 시간 측정 뒤 별도 테스트에서 수집했다.

| 모델 | PDF 인용 CPU/GPU | RDF 인용 CPU/GPU | 통합 인용 CPU/GPU | 엄격 문구 점수 |
|---|---:|---:|---:|---:|
| Qwen3 | 양쪽 19/19 | 양쪽 35/35 | 양쪽 54/54 | 세 카드 각각 1/10 |
| Phi4Mini | 양쪽 20/20 | 양쪽 35/35 | 양쪽 55/55 | 세 카드 각각 1/10 |

30건의 PDF·RDF·통합 카드 전체가 CPU와 일치했다. 인용 구간과 순서, 사실 요약, 상태, 안내문, 조건부 결론, 출처 바인딩 및 SPARQL 기록도 같았다. 원문 인용문 검사도 각각 같은 수로 전부 통과했다. 집계에는 통합 카드에 다시 표시된 인용이 포함된다. 인용 오류·출처 확인 실패·실행 오류·충돌은 0건이었다.

공지와 PDF의 차이가 남은 Q01–Q05는 문구 정확도 집계에서 제외했다. Q14는 두 모델 모두 세 가지 연장 사유와 총 18개월이라는 일반 결론을 유지했고, 세부 추가 확인 8항목을 보존했다. 개인 적용 판단은 보류했다. 분할 사용과 사업 계속 불가 단서의 자동 적용 금지 Rule 채택은 0건이었다. RDF 근거가 현재 승인 세대에 연결됐으며 승인 자료 321개 파일의 해시가 보존됐다. 사내 자료는 로컬에서만 처리했다.

CUDA Release 테스트 빌드는 경고 0·오류 0이었다. 실제 30건 통합 테스트는 12분 9초, 합성 입력 CUDA 진단은 16초에 각각 통과했다. 재현은 CUDA Release에서 `TXSEMANTICLAB_PERFORMANCE_ROOT`와 새 `TXSEMANTICLAB_GPU_EVALUATION_OUTPUT`을 설정하고 `TestCategory=LocalGpuFullRegression`으로 실행한다. 합성 진단은 `TXSEMANTICLAB_MODEL_ROOT`, `TXSEMANTICLAB_CUDA_PROFILE_OUTPUT`, `TXSEMANTICLAB_REQUIRE_CUDA=1`을 사용한다.

- [문항별 CPU·GPU 비교](../Data/verification/gpu-full-regression/20261119/comparison.json)
- [GPU 실행 원본](../Data/verification/gpu-full-regression/20261119/evaluation/results.json)
- [CUDA 합성 진단](../Data/verification/gpu-full-regression/20261119/kernel-diagnostic/cuda-profiled-model-switch.json)
- [GPU 통합 테스트](../Data/verification/gpu-full-regression/20261119/gpu-full-regression-20261119.trx)
- [CUDA 합성 진단 테스트](../Data/verification/gpu-full-regression/20261119/gpu-full-regression-kernels-20261119.trx)
