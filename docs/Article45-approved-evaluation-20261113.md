# 제45조 후보v3 실제 승인·동일 Q01–Q15 전후 평가 — 2026-11-13

**제45조14개 Rule을 실제 승인했다. Approved14/Pending0**이며, 승인 TTL·스키마·전체42이력(가져오기14/검토시작14/승인14)과 정확한 v3 입력을 독립 보존했다. 실제120관측 모델 비교도 완료했다. **승인 저장·출처 연결은 통과했지만 연차 답변 선택이 미연결이어서 답변 품질 개선은 확인되지 않았다.**

## 승인 범위와 보존

- 승인 작업공간: Data/approved/article45-v3-20261113/
- 보존·평가: Data/verification/article45-approval/20261113/
- after-export/approved.ttl, ontology.ttl, state.json, manifest.json에 정식 승인 사실·스키마·상태를 보존했다.
- before-export/, before-workflow/, before-rdf/Workflow/는 승인 전 Pending 대조군이다.
- approved-workflow-preserved/에 모든 승인 세대/이력을, reviewed-inputs/에 여섯 원본 바이트를 보존했다. approval-artifact-manifest.json은131개 보존 파일의 해시다.
- authorization.json은 사용자의 현재 명시 지시,14개 RuleId·후보개정3/계약v2·여섯 파일 해시·묶음 다이제스트를 기록한다. 수행자는 user-authorized:article45-v3-current-chat이며 사내 별도 검토자를 가장하지 않는다.

게시 사실1003트리플, 기간6개, 효과범위관계16개, 서로 다른 승인 Rule14개와 원문출처19행을 확인했다. 원래 후보 JSON/TTL의 Pending은 해시를 보존한 **승인 전 입력 표기**다. 현재 승인 상태는 별도 실제 workflow와 after-export/approved.ttl에 있다. 입력을 Approved로 고쳐 승인 계약을 무효화하지 않았다.

## 미승인·구버전·근거 연결 검증

- Pending 대조군은 답변용 조회0행이다. 1~13개 승인 중에는 참조 닫힘 미충족으로 게시0행, 마지막 승인 후19행/14Rule이 게시됐다.
- 19행 각각의 현재 승인 세대·Rule·요약·원본 파일/조항/페이지 연결을 InspectApprovedRuleAsync로 검사했다. 원문은 제45조/물리21쪽에 연결된다.
- 승인 전 세대의 근거 탐색은 StaleEvidence로 거부했다.
- 별도 복사본에서 연결 Rule 하나를 무효화하면 게시0이었다. 다른 복사본에 가상 차기 등록 스냅샷을 주면14개 모두 NeedsRevision/게시0이었다. **실제 PDF 개정이나 실제 승인 철회가 아닌 분리 검사**다.
- 실제 승인본은14개 Approved·동일 세대/42이력을 유지했다. 원래 v3 후보와14개 확인 의견, 제50조의 기존 Approved9/27이력/93보존파일도 그대로다.

## 동일 조건의 실제 비교

제45조 데이터셋 하나에서 동일 PDF·등록 스냅샷709청크·검색 인덱스 세대/내용 지문·질문/정답 JSON·모델 저장소/리비전/설정으로 **전60+후60=120관측**을 새 실행했다. 승인 전 상태 복사본을 대조군으로 사용했고, 모델 실행 시각은 실제 승인 이후다. PDF 재추출/청킹이나 운영 질의·검색·채점·인용 코드 수정은 없다.

**다른 승인 공간의 제50조를 합쳐 비교한 것이 아니다.** Q06–Q10이 제45조 질문이고 Q01–Q05/제50조와 Q11–Q15/제58조는 이번 데이터셋 범위 밖 문항이다. 제50조 승인이 없어진 것이 아니며 별도 승인 공간에 그대로 있다. 제45조의 육아휴직 출근 간주 Rule은 제58조의 육아휴직 자격·기간 Rule을 대신하지 않는다.

| 지표 | 승인 전 → 후 |
|---|---:|
| PDF 인용 답변 동일 | 60/60건 |
| 통합 인용 답변 동일 | 60/60건 |
| RDF 인용 답변 채택 | 0 → 0건 |
| 직접 승인 RDF 조회 | 0 → 19출처/14Rule |
| 채택 인용 무결성 | 77/77 → 77/77 |
| 인용·출처 탐색 실패 | 0 → 0건 |
| 실행/카드 오류 | 0 → 0건 |
| 기존 필수 문구 전체 일치 | 네 구성 모두1/9 → 1/9 |

문구 일치는 기존 문자 기반 기술 지표이고 사람이 새로 전체 의미 정확도를 채점한 결과가 아니다. RDF의 기존 지표는0/9→0/9이며 **정답을 제시하지 않은 상태**를 추론 정확도0으로 해석하지 않는다. **Q01–Q05의 기존 채점 제외·Q14 PendingHumanReview를 유지**했다. Rule 승인으로 질문 정답을 자동 확정하지 않았다. 계산값·일반 대화·시스템 정보 응답의 실제 혼입은 전후 각각0건이며 기존 제외 계약도 유지한다.

## 응답시간

단위는초이며 PDF/RDF/통합 세 카드의 질의 시작부터 최종 검증까지의 전체 평균이다.

| 구성 | 승인 전 | 승인 후 |
|---|---:|---:|
| Qwen3-Cpu-SQLite | 12.70 | 27.18 |
| Qwen3-Cpu-Lucene | 12.14 | 22.61 |
| Phi4Mini-Cpu-SQLite | 27.91 | 41.74 |
| Qwen3-GpuPreferred-SQLite | 5.83 | 10.10 |

승인 후에는 문항마다 RdfIntent가 추가되어 실제 모델 호출이60→120회로 늘었다(이번 전체180회). RdfAnswer 호출은 전후0회다. 승인 조회·출처 검증은 수행됐으나 연차 선택이 끝나지 않아 시간 비용만 추가된 상태다. 승인 상태 변경에 따른 경로 차이가 확인됐지만, 시점/캐시/기기 상태가 다른 직렬 단회 결과이며 초기 회귀/빌드 일부도 대조군 실행과 겹쳤다. 개별 비용을 독립 프로파일링하거나 인과적 속도 효과를 검증한 실험은 아니다.

CUDA 구성은 승인 전15회·후30회 모델 호출 모두 실제 Cuda 장치 기록이며 CPU 대체0회였다. 모든 연산이 GPU에서 실행됐다는 새 커널 프로파일 증명은 아니다.

## 확인된 미연결 원인과 한계

운영 ApprovedRuleSelection은 경조휴가의 LeaveDaysRule/개시 관계를 선택한다. **AnnualLeaveRule을 질문에 맞춰 선택하는 분기는 아직 없다.** 승인 후 제45조20관측(Q06–Q10×4)에서 `ValidatedRows:19;ScopedRows:19;UniqueRules:14;NoApplicableApprovedRule`가 기록됐다. 승인 사실은 읽고 검증했지만 모델의 RDF 답변 문맥으로 전달되지 않았다. 승인 여부·자료 존재와 답변 선택 실패를 혼동하면 안 된다.

이번 요청에서는 승인 전후 효과를 섞지 않도록 운영 선택기·계산기·정답 기준을 고치지 않았다. 따라서 **연차 RDF 답변 개선, 조건·예외의 실제 적용/계산, RDFS/OWL 추론 효과, 공식 법률·인사 판단을 검증했다고 주장하지 않는다.** Q01–Q15는 제45조5문항만 포함해14개 Rule의 모든 개인별 조건 사례를 덮지도 않는다. 실제 UI의 근거 클릭은 이번에 재검증하지 않았으며19행의 원문 연결을 API로 검사했다.

다음 구현 대상은 승인된 연차 Rule의 질문별 선택·관련 조건 보존과 계산/추론 연결 검증이다. 이것은 이번 승인 완료와 구분되는 별도 작업이다.

## 실제 빌드·테스트

- 실제14개 승인 실행 검증1개 통과: article45-authorized-approval-20261113.trx. **승인 동작은 반복하지 않는다.**
- 실제120관측 비교 실행 검증1개 통과,41분56초: article45-before-after-models-20261113.trx. 관측120건을120개의 테스트로 중복 합산하지 않는다.
- 일반/합성 회귀312개 통과/실패0/건너뜀0: article45-approved-regression-20261113.trx. 실제 승인과 모델 비교는 별도다.
- 비교도구 경계 Python6개 통과(동일입력/모델·승인세대·후보버전·데이터셋 격리).
- 전체GPU Debug, CPU Release, GPU별도출력Release 빌드 각각 경고0/오류0. 네 프로젝트와 참조, 운영 source/모델/청킹·인용·채점 코드는 동일 해시다.

## 실행과 재분석

```powershell
./tools/Start-ApprovedArticle45.ps1 -CheckOnly
./tools/Start-ApprovedArticle45.ps1
# GPU 우선(기존 CUDA/cuDNN 실행 셸 경로 필요)
./tools/Start-ApprovedArticle45.ps1 -Gpu
python tools/compare_annual_approval_runs.py --root Data/verification/article45-approval/20261113
```

Models는 ROOT/Models를 가리키는 로컬junction으로 모델을 다시 다운로드/복제하지 않았다. approved.json의 EvaluationCompleted는true, AnswerQualityVerified와 RuntimeAnnualSelectionImplemented는false다. 기존 앱/대화 이력은 강제 변경하지 않았다.

원본 모델 결과: evaluation-before/results.json, evaluation-after/results.json. 문항별 전후 인용은 comparison-cases.csv, 지표는 comparison.json/comparison-summary.csv, 출처/범위/비문서 격리는 각 audit.json에 있다. 원문/질문/실제 인용은 로컬Data에만 보관했고 외부API·업로드·Git stage/commit/push는 하지 않았다. sources/도 그대로다. final-verification.json과 해시 목록에 보존 확인을 기록했다.
