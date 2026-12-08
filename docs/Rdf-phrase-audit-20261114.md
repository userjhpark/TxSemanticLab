# RDF 0/9 원인 분석·조건 누락 방어 — 2026-11-14

완료. 직전 실제 평가 60건을 변경 없이 기준선으로 보존하고, 수정한 소스로 동일 PDF·Q01–Q15·모델 4설정을 새로 실행했다(60건, 29분 59초). PDF·RDF·통합 답변 내용은 전후 모두 동일하다. **RDF 공식 문구 점수는 네 설정 모두 0/9 그대로이며, 정확도 향상을 달성했다고 보고하지 않는다.**

## 원인 구분

이번 기준선은 **제58조만 포함한 승인 데이터셋**이다. 제45조·제50조 승인본은 별도 보존되어 있으며 이번 비교에 합치지 않았다. 채점 대상 9문항 중 Q06–Q10 다섯 문항은 제45조여서 이번 RDF 범위 밖이다. 이 5건은 표현 차이나 모델 답변 오류로 분류하지 않았다. 공식 분모 9도 유지했다.

나머지 제58조 채점 대상 Q11·Q12·Q13·Q15는 기존 인용에 질문에 필요한 핵심 원문 조건이 있었으나 정답 문자열과 표현이 달랐다. 아래는 원문·승인 요약과 실제 인용을 대조한 **진단 의견**이며 새 의미 정답이나 사람 확정 정답률이 아니다.

| 문항 | 문구 불일치 | 실제 인용에서 확인한 조건·남은 미확정 사항 |
|---|---|---|
| Q11 | 정답의 `만 8세 이하 또는 초2 이하`와 승인본의 나이·학년 개별 표현 | 입양자녀·양육 신청, 나이/학년 대안, 계속근로 예외 포함. 나이·학년 판단 기준일은 미확정 |
| Q12 | `신청과 의무적 허용 구별`이라는 설명용 문자열 없음 | 개시예정일 전날까지 같은 사업 계속근로 6개월 미만, 세 대상에 대한 허용 의무 예외 포함. 자동 신청 금지나 개인 자격 판정으로 바꾸지 않음 |
| Q13 | `기본 1년 이내` 대신 `일반 기간은 1년 이내` | 근속기간 포함과 조건부 연장 구분 포함. 일반 기간 질문에 연장 자격을 자동 적용하지 않음 |
| Q15 | `동일 업무 또는 동등 임금 직무` 대신 `같은 업무 또는 같은 수준의 임금을 지급하는 직무` | 휴직 종료 후 회사의 복귀 의무 포함. 동일 업무 범위·임금 비교 기준·구체적 복귀일은 미확정 |

현재 채점은 답변 Claims의 Quote 문자열에 모든 필수 문구가 있어야 통과한다. 제목·경고·Message는 채점하지 않는다. 현재 RDF 답변 계약은 승인된 요약 원문을 최대 3개 그대로 인용한다. 승인 요약 15개를 1~3개 선택하는 3,615개 순서 있는 조합을 오프라인으로 검사해도 위 4문항의 필수 문자열 전체를 충족하는 조합은 없었다. 진단 상한 검사에만 중복과 자동 적용 금지 2Rule도 포함했으며, 운영 조회·모델 입력·적용 범위에는 제공하지 않았다. 따라서 현재 계약에서 모델 선택만 바꿔 이 4개 문구 점수를 올릴 수는 없다.

정답에 맞춘 별칭·문구 삽입, 승인 요약 수정, 채점 완화는 하지 않았다. 이후 자연어 답변 생성을 확대하려면 사실 진술과 원문 인용을 분리하고 독립적으로 검증하는 별도 변경이 필요하다. 이번에는 그 계약을 바꾸지 않았다.

## 수정한 실제 조건 누락 방어

`ParentalRuleSelection.cs`의 일반 연장 질문 경로는 검색 결과에 연장 Rule 일부가 빠져도 남은 사례만 반환할 수 있었다. **이번 기존 60건에는 이 결손이 없으므로 0/9의 직접 원인은 아니다.** 승인된 기본 기간 Rule의 LinkedRuleIds와 검색된 연장 Rule 집합이 완전하게 일치해야 답변하도록 보완했다. 기본 Rule 또는 연장 Rule이 빠지면 추가 확인이 필요한 Partial로 보류한다. 오류·불완전한 규칙을 일반 대화로 대체하지 않는다.

이 연결은 검색 완전성 검사에만 사용한다. 개인의 연장 자격, 날짜, 분할 사용, 사업 계속 불가 단서를 추론하거나 자동 적용하지 않는다. 완전한 기존 입력에서는 답변 순서와 내용이 유지된다. 기존 참조 구조·PDF 청킹·인용 검증·정답 기준도 유지한다.

## 실제 전후 비교

| 설정 | 전 평균 초 | 후 평균 초 | RDF 문구 점수 |
|---|---:|---:|---|
| Qwen3-Cpu-SQLite | 27.23 | 26.91 | 0/9 → 0/9 |
| Qwen3-Cpu-Lucene | 26.76 | 26.82 | 0/9 → 0/9 |
| Phi4Mini-Cpu-SQLite | 47.57 | 47.79 | 0/9 → 0/9 |
| Qwen3-GpuPreferred-SQLite | 11.91 | 12.18 | 0/9 → 0/9 |

시간은 질문 접수부터 세 답변·검증 종료까지이며 각 설정 15문항 1회 평균이다. 서로 다른 시점의 단회 실행이므로 속도 개선·악화의 인과 효과를 주장하지 않는다. 실제 모델 실행 중 빌드·회귀 테스트를 병행하지 않았다.

- PDF·RDF·통합 답변 변경 각각 0/60. PDF/통합 공식 문구 점수 각각 1/9 유지.
- 제58조 5문항×4설정 답변 및 선택된 승인 조건 묶음 보존 20/20 유지. 범위 밖 40관측의 RDF 답변 0, 중복 Rule 0, 자동 적용 금지 Rule 채택 0.
- RDF 인용 36/36, 통합 인용 113/113 유효. 인용·원문 구간·출처 탐색 오류, 실행 오류, 충돌 모두 0.
- 모델 원선택 23인용·코드 조건 보존 13인용으로 전후 동일. 코드 보존을 모델 자체 정답이나 RDF 추론으로 집계하지 않음.
- 모델 호출 140회 유지. GPU 설정 35호출은 실제 Cuda, CPU 대체 0. 이번 실행은 GPU 실패를 강제하는 새 실험이 아님.
- Q01–Q05 기존 평가 제외 유지, Q14 PendingHumanReview 유지. 일반 대화·시스템 정보·계산값은 문서 정답으로 집계하지 않음.

## 실행한 검증

모든 명령은 새 ROOT에서 로컬 자료로 실행했다. 실제 모델 평가에는 승인 제58조 작업공간과 로컬 Models, CUDA/cuDNN 경로를 지정했다.

```powershell
dotnet build TxSemanticLab.sln --no-restore -p:TxSemanticLabUseCuda=true
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore -p:TxSemanticLabUseCuda=true --filter 'TestCategory=LocalParentalApprovalComparison' --logger 'trx;LogFileName=rdf-phrase-native-models-20261114.trx'
dotnet build TxSemanticLab.sln --no-restore
dotnet test tests/TxSemanticLab.Test.Win/TxSemanticLab.Test.Win.csproj --no-build --no-restore --filter 'TestCategory!=LocalPdf&TestCategory!=LocalLlm&TestCategory!=LocalGpu' --logger 'trx;LogFileName=rdf-phrase-regression-20261114.trx'
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true -p:OutputPath=bin/contract-verification/Release/ --no-restore
```

CPU/GPU Debug 및 Release 빌드는 경고 0·오류 0.

- 일반 회귀 **352개 통과**, 실패·건너뜀 0.
- 선택 로직 단위 **23개 통과**(일반 352개에도 포함). 신규 4사례는 기본 Rule 누락 또는 연장 3사례 각각의 누락을 차단.
- 실제 승인 데이터 사전검증 **1개 통과**. 실제 자료에서도 연장 Rule을 하나씩 제외한 3사례를 보류하는 것을 확인.
- 실제 Qwen/Phi 평가 테스트 **1개 통과**(내부 60관측).
- Python 비교 경계 테스트 **5개 통과**. 진단 문자 검사는 전체 120관측의 원래 공식 결과와 일치.

## 保全・限界

今回変更した既存運用ソースは `ParentalRuleSelection.cs` のみ。入力・ソース等465ファイルの開始時ハッシュ、評価対象ソースの実行時ハッシュ、元の承認139成果物、PDF・質問・スナップショット・モデル設定の一致を最終検証する。承認15・履歴45・未確定37・自動適用禁止2を維持し、再承認しない。

実UI再操作、個別の人事資格・期日計算、汎用RDFS/OWL推論、新しい人手による意味正答率は未検証。抽出のFontMapping/VisualReviewRequired等の既存警告も削除していない。承認済み条件の引用保全と意味正答率を混同しない。

詳細はローカル `Data/verification/rdf-phrase-audit/20261114/` の comparison.json、comparison-summary.csv、literal-cause-cases.json、literal-attainability.json、source-review-findings.json、final-verification.json、TRX。サーバー送信、Git stage/commit/pushは実行していない。

최종 보존 검증 통과: 동결 465파일 중 의도한 기존 운영 소스 1개만 변경, 실제 평가 소스 89파일 유지, 원 승인 산출물 139파일 불변, 이전 실제60 바이트 동일, 실제 승인 세대·45이력 보존 확인. final-verification.json과 final-artifact-manifest.json 저장 완료.
