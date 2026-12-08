# 승인 Rule 선택·중복 정리·조건 보존 — 2026-11-13

새 ROOT의 운영 코드에 반영했고, 실제 Qwen/Phi 4구성×Q01–Q15 **새 60건 평가를 완료**했다. 직전 실제 승인 후 60건을 보존한 변경 전 대조군과 비교했다. 양쪽 모두 제50조 Approved9·동일 승인 세대이며 재승인이나 정답 수정은 없다.

## 결과

| 항목 | 변경 전 → 후 |
|---|---:|
| 승인 범위 밖 Q06–Q15의 무관한 제50조 RDF 답변 | 40 → 0건 |
| Q01–Q04의 질문 대상 일수 Rule 보존(4구성) | 1/16 → 16/16 |
| Q01–Q05의 선택된 승인 요약 묶음 보존(4구성) | 0/20 → 20/20 |
| 같은 Rule을 다른 출처 행으로 반복 인용 | 9 → 0건 |
| 기존 PDF 인용 답변과 동일 | 60/60건 |
| 근거 문구 포함/채택 출처 탐색 검증 실패 | 0 → 0건 |
| 통합 채택 인용 무결성 | 155/155 → 129/129 |
| 실행/카드 검증 오류 | 0 → 0건 |

일수 Rule/요약 묶음 보존은 **선택된 승인 자료에 대한 진단**이며 정답 정확도로 합산하지 않았다. Q01·Q02는 부모 사망 Rule, Q03은 본인 결혼 Rule, Q04는 자녀 결혼 Rule을 보존했다. Q05는 관계 대상을 추정해 일수를 정하지 않고 사망 휴가 시작 선택·종료 후 조건·연속 원칙을 제시한다. 이 검사는 코드 사전 선택/승인 요약 보존을 점검한 것이며 독립적인 사람의 전체 의미 채점은 아니다. 휴일 산정 등 승인 범위 밖 조건까지 모두 검증했다는 뜻도 아니다.

PDF/통합의 기존 필수 문구 전체 일치는 네 구성 모두 **1/9 → 1/9**다. RDF 원래 지표는 0/9 → 0/9이며 이 9문항은 이번 제50조 승인 범위 밖이다. RDF 답변률 15/15 → 5/15는 무관한 10문항에서 올바르게 응답을 보류한 결과다. **Q01–Q05 PDF 전용 기준 재검토에 따른 채점 제외와 Q14 PendingHumanReview를 유지**했고 임의로 정답을 확정하지 않았다. 계산/일반 대화/시스템 정보의 실제 응답 혼입은 전후 각각0건이며 기존 채점 제외 계약도 유지한다.

## 응답시간

전체 시간은 PDF/RDF/통합 세 카드의 질의 시작부터 최종 검증까지다. 단위는 초다.

| 구성 | 전체 평균 전 → 후 | 제50조 5문항 평균 전 → 후 | 범위 밖 10문항 평균 전 → 후 |
|---|---:|---:|---:|
| Qwen3-Cpu-SQLite | 40.51 → 29.78 | 38.79 → 36.33 | 41.38 → 26.50 |
| Qwen3-Cpu-Lucene | 40.12 → 30.74 | 36.27 → 38.93 | 42.05 → 26.64 |
| Phi4Mini-Cpu-SQLite | 72.09 → 57.52 | 74.80 → 76.46 | 70.73 → 48.05 |
| Qwen3-GpuPreferred-SQLite | 15.09 → 12.10 | 15.50 → 16.36 | 14.88 → 9.97 |

전체 평균은 줄었지만 **제50조 질문은 Lucene/Phi/CUDA 구성에서 소폭 증가**했다. 관련 없는 RDF 답변 호출이 구성당10회 빠져 실제 모델 호출은 180→140회(이번 새 실행140회)가 됐다. 질문에 맞는 더 완전한 자료/출력과 조회·무결성 검증 비용은 남아 있다. 시점·캐시·기기 상태가 다른 직렬 단회 결과이며 초기 빌드/회귀/로컬 사전검사 일부가 새 평가와 겹쳤다. 원인을 독립 프로파일링하거나 인과적 속도 우위를 검증한 실험은 아니다.

CUDA 우선 구성의 새35회 모델 호출은 모두 실제 Cuda 장치 기록이며 CPU 대체는0회였다. 모든 연산이 GPU에 배치됐다는 새 커널 프로파일 증명은 아니다.

## 수정한 원인과 처리

이전에는 조항 번호가 없는 질문에서 문서 전체 SPARQL 결과를 정렬순으로 사용했고, 앞3개 문맥이 공통 신청1행과 본인 결혼2행으로 채워졌다. 같은 요약의 출처 행 중복과 질문별 Rule 선택 부재가 결합된 문제였다.

1. 모든 RDF 행을 기존 승인/출처 검증기에 먼저 통과시킨다. 문서 표제·고유 어휘·명시 조항에 따라 조항 하위 경로를 한정한다.
2. 동일 세대/Rule/요약은 문맥에서1번만 사용한다. 가장 구체적인 출처를 대표로 표시하며 전체 연결은 승인 TTL과 Rule 탐색에 보존한다.
3. 승인 계약의 사건·관계 대상과 AppliesTo/Linked 관계로 일수 Rule과 시작·연속 조건을 선택한다. 운영 코드에 Q번호·기대 일수·정답 표를 넣지 않았다. 관계/사건이 불명확하거나 지원 범위를 벗어나면 첫 Rule로 대체하지 않는다.
4. 모델의 유효한 원래 선택을 기존 검증기에 통과시킨 뒤 필요한 승인 요약을 코드로 보존한다. 추가도 동일 ID/정확 구간/240자/3개 제한으로 재검증한다. 빈 선택·가짜 ID·오류를 성공으로 복원하지 않는다.
5. 명시 조항의 기존 SPARQL 템플릿은 정확 조항 또는 `/` 하위 항·호만 포함한다. 제1조가 제10조에 맞지 않는 경계를 별도 합성 검증했다.

Qwen 세 구성은 각5문항에서8개 요약씩 총24인용을 코드로 추가했다. Phi는 Q01–Q05 모두 모델의 유효한 원래 선택만으로 전체 선택 묶음을 보존해 코드 추가0건이었다. `SourceConditionRetentions`와 `rule-selection-cases.json`에서 원래 모델 선택과 코드 추가를 구분한다. 추가가 있었을 때 원래 출력 JSON을 보존하며, 추가가 없을 때 선택 ID는 최종 검증 인용으로 재구성했다. **전체 모델 원시 JSON을 새로 모두 수집한 것은 아니다.**

## 유지한 경계와 한계

청킹·PDF 본문·채점/정답/인용 검증 소스7파일은 동결 기준선과 같은 해시다. 입력 PDF·질문/정답 JSON·등록 스냅샷·709청크·인덱스·모델 저장소/리비전/설정도 동일하다. 후보/TTL/스키마/원문 등 승인 입력6파일과 승인 상태/27이력의 바이트를 그대로 유지했다. 미승인·구버전 제외는 기존 승인 게시/검증 계약 및 이번 일반 회귀로 확인했다. 대표 출처 정리가 승인 TTL의 출처를 지운 것은 아니다.

이번 구현은 **승인 요약과 명시 적용 관계의 선택·보존**이다. 승인된 상세 조건을 일반 규칙 엔진처럼 실행하거나 범용 RDFS/OWL 추론·실제 개시 날짜 계산을 추가한 것은 아니다. 한국어 사건/관계 질의는 보수적인 제한 어휘 기반이며 복합·부정·확장 친족 관계 전반의 이해를 보장하지 않는다. 선택 문구가 조건부 예외를 제시하는 것과 실제 사용자에게 그 조건이 성립한다고 확정하는 것은 다르다. 제45/58조 RDF는 여전히 승인하지 않았고 사람의 전체 답변 정확도 인증도 하지 않았다.

## 실제 빌드·테스트

- 최종 일반 회귀302개 통과/실패0/건너뜀0: `rdf-selection-regression-20261113.trx`.
- 최종 실제 로컬 PDF·승인9·선택15문항·조항 하위 출처 검사1개 통과: `rdf-selection-local-final-20261113.trx`.
- 새 실제 모델60관측 실행 검증1개 통과,33분46초: `rdf-selection-native-models-20261113.trx`. 60관측을60개 테스트로 중복 계산하지 않는다.
- Python 전후 비교 경계6개 통과.
- 전체 Debug 및 CPU Release/GPU 별도 출력 Release 빌드 경고0·오류0.
- 개발 중 합성 출처 누락·명시 조항 계약/테스트 바이너리 불일치 등으로 실패한 기록은 최종 수정/전체 빌드 뒤 위 통과 결과로 검증했다.

## 산출물과 재현

ROOT: `E:/DevSpace/Myspace_2025v1/MyProjects/TxSemanticLab`

운영 변경: `src/TxSemanticLab.App.Base/Query/ApprovedRuleSelection.cs`, `QueryOrchestrator.cs`, `QueryModels.cs`, `src/TxSemanticLab.App.Base/Knowledge/DiagnosticRdfQueryService.cs`. 네 프로젝트와 참조 방향은 그대로다.

로컬 결과 폴더: `Data/verification/rdf-rule-selection/20261113/`. `evaluation-before/`는 직전 실제 승인 후 결과, `evaluation-after/`는 이번 실제 실행이다. `comparison.json`, `comparison-summary.csv`, `comparison-cases.csv`, `rule-selection-cases.json`, `source-claim-audit.json`, `rdf-coverage-audit.json`, `non-document-exclusion-audit.json`에 지표와 전후 인용을 저장했다. `selection-preflight.json`, 고정 소스/해시와 패치, 최종 TRX, `final-verification.json`도 보존했다. 문항별 실제 사내 인용은 로컬 Data에만 있고 이 보고서에 옮기지 않았다.

```powershell
python tools/compare_rdf_rule_selection_runs.py --root Data/verification/rdf-rule-selection/20261113
./tools/Start-ApprovedArticle50.ps1 -CheckOnly
./tools/Start-ApprovedArticle50.ps1
# GPU 우선: ./tools/Start-ApprovedArticle50.ps1 -Gpu
```

실제 모델 재평가는 기존 LocalApprovalComparison 테스트의 after 단계만 사용한다. `TXSEMANTICLAB_APPROVED_WORKSPACE=ROOT/Data/approved/article50-20261113`, `TXSEMANTICLAB_APPROVAL_ARTIFACTS=새 결과 폴더`, `TXSEMANTICLAB_MODEL_ROOT=ROOT/Models`, `TXSEMANTICLAB_APPROVAL_EVAL_PHASE=after`로 설정하고 같은 `q01-q15.json`을 준비한다. CUDA 실행 셸에는 기존 CUDA/cuDNN 경로가 필요하다. 명시 승인 실행 테스트는 다시 실행하지 않는다.

기존 실행 중 앱/대화 이력은 강제 종료하거나 변경하지 않았다. 사내 자료·질문·모델·결과는 로컬에서만 처리했고 외부 서비스·공개 업로드·Git stage/commit/push는 하지 않았다. `sources/`는 변경하지 않았다.
