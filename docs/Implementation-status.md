# 현재 소스 반영 현황과 확인 방법

기준일: 2026-11-12. 이 문서는 현재 작업 폴더의 소스·검증 기록·실행 파일을 확인하기 위한 안내다.
변경은 이 폴더의 src/tests/tools/docs에 직접 반영돼 있으며, 별도 브랜치의 변경을 합쳐야 하는 상태가 아니다.
현재 ROOT는 E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab 이며, 기존 Git 저장소/원격 설정을 보존했다. 전환 중 stage·commit·push는 하지 않았다.

## 확정한 연구 방향

**기존 PDF 청킹을 유지한 단순 RAG를 기준선으로 삼고, RDF/RDFS/OWL을 활용했을 때 답변 품질이 개선되는지 비교 검증한다.**
PDF 청킹 재구성은 진행하지 않는다. RAG 결과를 의도적으로 나쁘게 만들거나 정답·인용 검증 기준을 바꿔 차이를 만들지 않는다.
의미적 조건·예외·관계 판단의 차이를 원문과 대조해 평가하며, 사용 기술의 이름만으로 우수성을 결론내리지 않는다.
현재 승인된 사내 RDF가 없으므로 시맨틱웹 방식의 우수성은 아직 검증할 가설이다.
OWL 추론 효과가 실증됐다는 의미도 아니다. 실제 RDF 승인·미확정 정답·추론 기능 검증은 각각 구분한다.

## 소스에서 확인할 위치

| 반영된 작업 | 현재 소스/자료 | 확인 내용 |
|---|---|---|
| 솔루션·공통 설정·DI | [솔루션](../TxSemanticLab.sln), [Core](../src/TxSemanticLab.Core/TxSemanticLab.Core.csproj), [DI 구성](../src/TxSemanticLab.App.Base/Composition/ApplicationServices.cs) | 네 프로젝트와 기존 참조 구조, CPU/GPU 실행 구성 |
| PDF 등록·버전·기존 청킹 | [등록](../src/TxSemanticLab.App.Base/Documents/FileDocumentRegistry.cs), [청킹](../src/TxSemanticLab.App.Base/Documents/ProvisionChunker.cs) | 현재 709청크 기준선 유지, 출처·해시·버전 |
| 한글 폰트 매핑 복원 | [추출기](../src/TxSemanticLab.App.Base/Documents/PdfPigTextExtractor.cs), [검증 복원](../src/TxSemanticLab.App.Base/Documents/VerifiedFontRecovery.cs) | 원본 PDF 변경 없이 로컬 폰트 글리프 근거로 복원, 표지 OCR 미구현 |
| SQLite/Lucene 검색 | [검색 색인](../src/TxSemanticLab.App.Base/Search/DocumentSearchIndex.cs), [질의 계획](../src/TxSemanticLab.App.Base/Query/DocumentQuestionPlan.cs) | 같은 청크의 검색 비교와 질문 처리 |
| RDF TTL·SPARQL·승인 | [저장](../src/TxSemanticLab.App.Base/Knowledge/LocalRdfDatasetStore.cs), [승인](../src/TxSemanticLab.App.Base/Knowledge/RdfApprovalWorkflow.cs), [질의 계약](../src/TxSemanticLab.App.Base/Knowledge/IRdfQueryService.cs) | Rule 단위 검토/이력, 승인·현행 출처만 사용 |
| Qwen/Phi·GPU·CPU 대체 | [LLM 서비스](../src/TxSemanticLab.App.Base/AI/LocalLlmService.cs), [GenAI 엔진](../src/TxSemanticLab.App.Base/AI/GenAiLlmBackend.cs), [모델 무결성](../src/TxSemanticLab.App.Base/AI/LocalModelCatalog.cs) | JSON 제한, 매 요청 자산 검증, GPU 모델 재사용·자원 해제·실제 장치/시간 |
| PDF/RDF/통합 답변·인용 검증 | [오케스트레이터](../src/TxSemanticLab.App.Base/Query/QueryOrchestrator.cs), [문맥](../src/TxSemanticLab.App.Base/Query/RagContextBuilder.cs), [검증기](../src/TxSemanticLab.App.Base/Query/EvidenceValidator.cs) | 출처 격리, 원문 구간, 승인/버전 확인, 형식·부재·충돌 처리 |
| 메인 UI·질문 이력·근거 탐색 | [메인 화면](../src/TxSemanticLab.App.Win/Forms/MainForm.cs), [탐색](../src/TxSemanticLab.App.Win/Controls/EvidenceExplorerControl.cs), [PDFium](../src/TxSemanticLab.App.Win/Controls/PdfiumPageView.cs) | 질문 선택/복사, 세 답변 카드, 원문 페이지·RDF 그래프·출처 연결 |
| 평가·회귀·연구 기록 | [평가 실행](../src/TxSemanticLab.App.Base/Evaluation/LocalEvaluationRunner.cs), [점수](../src/TxSemanticLab.App.Base/Evaluation/EvaluationScoring.cs), [테스트](../tests/TxSemanticLab.Test.Win), [연구 정리](Stage12-research.md) | Q01–Q15, 정답 검토 상태, 실패·부재와 실제 실행 기록 |

각 단계의 구현 범위와 당시 한계는 Stage05~Stage12 문서를 확인한다. 과거 수치를 최신 결과로 혼동하지 않도록 날짜별 보고서를 함께 본다.

## 최신 검증 기록

현재 화면과 자동 전환 정책은 [일반 대화 전환 보고서](Conversation-fallback-and-history-20261112.md)를 먼저 확인한다.
아래 제50조/전체 평가 수치는 당시 기록이며 현재 기능의 정답률을 뜻하지 않는다.

최근 기능 변경과 검증은 [제50조 검토/답변/일반지식/이력 보고서](Article50-review-and-answer-ui-20261112.md)를 먼저 본다.
아래 Q01–Q15 전체 평가 수치는 직전 실험 기록이다. 제50조 미승인 후보8개는 별도 로컬 검토본에 있다.

- [한글 복원](Korean-extraction-20261112.md), [Phi JSON](Phi-json-20261112.md), [GPU 지연 개선](Gpu-latency-20261112.md).
- 가장 최근 전체 평가: 동일 PDF·Q01–Q15 60회, 복원 709청크 유지, 회귀·평가202개 통과.
  기록: `tests/TxSemanticLab.Test.Win/TestResults/gpu-latency-evaluation.trx`.
- GPU 평균8.02→4.70초, 첫 질문8.65초·이후14건평균4.42초. 단일 전후 실행의 관측이며 일반 성능 보장은 아니다.
- 전후60건의 채택 PDF 인용이 문자열·순서까지 같고, 형식/인용 오류0·필수 원문9/9를 유지했다.
- 기존 문구 일치1/9는 그대로다. Q14 미확정, Q01–Q05 공지 차이 제외, 승인 RDF0·후보3 Pending을 유지한다.
  의미 정답/충실성은 미확정이며, 현재 자료로 RDF 방식이 더 낫다고 실증한 상태가 아니다.
- 사내 PDF·질문·모델 입력·결과는 로컬 Data/sources/Models에만 두며 외부 전송·공개 저장소 반영을 하지 않는다.

## 직접 실행해 확인하기

작업 폴더의 PowerShell에서:

```powershell
# 준비 상태만 확인
./tools/Start-LocalDemo.ps1 -CheckOnly

# 최신 로컬 시연 실행(CUDA 빌드)
./tools/Start-LocalDemo.ps1

# CPU 전용 빌드로 실행
./tools/Start-LocalDemo.ps1 -Cpu
```

스크립트는 현재 준비된 `Data/demos/gpu-latency-20261112-fcd2c5d1/`를 열고, PDF 재등록·청킹·사실 승인을 수행하지 않는다.
시연 기본 설정은 Qwen/CPU다. GPU 비교는 CUDA 빌드에서 Qwen/GPU 우선을 선택하고 실제 사용 장치를 확인한다.
질문 이력 선택/복사, PDF 답변 카드·출처 페이지 이동, RDF 근거 부재 표시를 확인할 수 있다.
사내 RDF가 미승인이므로 RDF 답변/그래프에 검증된 사실이 있는 것처럼 보이면 안 된다.

현재 소스로 실행 파일을 다시 만들려면:

```powershell
dotnet build TxSemanticLab.sln -c Release --no-restore
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true --no-restore
```

사내 자료를 사용한 긴 평가를 재실행하는 절차는 GPU 지연 보고서에 있다. 단순 확인을 위해 전체 모델 평가를 반복할 필요는 없다.
동기화 참조인 sources/AGENTS·PLANS와 원본 PDF는 수정하지 않는다. 이후 작업 방향은 README와 Next-session의 최신 사용자 지시를 따른다.

최신 기준일 구조화·실제 모델·60건 회귀: docs/Reference-date-20261112.md.

근속기간·연차 계산 입력 창 및 규정 검증/테스트: docs/Annual-leave-20261112.md.

연차 추가 전후 실제60건 회귀 및 채점 격리: docs/Annual-leave-regression-20261113.md (Phi Q02 답변 범위 축소 별도 기록).

Phi Q02 개시 조건 보존과 동일60건 전후 비교: docs/Phi-Q02-condition-retention-20261113.md.

Phi Q09 기본일수·월 개근 조건 보존과 동일60건 비교: docs/Phi-Q09-condition-retention-20261113.md.


## 최신 완료 — 비교 기준선 고정·정답 검토 (2026-11-13)
상세 docs/Research-baseline-and-gold-review-20261113.md. 독립 고정본435파일/14.6GB·소스202항목 검증. 현재60건에서 검증된 모델선택과 코드추가11건/15인용 분리, 순수RAG 아님·원시JSON미기록49건 명시. PDF54조 휴일 제외 확인으로 Q01–Q05 일괄 제외사유 재검토 필요하지만 정답/채점상태 변경없음. Q14미확정·승인RDF0 유지. 로컬 gold-review.html에6문항과원문/화면/미확정항목 정리. 합성RDFS2규칙으로6트리플 검증, 운영추론/승인 아님. 이번275테스트통과·CPU/GPU Release0경고0오류, 새모델추론없음. 새 산출물은 부모고정본과연결한supplement로보존. 다음은사람정답검토이며 승인/추가단계자동진행하지않음.


## 최신 완료 — 제50조 구조화 RDF 후보 검토 (2026-11-13)
상세 docs/Article50-condition-review-20261113.md. 새 Data/reviews/article50-conditions-20261113/index.html에 9개 Pending Rule(5일수·공통신청·사용원칙·개시선택·종료후예외)과 정확한 원문 인용/해시/페이지 연결. 이전8개 후보와 기준선 보존. 후보 TTL/RDFS 별도 검토 네임스페이스·72분류/관계트리플 전파만 수행. 대안→필수 전환/결혼에 사망예외 적용 없음. 승인0·승인TTL0·재시작 전후 답변근거0. 상세조건TTL은 운영 승인 계약/계산기 미연결. 최종277 C#테스트+3 Python통과·CPU/GPU Release0경고0오류. 기존318검토파일·정답JSON·PDF·운영src해시유지. Q01–Q05제외·Q14미확정·승인RDF부재 유지. 새LLM호출/문서재평가/승인없음. 다음은 사용자 Rule별 검토이며 자동승인하지 않는다.


## 최신 완료 — 제50조 합의 후보 v2 (2026-11-13)
상세 docs/Article50-agreed-candidates-v2-20261113.md. 9개 Rule 원문 대조 확인 해석을 새 Data/reviews/article50-conditions-20261113-v2/의 기존 계약 JSON·상세 JSON·TTL에 반영. 제2항 DefeasiblePrinciple에 효과별 조정2개: 사망 다음날 선택/종료후 예외는 IncludeEventDay만 강제하지 않고 Continuous 유지, 결혼 적용 제외. 원문 연결 및 4종 상황 SPARQL 조회 검증. Pending9·Approved0·재시작 전후 승인근거0 유지, 상세 구조의 운영 승인 계약/계산 엔진은 미연결. 전체278 C#통과 후 후보3개 최종 재검증·Python6통과, CPU/GPU Release0경고0오류. 이전검토61파일·운영/프로젝트85파일·PDF709청크·질문/정답 해시 유지. Q01–Q05제외·Q14미확정·로컬만·새모델평가/승인없음.


## 최신 완료 — 상세 승인 계약 v2 (2026-11-13)
상세 docs/Structured-approval-contract-v2-20261113.md. App.Base 선택적 Structured 계약으로 상세 JSON/효과/적용 관계·Rule TTL·스키마 및 여섯 검토 파일 해시를 ReviewDigest에 결합. 파일/등록스냅샷 변경→NeedsRevision·승인무효·새이력, 복원해도 자동복구없음, 최신세대 패키지 갱신→Pending. 참조 Rule의 동일묶음 승인닫힘이 충족될 때만 상세 게시. legacy계약호환·상세묶음 요약전용Import차단. 최종291 C#통과·Python6통과, 실제제50조 새계약Pending9/Approved0·승인TTL0·재시작전후근거0. CPURelease/GPU별도출력Release0경고0오류. 기본GPU출력은실행중앱파일잠금으로복사실패했고프로그램종료없이별도출력검증(실행중앱교체없음). Core/UI/참조·실제후보6파일·PDF/정답해시유지. Q01–Q05제외/Q14미확정·로컬만·새모델평가/사내승인없음. 조건/날짜계산엔진은별도.


## 최신 완료 — 제50조 실제 승인 및 전후120건 평가 (2026-11-13)
상세 docs/Article50-approved-evaluation-20261113.md. 사용자 명시지시로 계약v2 실제Approved9/Pending0·692트리플·27이력·원문16연결 보존. canonical Data/approved/article50-20261113/, 전후/입력/전체세대93파일 해시는 Data/verification/article50-approval/20261113/. 미승인/구버전복사본 제외·실제9승인유지 확인. 승인전Pending복사본60+승인후60 실제모델평가 완료(58분28초). PDF인용60/60동일·RDF/통합60/60변경, 채택인용77/77→155/155·탐색오류0. PDF/통합문구1/9유지, 네구성 전체평균초13.32→40.51/12.58→40.12/26.36→72.09/5.48→15.09. 모델60→180호출·CUDA대체0. 무관한승인Rule이범위밖40건에인용됨: 문서전체조회→정렬첫3문맥(app+i1+i1) 병목, 승인과관련성구분. 추론엔진효과검증아님·Q01–Q05제외/Q14미확정 유지. 실제승인검증1·120관측비교검증1·별도회귀291·Python9통과, CPU/GPU별도출력Release0경고0오류. Start-ApprovedArticle50.ps1로승인본사용·기존앱종료/이력변경없음. AnswerQualityVerified=false유지. 다음은질문별Rule조회/중복·문맥선택개선이며이번에미수정.


## 최신 완료 — 승인 Rule 관련성·중복·조건 보존 개선 (2026-11-13)
상세 docs/Rdf-rule-selection-20261113.md. 운영4파일 반영·네프로젝트참조 유지. 동일Approved9 상태 기존60+새60 실제비교완료(새실행33분46초). 범위밖제50조40→0, 일수Rule보존1/16→16/16·선택승인요약묶음0/20→20/20(정답점수와별도), 중복Rule9→0, PDF60/60동일·인용탐색오류0·통합인용155/155→129/129·문구1/9유지. 전체평균초40.51→29.78/40.12→30.74/72.09→57.52/15.09→12.10; 제50조질문일부소폭증가·단회/시점차/초기동시검증부하주의. 모델호출180→140·CUDA35회실제Cuda/대체0. Qwen코드추가24인용·Phi추가0/자체선택완전보존, 일반RDFS/OWL/달력추론추가아님. 최종일반302·로컬사전1·실제모델실행1·Python6통과, CPU/GPU별도Release0경고0오류. 청킹/채점/인용소스7·승인입력6·승인상태/27이력/모델/PDF/질문해시유지·재승인없음. Q01–Q05제외/Q14미확정·45/58조미승인·로컬만유지. 결과 Data/verification/rdf-rule-selection/20261113/. 승인본은Start-ApprovedArticle50.ps1사용.


## 최신 완료 — 제45조14개 미승인 후보 (2026-11-13)
상세 docs/Article45-candidates-20261113.md. Data/reviews/article45-conditions-20261113/index.html 및 Open-Article45Review.ps1. 원본21쪽화면대조·동일709청크유지,14Rule(기본·월개근2분기·가산·상한·시기·임금·시기변경·출근간주3·소멸·최초1년기간·귀책예외). 같은v2여섯파일해시에AnnualLeaveRule유형만추가. 별도workflow Pending14/Approved0·재시작전후조회0·승인TTL0. 제50조Approved9/27이력/93파일바이트그대로·운영가져오기/승인없음. C#304통과(일반303+로컬1)·Python8·노트JS DOM대역통과, CPU/GPU별도Release0경고0오류. 청킹/정답/채점/인용·계산/질의유지·새LLM/Q01–Q15평가없음. HTML실제브라우저/시각검사미실행·PDF화면확인. 조건Label은검토표현·범용추론아님·연차운영선택/계산미연결. RDF승인금지지시유지.


## 최신 완료 — 제45조 합의 반영 후보v3 (2026-11-13)
상세 docs/Article45-agreed-candidates-v3-20261113.md. Data/reviews/article45-conditions-20261113-v3/index.html·Open-Article45Review.ps1기본v3. 14합의반영·기간6개(산정/월개근/가산주기/사용기간·종료시점)·공통월급부AnyOfInclusive/한직원한개근월1회·효과범위관계16개. 모호한Effect.Window/전체RuleOverrides제거. 같은계약v2에선택AnnualSemantics주석v1 추가·v3누락/잘못된역할/과도한범위/무조건예외/중복급부표현거부. 새별도workflow Pending14/Approved0·이력가져오기14·검토/승인다이제스트null·재시작전후답변0·승인TTL0. 이전검토46파일/확인14·제50조93파일/실제Approved9/27이력보존·원본PDF/스냅샷709청크/정답·인용·채점/네프로젝트유지. 최종C#314(일반312+신후보1+기존승인조회1)·Python16·메모DOM대역통과, CPU/GPU별도Release0경고0오류. 실제브라우저시각/다운로드미검증. 새LLM/Q01–Q15답변평가없음·조건/날짜추론및연차운영질의/계산미연결. 원확인의견을새승인으로옮기지않았으며별도검토다이제스트필요. RDF승인금지유지.


## 최신 완료 — 제45조v3 실제승인·전후120관측 (2026-11-13)
상세 docs/Article45-approved-evaluation-20261113.md. 사용자명시지시로계약v2/후보v3 Approved14/Pending0·1003트리플·기간6/효과범위16·19출처·42이력보존. canonical Data/approved/article45-v3-20261113/, 보존평가 Data/verification/article45-approval/20261113/(핵심131파일해시). 승인전Pending복사본60+후60새실제평가완료41분56초, PDF/통합60/60동일·RDF채택0→0·문구1/9유지·인용77/77→77/77·오류0. 시간초12.70→27.18/12.14→22.61/27.91→41.74/5.83→10.10; 모델60→120회(RdfIntent추가)·CUDA15+30실제Cuda/대체0. AnnualLeaveRule운영선택분기미연결: 연차20관측에서19검증행/14Rule뒤NoApplicableApprovedRule. 승인실패/부재와선택실패구분, 질의/계산/RDFS/OWL효과미검증. 제45조단일dataset비교·제50조별도9승인/27이력그대로·Q01–Q05제외/Q14미확정·운영소스/709청크/정답·인용그대로. 승인검증1·비교검증1·일반312·Python6통과·CPU/GPU별도Release0경고0오류. Start-ApprovedArticle45.ps1로승인본확인(AnswerQualityVerified=false/연차질의미연결). 승인동작재실행금지. 다음은승인연차Rule선택/조건보존연결별도구현.


## 최신 완료 — 승인 제45조 질문별 선택·조건 보존 (2026-11-14 KST)
상세 docs/Annual-rule-selection-20261113.md. 기존Approved14 실제60+개선후새60 비교완료(새실행30분6초). 제45조20관측 답변/선택요약묶음0→20, 범위밖40관측 제45조인용0유지·중복0·PDF60/60동일·RDF/통합각20변경. 통합인용77/77→129/129·RDF52/52·오류/충돌/탐색실패0. 모델원선택22+코드추가30이며 정답률/일반RDFSOWL추론과구분. PDF/통합문구1/9유지·RDF0→1/9; Q01–Q05제외/Q14미확정·제58조미승인·제50조별도9승인 유지. 평균초27.18→27.19/22.61→26.72/41.74→47.81/10.10→12.03, 모델120→140회·후CUDA35호출/CPU대체0. 일반328·로컬사전1·실제모델실행1·Python4통과, CPU/GPU Release등0경고0오류. 운영기존파일ApprovedRuleSelection만변경·AnnualRuleSelection추가, 청킹/인용/채점/참조및승인보존148파일해시유지·재승인없음. RuntimeAnnualSelectionImplemented=true/AnswerQualityVerified=false. Start-ApprovedArticle45.ps1로실행. 실제UI재조작/개별적용·계산·범용추론은이번미검증. 산출물 Data/verification/annual-rule-selection/20261113/. 사내자료로컬만·Git stage/commit/push없음.


## 최신 완료 — 제58조 육아휴직 미승인 후보 (2026-11-14)
상세 docs/Article58-candidates-20261114.md. Data/reviews/article58-conditions-20261114/index.html·Open-Article58Review.ps1 준비. 원본25쪽 화면 대조·동일709청크 유지,15Rule(대상3·신청허용예외1·기간/근속2·연장3·분할1·보호/단서3·복귀1·협조1). 계약v2여섯파일·후보개정2·ParentalLeaveRule유형/스키마클래스만추가. 별도패키지workflow Pending15/Approved0·가져오기15이력·승인/검토digestnull·재시작전후답변조회0·승인TTL0. 분할적용/사업계속불가단서범위/연장증빙등미확정,15개모두사용자원문대조대기. 신청절차59조·다른제도60조관련원문분리/이번Rule대상외. 일반329·실제PDF검증1·Python11통과, CPU Debug/Release·GPU별도Release0경고0오류. 청킹/질의/정답/인용/프로젝트참조·기존45/50승인및옛후보해시보존. 실제브라우저/메모다운로드·새LLM/Q01–Q15평가미실행. 운영가져오기/승인없음, 기간문구구조화는계산/추론엔진아님·Q14미확정/Q01–Q05제외유지·사내자료로컬만·Git stage/commit/push없음. RDF승인금지지시유지.


## 최신 완료 — 제58조 합의 반영 후보v3 (2026-11-14)
상세 docs/Article58-agreed-candidates-v3-20261114.md. 새 Data/reviews/article58-conditions-20261114-v3/index.html·Open-Article58Review.ps1 기본v3. 15개 확인 해석·미확정37항목을 계약v2 JSON/TTL/스키마에 결합, 후보개정3·SourceComparedNotApproved와Unconfirmed 명시. 분할/사업계속불가2Rule은ApplicabilityUnconfirmed=true·Applies/Overrides/Requires없음·관련Link는탐색전용·자동적용안함. 별도검증workflow Pending15/Approved0·가져오기15·review/approvaldigestnull·재시작전후조회0·승인TTL0. C#일반329·실제PDF검증1(잘못된복사본4종거부포함)·Python17통과. CPU Debug/Release·GPU별도Release0경고0오류. 기존314동결파일중Graph/Contract2개만수정·나머지312해시동일, 새로운주석헬퍼추가·청킹/질의/정답/인용/참조·45/50승인/구58후보의견그대로. 실제브라우저/다운로드·새LLM/Q01–Q15평가미실행·Q14미확정/Q01–Q05제외·로컬만유지. RDF승인/운영가져오기없음·승인금지유지.


## 최신 완료 — 제58조v3 실제 승인·전후120관측 (2026-11-14)
상세 docs/Article58-approved-evaluation-20261114.md. 사용자 명시 승인으로 별도 Data/approved/article58-v3-20261114/ Approved15/Pending0·1068트리플·16원문연결·45이력 보존. 미확정37·자동 적용 금지2/적용관계0 유지. Data/verification/article58-approval/20261114/에 입력6·전후Export·전체승인이력·139보존파일해시. 분리복사본 미승인/구버전 제외·현재승인본불변 확인. 같은PDF709청크/Q01–Q15/인덱스/모델로 새 전60+후60 완료42분1초. PDF/통합60/60동일·RDF채택0→0·인용77/77→77/77·오류/충돌/출처실패0·문구PDF/통합1/9유지·RDF0/9유지. 평균초12.46→23.02/12.58→24.04/23.71→48.16/5.28→10.98. 모델60→120(RdfIntent추가)·RdfAnswer0·CUDA전15/후30모두Cuda/CPU대체0. ParentalLeaveRule 운영선택미연결: 제58조20관측16검증출처/15Rule뒤NoApplicableApprovedRule. 승인과답변효과구분·품질개선주장금지. 승인검증1·실제평가검증1·일반329·Python4통과·CPU/GPU빌드0경고0오류. 운영src/참조/청킹/정답/인용·기존45/50승인·구58입력해시유지. Q01–Q05제외/Q14미확정·비문서집계제외·로컬만유지. Start-ApprovedArticle58.ps1/RuntimeParentalSelectionImplemented=false/AnswerQualityVerified=false. 승인 범주 재실행 금지. 다음은 승인 육아휴직 Rule 질문별 선택·미확정 연결의 별도 구현.


## 최신 완료 — 승인 제58조 질문별 선택·조건 보존 (2026-11-14)
상세 docs/Parental-rule-selection-20261114.md. 기존실제승인후60+새실제60 비교완료(새29분54초). 제58조20관측답변/선택요약묶음0→20, 범위밖40관측0·차단2Rule채택0·중복0·PDF60/60동일·RDF/통합각20변경. RDF인용36/36·통합77/77→113/113·인용/출처/실행오류/충돌0. 모델원선택23+코드추가13; 문구PDF/통합1/9유지·RDF0/9유지, 의미정답률과구분. 평균초23.02→27.23/24.04→26.76/48.16→47.57/10.98→11.91, 모델120→140·GPU후35실제Cuda/CPU대체0·단회시점차주의. 기존소스ApprovedRuleSelection/QueryOrchestrator2개변경·ParentalRuleSelection추가, 미확정37/승인15/45이력/기존승인139보존파일불변. 분할/사업계속불가자동선택제외·추가확인Partial·PDF없어도일반대화전환차단(실제자료+모델대역검증). 일반348(신규19포함)·사전1·실제모델1·Python5통과, CPU/GPU빌드0경고0오류. 청킹/정답/인용/참조유지·Q14미확정/Q01–Q05제외·비문서채점제외·로컬만·재승인없음. RuntimeParentalSelectionImplemented=true/AnswerQualityVerified=false·Start-ApprovedArticle58.ps1사용. 실제UI재조작/전질문정확도/개인자격·날짜·범용RDFSOWL추론미검증. 산출물 Data/verification/parental-rule-selection/20261114/.


## 최신 완료 — RDF0/9 원인 분석·누락 방어 (2026-11-14)
상세 docs/Rdf-phrase-audit-20261114.md. 제58조 단일 승인본 기준 채점9 중 제45조 범위밖5·표현차4로 진단, 정답/별칭/인용 기준 변경 없음. 승인15요약의1~3개 순서조합3615개에서도 제58조 채점4문항 전체필수문구 불가능 확인(진단용, 의미정답률 아님). 일반 연장검색에서 기본Rule 연결집합이 불완전하면 Partial 보류하도록 ParentalRuleSelection만 수정. 기존 실제60+새60(29분59초), 세답변60/60동일·RDF0/9/PDF통합1/9유지·RDF36/36/통합113/113·오류0·조건묶음20/20·범위밖/금지Rule채택0. 시간초27.23→26.91/26.76→26.82/47.57→47.79/11.91→12.18(단회). 모델140/실제Cuda35/대체0. 일반352·단위23(포함)·실자료사전1·실제모델1·Python5통과, CPU/GPU Debug/Release 경고오류0. 승인15/45이력/미확정37/자동적용금지2·재승인없음·Q01–Q05제외/Q14미확정·로컬만 유지. Data/verification/rdf-phrase-audit/20261114/ 보존. 다음에는 이 진단을 기준으로 연구 비교 범위와 사실진술/인용 분리의 별도 필요성을 검토할 수 있으나 이번에는 계약 확장하지 않음.


## 최신 완료 — RDF 사실 요약·PDF 원문 인용 분리 (2026-11-14)
상세 docs/Rdf-fact-separation-20261114.md. QueryAnswer.Facts에 승인된 요약 첫문장/조건·유의사항/미확정과 PDF 원문 바인딩 별도 저장, 카드 표시 분리. 기존 Claims·공식 채점·정답·청킹·인용 기준 불변/자유 LLM요약·정답삽입 없음. 기존 실제60+새60(30분23초), 제58조20답변/36요약/44원문검증·표시중복제거28, 모든조건·미확정보존. 기존인용PDF/RDF/통합60/60동일·RDF36/36/통합113/113·오류0·범위밖/금지Rule채택0. 문구RDF0/9/PDF통합1/9유지(새요약은공식채점외·정확도향상주장없음). 시간초26.91→27.67/26.82→27.20/47.79→48.05/12.18→12.35(단회), 모델140/실제Cuda35/대체0. 최종일반366(신규14포함)·단위14·실자료사전1·실제모델1·Python12통과, CPU/GPU Debug/Release경고오류0. 기존운영3/실자료테스트1변경·운영2신규, 540동결/평가소스91/원승인139불변확인. 승인15/45이력/미확정37/자동적용금지2·재승인없음·Q14미확정/Q01–Q05제외·비문서채점제외·로컬만유지. Data/verification/rdf-fact-separation/20261114/. 최종Release반영·실제UI재조작미검증·AnswerQualityVerified=false.


## 최신 완료 — 사실 요약 정답 요소의 별도 평가 (2026-11-14)
상세 docs/Rdf-fact-element-evaluation-20261114.md. 운영코드/모델수정·새추론없음, 동일PDF/Q01–Q15 직전실제60관측재평가. 새도구 evaluate_rdf_fact_elements.py·테스트9통과. Facts.Text/Qualifications만 의미대조근거허용(원문인용/조건Label/메타데이터혼입금지). 내용해시결합 AssistantSourceComparison 의견·사람의 새 의미정답률 아님. 네설정 모두 Q11/12/13/15의 필수6요소와추가조건6점검보존, 실제전체요약조건/예외누락미확인·표현차4. Q11또는/Q12자동금지아님은Qualifications에있어첫문장단독표시주의. Q06–10제45조범위밖5·Q01–05제외/Q14미확정유지, 공식RDF0/9·요약엄격문자0/9·이전인용36/36/통합113/113보존. 사내자료로컬만·승인15/45이력/미확정37/자동적용금지2/적용관계0 유지·재승인없음. Data/verification/rdf-fact-elements/20261114/source-element-review.md와element-review.json으로검토가능. 기존src/직전평가/승인해시보존. 이번.NET빌드·새응답시간측정없음.


## 최신 완료 — Q11/Q12 사실 요약 첫 문장 명료화 (2026-11-14)
상세 docs/Rdf-fact-lead-20261114.md. 승인 Summary의 또는/그리고 관계·자동 금지 설명을 단어/순서 그대로 첫 문장 괄호에 통합(문장부호만변경), ProjectionVersion2/과거1호환. 운영Builder/DTO2파일만변경·청킹/선택/정답/인용/참조불변. 기존실제60선택을새C#Builder로재생(새추론0/응답시간재측정0), Q11·12 대상8관측 첫문장명시0→8,16사실변경·다른52요약문구보존. .NET공식180평가재계산동일·RDF0/9/인용36/36/통합113/113·원문44/44/오류0·조건/미확정보존. 일반372(단위20포함)·실재생1/사전1·Python18통과, CPU Debug/CPU·CUDA Release경고오류0·최종실행파일반영. 승인15/45이력/미확정37/자동금지2/적용관계0·Q01–05제외/Q14미확정·로컬만·재승인없음. Data/verification/rdf-fact-lead/20261114/lead-examples.md로전후확인. 의미요소대조사람확정아님·실제UI재조작/새모델·GPU대체추론미실행.


## 최신 완료 — 첫 문장 보완 후 실제 Qwen/Phi 재평가 (2026-11-14)
상세 docs/Rdf-fact-lead-native-20261114.md. 현재코드변경없이 동일PDF/Q01–Q15/모델4설정 새실제60관측(30분16초) 완료, 이전실제60과비교(재생은새추론미집계). Q11/12첫문장명시0/8→8/8·정답요소6/추가조건6보존(AssistantSourceComparison, 사람확정의미정답률아님). 기존PDF/RDF/통합인용60/60동일·RDF36/36/통합113/113/별도원문44/44·오류0·조건묶음20/20·범위밖/금지Rule채택0. 공식RDF0/9·PDF통합1/9유지. 전체평균초27.67→27.23/27.20→27.17/48.05→48.23/12.35→12.32(단회시점차·속도인과주장없음). 모델140회/Cuda35/CPU대체0. 이번GpuDebug빌드0경고0오류·실제평가1/Python5통과·593동결/원승인139불변. 앞작업일반372등소스동일/이번재실행안함. 승인15/45이력/미확정37/자동금지2/적용관계0·Q01–05제외/Q14미확정·로컬만·재승인없음. Data/verification/rdf-fact-lead-native/20261114/actual-first-leads.md·comparison.json 참조. 실제UI재조작/새GPU실패강제/사람의미평가미검증.


## 2026-11-15 완료 — 승인 3조항 함께 조회

[완료 보고서](Approved-read-group-20261114.md). 제45/50/58조 원 승인 38개와 이력114개를 보존한 명시적 읽기 그룹을 구현했다. 실제 Qwen/Phi 60관측 완료(46분12초), 일반377·계약5·실자료 사전1·실모델1 통과. CPU/CUDA Release 각각 경고0/오류0, 실행 준비 점검 통과. PDF/RDF/통합 문구점수는 각1/9, RDF 이전0/9→1/9; RDF 범위5/15→15/15, 인용오류0, 전체 응답시간 증가. 보조 원문 요소 점검은 Q09 대상명 암묵성을 사람 검토 필요로 유지한다. Q01–Q05 제외/Q14 미확정, 제58조 미확정37·자동적용 차단2 유지. 자세한 산출물은 Data/verification/approved-read-group/20261114. 이전 진행 중 기록은 이 완료 기록으로 대체한다. 실제 GUI 클릭·새 RDFS/OWL 추론·의미 우수성은 검증하지 않았다. 다음 작업 전 final-verification.json 및 원 승인 지문을 확인한다.


## 2026-11-15 완료 — Q09 원문 제목으로 휴가 대상 명시

[Rdf-subject-context-20261115.md](Rdf-subject-context-20261115.md). 기존 승인 요약의 암묵적 대상에 같은 PDF 상위 조항 제목을 별도 SubjectContext로 연결(ProjectionVersion3). 질문/정답/RuleID로 용어 삽입 없음. 실제60관측46분38초 완료, Q09 4/4구성 모두 명시. PDF 답변0변경/RDF·통합 사실표시각48변경, 원 인용집합·승인본문·조건·미확정0변경(순서만PhiQ02/Q06 2건), 문구PDF/RDF/통합각1/9유지·인용오류0. CPU/GPU Release0경고0오류, 일반380(사실계약23포함)/사전1/실모델1/Python5통과. 원승인38/이력114/58조미확정37·차단2/청킹/골드/인용기준 보존. Q01–Q05제외/Q14미확정 유지. 기존 보조 의미 장부는 제목 추가로 바뀐 지문을 자동 통과시키지 않음(채점대상7문항 재검토 필요), Q09제목명시만별도직접검증. 최종 산출물 Data/verification/rdf-subject-context/20261115. 진행중기록은이완료기록으로대체. 실제UI클릭미검증.


## 2026-11-15 완료 — 제목 추가 후 보조 의미 재검토

[Semantic-rereview-20261115.md](Semantic-rereview-20261115.md). 직전 실제 모델60건/동일PDF·Q01–Q15를 새 모델추론 없이 원문 화면21/22/23/25쪽과 재대조. 지문 변경7문항(Q06–Q12) 포함15문항의 새 보조 장부 연결, 미연결0. 구성별 대상9: 표현차7·필수문구충족1·Q09대상명시개선1. 검토 범위의 실제 조건·예외 누락 미발견; 보조 검토를 사람 의미 정답률로 올리지 않음. 공식PDF/RDF/통합각1/9/기준·인용불변, Q01–05제외/Q14미확정·58조미확정37/차단2 유지. 승인38/이력114/원저장소321파일 불변. Python신규계약10통과, 운영92소스불변·.NET/실모델재실행없음. 산출물 Data/verification/semantic-rereview/20261115. 이전 보고서의 재검토 대기는 이 새 장부에서 해소했으며 과거 산출물은 그대로 보존. 사람 독립검토/공식정답확정/전체규정 완전성은 별도.


## 2026-11-15 완료 — 사용자 Q14 일반 정답 확정·재채점

[Q14-confirmed-20261115.md](Q14-confirmed-20261115.md). 사용자가 세 연장 경우·총1년6개월을 명시확인하고 Q14정답확정/평가반영을 지시했다. 현재 입력 Data/Evaluation/current/q01-q15.json 및 q14-confirmation.json, 새세트SHA0cc80ddadac1ae936f46f8186158b1a3d83e19d9404bfad3af9b17c8da315900. Q14 Confirmed/eligible, 질문/Facts 및 타14문항 불변, 독립 원문은 같은 PDF 복원본문으로 교정. 세부미확정37/자동적용차단2/승인38/이력114 보존, 새RDF승인없음. 원 실제답변60건 C#기존채점기재실행+출처200건새검증/이전점수정확재현, 새모델추론0. 엄격PDF/RDF/통합각1/9→1/10(확장 적용 조건 문자열 미포함; 기준완화없음), 일반확정범위 출처포함12/12는별도진단. 답변/시간불변. CPU Debug/Release0경고0오류, 일반383/재채점1(1분44초)/Python6통과. 최초 QueryRequest 역직렬화는 테스트 전용 판독으로 해결; 운영92소스불변. Native 읽기그룹 테스트는9/Pending하드코딩대신 입력suite의분모/상태확인. 과거suite·보조검토는역사기록으로보존; Q14미확정과9분모를현재상태로재사용하지않는다. 산출물 Data/verification/q14-confirmed/20261115.


## 2026-11-15 완료 — Q14 구체 항목 별도 평가

[Q14-concrete-rubric-20261115.md](Q14-concrete-rubric-20261115.md). 사용자 확인 범위로 E1각각3개월이상/E2한부모독립/E3중증장애아동부모독립/E4세경우OR/E5연장후총18개월을 구조화, 모두+인용/자동적용차단/미확정유지3guard 필요. 현재 Data/Evaluation/current/q14-concrete-rubric.json 별도연결, legacy suiteSHA0cc80d... 및Facts/기존채점불변. 같은저장실제60관측→Q14 12카드구체항목60/60·보호36/36, 기존Q14문구0/12/전체각1/10유지. 혼합2/10/전체의미정확도 생성없음. PDF는ClaimQuote, RDF/통합은Facts를검토해RawQuote/Conditions로요약누락구제금지. 출력전체지문결합·달라지면새검토, 일반자동의미추론기아님/사용자가모든출력을새채점했다고주장금지. Python27통과(본문/판단주석변형·자료형·논리·기간·자동적용/미확정/인용guard), .NET/모델재실행0·운영92소스불변. 이전C#출처200검사증명재사용, 이번Q14RDF/통합24사실원문재검증. 승인38/이력114/미확정37/차단2보존. PDF원문카드미확정세부명시없음과RDF주석보존구분, 통합의미미검증/결론보류메시지유지. 산출물 Data/verification/q14-concrete-rubric/20261115.


## 2026-11-18 완료 — Q14 통합 조건부 결론

[Parental-extension-reasoning-20261118.md](Parental-extension-reasoning-20261118.md). 승인 연장 Rule의 공통기본관계/동일총기간/RequiredCondition을 검사해 대안 조건부 결론을 생성, PDF채택문장과기간/조건교차검사·전후재검증. ReasonedConclusion은Integrated전용, PersonalEligibilityDecided=false. 개인질문NeedsInformation/근거불완전Withheld/오류충돌생성안함. 기간코드고정/Q14골드참조/새승인/일반OWL추론없음. 표시결론: 공통조건+연장사유중하나면총1년6개월, 이유·미확정·출처 연결. AgreementUnverified/Partial·기존인용/채점 유지. 실제저장60재생중Q14만4개새결론·타56/PDF/RDF불변·각1/10유지, 출처200새검사; 실제통합경로모델대역3기존호출, 새nativeLLM0/새시간측정0. 단위14포함일반397·실자료2통과(2분38초), CPU Debug/Release/CUDA Release0경고0오류·런처CheckOnly통과. 초기URI역할혼동/테스트passageId오류보완후재실행통과. 승인38/이력114/미확정37/차단2/청킹/참조 보존. 운영기존3파일+신규Core ReasonedConclusion/App.Base ParentalExtensionReasoner2개. 실제GUI클릭/새QwenPhi·GPU미검증. 구체항목旧내용지문장부는새통합표현에자동승계금지. 산출물 Data/verification/parental-extension-reasoning/20261118, 시작 tools/Start-ApprovedEmploymentRules.ps1(-Gpu).


## 2026-11-18 완료 — GPU 배포 선택 진단

[Gpu-launch-diagnosis-20261118.md](Gpu-launch-diagnosis-20261118.md). 사용자 GPU모드 불작동 문의: 저장설정Qwen/GpuPreferred인데 기본Start-ApprovedEmploymentRules는CPU전용EXE를열던구조. 직전프로세스는없어실제직전경로미확인, 동일증상CPU배포에서직접재현: onnxruntime-genai-cuda.dll missing/Error126→GpuAttemptFailed:InitializationFailed→CPU대체. CUDA배포 실제Qwen합성추론성공/CPU대체0/CUDA MatMul394이벤트. 각진단테스트1통과7초·8초/각빌드0경고0오류. 스크립트기본은저장정책을존중해GPU우선이면CUDA선택, -Gpu명시선택유지, CheckOnly에Build/ConfiguredDevice표시. 현재기본/-Gpu모두CUDA선택확인. 새로실행후새질문의실제장치확인, 과거질문장치기록유지. CPU EXE직접실행은CUDA불가. 사내PDF없는합성입력만·승인/정답/운영추론코드불변. Q14전체실모델·GUI재검증은아님. 산출물 Data/verification/gpu-diagnosis/20261118.


## 2026-11-18 완료 — 속도 구간별 실측

[Query-performance-20261118.md](Query-performance-20261118.md). 동일PDF/Q14 한 문항·Qwen3/SQLite: GPU 첫33.06초/반복27.46초/CPU57.12초, 실제모델9회·CUDA6/CPU3·대체0. 반복GPU 원문로딩905회10.60초·승인상태25회10.69초·모델전체해시3회6.00초(중첩합산금지), SPARQL3회2.14ms·순수조건조합1.22ms/전후검증포함4.72초. 그래프DB교체보다 반복검증이 우선 개선대상. 계측만 추가·최적화 미구현/새DB없음. 원인코드경로·전체구간자료 Data/verification/query-performance/20261118. 승인321파일/골드/청킹/인용/모델옵션 불변·Claims/Facts 과거동일·카드인용24/24. Q14일반확정범위/세부미확정·자동적용금지 유지, Q01–05제외. 일반초기395통과/2개UI구빌드검사실패→전체빌드후397통과, 실제진단1통과, CPU/CUDA빌드경고오류0·런처CheckOnly. 전체Q01–15/Phi새평가없음·최적화개선율아님. 다음은 검증 경계를 유지한 문서·승인 스냅샷 중복읽기 제거 검토.


## 2026-11-18 완료 — Rule 유지·검증 작업 내 원문 재사용

[Document-validation-batch-20261118.md](Document-validation-batch-20261118.md). Reconcile 한 작업 안에서 DocumentValidationBatch로 원문 공유, 종료시 실제 전체SHA/스냅샷 재검증·작업간캐시없음. 기존운영Workflow1개변경+신규Documents헬퍼1개, Rule/패키지/승인/인용/청킹/모델검증 유지. 같은Q14 실제Qwen GPU첫33.06→21.23초/반복27.46→16.99초/CPU57.12→40.20초(각1회·CPU RDF토큰1차이·일반개선율보장아님). 원문읽기905→149·승인상태25그대로, 전체카드/채점/출처바인딩 동일. 승인38/이력114/원파일321·골드불변/미확정37·자동차단2 유지. 일반403(신규경계6포함)·실제모델진단1·Q01–Q15실자료+모델대역사전1통과, CPU/CUDA빌드경고오류0·런처CheckOnly. 추가테스트카운터오류1실패후수정통과·실패TRX보존. 전체실모델15/Phi평가없음. 산출물 Data/verification/document-validation-batch/20261118. 모델전체자산해시 약5~6초/원문149회는후속대상, 이번유지. 사내자료로컬만·Git작업없음.


## 2026-11-18 완료 — 질문 단위 모델 SHA 검증 재사용

[Model-validation-scope-20261118.md](Model-validation-scope-20261118.md). Windows 질문 범위에서 manifest/모델 전체자산을 FileShare.Read로 잠그고 최초기존전체SHA검사1회·후속2회재사용. 질문종료해제·다음질문전체재검사/동시질문분리·Qwen/Phi별도·비Windows기존호출별검사. 같은Q14 실제Qwen GPU첫21.23→17.61초/반복16.99→13.08초/CPU40.20→36.81초(각1회), 검증5.59→1.81초. 입력출력토큰/전체카드/인용/채점/출처바인딩동일·GPU6실제Cuda/대체0. 일반411(신규8포함)·모델자산합성12·실제진단1통과, 초기계측병렬오염5실패후테스트격리해결/실패TRX보존. CPU/CUDA빌드경고오류0·CUDA실행배포반영/CheckOnly38확인. 승인38/이력114/원파일321·골드/미확정37·자동차단2유지·원문149/승인조회25그대로. 전체15/Phi실제평가미실행. Data/verification/model-validation-scope/20261118. 사내자료로컬만·새라이브러리/프로젝트/승인/Git작업없음.


## 2026-11-18 완료 — 2번 근거 검증 원문 중복 읽기 감소

[Evidence-document-batch-20261118.md](Evidence-document-batch-20261118.md). EvidenceValidator Validate/Revalidate 작업별 DocumentValidationBatch 공유·끝에 원문전체스냅샷재검증, 개별근거/승인세대검사 유지·작업간캐시없음. 같은Q14 Qwen 원문149→96회, 승인조회25/모델SHA1+재사용2 유지. GPU첫17.61→17.04초/반복13.08→12.88초/CPU36.81→36.70초(단회·작은차이·CPU RDF토큰1차이·유의한개선주장없음). 전체카드/인용/점수/바인딩동일. 관련21·일반421(신규10포함)·실제모델진단1·Q01–Q15실자료+모델대역사전1통과/실패0, CPU/CUDA빌드경고오류0·실행배포반영/CheckOnly38. 승인38/이력114/원파일321·골드/청킹/미확정37·자동차단2보존. 전체15/Phi실제평가미실행·3번승인상태/그래프최적화미착수. Data/verification/evidence-document-batch/20261118. 사내자료로컬만·Git작업없음.


## 2026-11-18 완료 — 3번 승인 상태·그래프 검증 재사용

[Approval-graph-validation-20261118.md](Approval-graph-validation-20261118.md). 운영RdfApprovalPersistence1파일변경: 네파일실제바이트/SHA·세대매번검사, 동일지문에서이력/비교용그래프검증결과만재사용·최신지문1개/새DTO반환·Commit/오류시무효화, Reconcile원문/후보실시간검사유지. 같은Q14 Qwen GPU첫17.04→16.59초/반복12.88→11.96초/CPU36.70→35.62초(각1회·CPU RDF토큰1차이). 승인파일확인31회유지/검증재사용31회·승인조회25/원문96유지. 시작전사전검사전체0.943초/전체그래프검증3회, 측정은그래프지문준비상태이며콜드첫질문아님. 카드/인용/점수/바인딩동일. 신규12·일반433·실제진단1·15문항실자료모델대역사전1통과/실패0, CPU/CUDA빌드경고오류0·실행배포반영. 승인38/이력114/원파일321·골드/미확정37·자동차단2유지. 조회용그래프/답변캐시·전체15/Phi실제평가·4/5번미진행. Data/verification/approval-graph-validation/20261118. 사내자료로컬만·Git작업없음.


## 2026-11-18 완료 — 4번 RDF 조항 의도 추출 호출 감소

[Rdf-intent-routing-20261118.md](Rdf-intent-routing-20261118.md). NoExplicitArticle→기존문서전체조회/SingleExplicitArticle→C#허용번호·유일조항검증/복수상이번호→기존LLM+JSON검증유지, RdfIntentStrategy기록. 운영Orchestrator/QueryModels2파일변경·Rule선택/청킹/정답/인용유지. Q14호출3→2, GPU첫16.59→15.57초/반복11.96→10.99초/CPU35.62→28.55초(단회·승인사전검사상태), 전체카드/조회/채점불변. 일반444(신규11포함)·실제Q14진단1(6호출)·실제Qwen GPU15문항회귀1(30호출/대체0) 통과.15문항옛실제동일입력기준대비Claims/Facts/조회/바인딩/채점15/15동일·인용PDF19/RDF35/통합54전부유효·문구각1/10유지/평균9.764초. 옛전체15시간은1~3번이전이므로4번인과비교아님. 승인38/이력114/원파일321·골드/미확정37·자동차단2/Q01–05제외유지. CPU/CUDA빌드경고오류0·배포반영/CheckOnly. Phi실제/전체15CPU/5번미진행. Data/verification/rdf-intent-routing/20261118. 사내자료로컬만·Git작업없음.


## 2026-11-18 완료 — 5번 CPU 모델 재로딩 개선

[Cpu-model-retention-20261118.md](Cpu-model-retention-20261118.md). GenAiBackend retainCpuModel옵션+기본DI활성화, CPU/CUDA합쳐모델1개·키(descriptor/장치/threads), 생성/KV/JSON상태매호출신규. 키변경/백엔드오류/취소/Dispose시해제·검증지문없음/프로파일링은재사용안함. 같은Q14 CPU28.55→24.20초/모델로드4.97→2.61초, 추가CPU반복19.86초(이전짝측정없음); GPU반복10.99→11.13초로개선주장없음/각단회. 네질문8호출전체카드/인용/조회/점수/출력토큰동일. 실제Qwen/Phi합성native6(JSON교체/모델·스레드·장치전환/오류·취소/강제GPU99실패CPU대체)·일반445·실제Q14진단1통과/실패0. CPU/CUDA빌드경고오류0·실행배포반영/CheckOnly38. 승인38/이력114/원파일321·골드/미확정37·자동차단2유지. 전체15CPU/Phi사내PDF/장기메모리미검증. Data/verification/cpu-model-retention/20261118. 제안성능1~5반영완료·사내자료로컬만/Git작업없음.


## 2026-11-19 Qwen·Phi CPU 30건 회귀 평가

동일 PDF·Q01–Q15의 실제 CPU 평가를 완료했다. Qwen 평균 39.74 → 20.85초, Phi 70.90 → 39.01초였고 모델 호출은 각각 45 → 30회였다. 인용·원문 및 출처 오류 0건, 엄격 문구 점수는 세 카드 각각 1/10을 유지했다. Phi Q06의 RDF·통합 인용 및 사실 요약은 순서만 달라졌다. Q14 조건부 결론, 미확정 사항, 자동 적용 금지와 원 승인 321개 파일을 확인했다. CPU Release 빌드 경고·오류 0, 실제 30건 통합 테스트 1개 통과. 과거 기준선 대비 수치에는 성능 개선 1~5번과 실행 시점 차이가 포함된다. [보고서](Cpu-full-regression-20261119.md)



## 2026-11-19 Qwen·Phi GPU 30건 회귀 평가

직전 동일 PDF·Q01–Q15 CPU 평가와 비교했다. Qwen 평균 20.85 → 9.92초, Phi 39.01 → 35.82초였다. 실제 질의 60회 호출 모두 CUDA, CPU 대체 0회였다. 별도 합성 진단에서 두 모델의 CUDA 행렬 연산을 확인했다. 30건의 세 답변 카드, 인용·출처·채점 결과가 모두 일치했고 오류는 0건이었다. 기존 엄격 문구 점수 각 1/10, 미확정 사항·자동 적용 금지와 승인 자료 321개 파일을 보존했다. CUDA Release 경고·오류 0, 실제 30건 통합 및 합성 CUDA 진단 통과. [보고서](Gpu-full-regression-20261119.md)



## 2026-11-19 Phi GPU 지연 진단

Q09·Q13·Q15의 기존 지연은 주로 입력 처리에서 발생했다. 실제 Q13 프로파일에서 CUDA 행렬곱·CPU attention·복사를 확인했다. Qwen 뒤 Phi로 바꾸면 별도 세 문항 실행에서 입력 처리가 늘었지만 과거 지연 전체의 원인은 확정하지 못했다. 동일 PDF·Q01–Q15의 기본/메모리 후보/8스레드 실제 CUDA 평균은 13.87/14.16/15.76초였고 세 설정의 답변·인용·점수는 같았다. 개선을 확인하지 못해 실험 설정은 운영에 적용하지 않았다. CPU·CUDA 빌드와 일반 회귀 445개, 실측 테스트 6개가 통과했다. [보고서](Phi-gpu-performance-20261119.md)



## 2026-11-19 Phi GPU 프로세스 전환 검증

Q09·Q13·Q15를 세 차례 짝지어 비교했다. 새 프로세스의 첫 질문 중앙값은 29.61→18.92초, 입력 처리 14.87→2.53초였다. 같은 프로세스의 전환 중 VRAM 최저 표본은 2,521~2,608MiB, 새 프로세스의 전환 전은 406~460MiB였다. 동일 PDF·Q01–Q15 전체에서 평균 40.16→14.34초, 15/15 빨랐고 Phi 60회 모두 CUDA, CPU 대체·인용·출처 오류 0이었다. Q02 순서/안내만 달랐고 근거·점수와 미확정·자동 적용 금지 보존. CUDA Release 경고·오류 0, 테스트 12개 통과. 운영 코드 지문 동일. [보고서](Phi-gpu-process-switch-20261119.md)

