# ROOT 전환 완료 — 2026-11-12

활성 ROOT는 `E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab`이다.
이후 소스 수정·빌드·실행·로컬 평가 작업은 이 폴더에서 수행한다.
이전 C: ChatGPT 프로젝트 미러는 보존용이다. 원본 동기화 참조 파일은 수정하거나 삭제하지 않았다.

## 현재 구성

```text
TxSemanticLab/
  TxSemanticLab.slnx       기존 Visual Studio 솔루션, 새 프로젝트 경로로 갱신
  TxSemanticLab.sln        명시적 CLI 빌드/테스트용 솔루션
  AGENTS.md, PLANS.md      기존 지침/설계 기준 보존, 최신 ROOT와 상태 안내 추가
  Directory.Build.props
  src/                    Core, App.Base, App.Win
  tests/                  Test.Win
  docs/                   구현 현황·실험 결과·다음 작업 인계
  tools/                  실행·준비·평가 도구
  sources/                읽기 전용·비공개 원본 참조
  Models/                 로컬 Qwen/Phi 모델
  Data/                   시연 자료·평가 기록·이전 ROOT 백업
```

기존 E: Git 이력·원격 설정·LICENSE·.gitattributes는 유지했다. 자동 stage·commit·push는 하지 않았다.
기존 네 프로젝트 폴더와 루트 파일, 미저장 변경의 상태/차이 기록은 다음 위치에 보존했다.

`Data/migration/20261112-164625/previous-root/`

상위 migration 폴더에 previous-git-status.txt, previous-working-diff.patch, 복사 로그와 migration.json도 있다.
Git에서 기존 루트 프로젝트 경로는 삭제, src/tests 경로는 추가로 보인다. 파일은 위 백업과 기존 Git 이력에 남아 있다.

## 전환·검증 결과

- 소스·테스트·문서·도구·사내 참조·데이터·모델 4,287개 파일을 복사하고 SHA로 대조했다.
- 이전 bin/obj는 복사하지 않고 새 ROOT에서 복원·빌드했다. 기존 테스트 결과 기록은 보존했다.
- 실행 포인터/시연 정보23개를 E:로 갱신했고, 시연본 Models 연결4개도 `E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab\Models`를 가리킨다.
- 과거 평가 원본 JSON·질문·정답·참조·해시 기록은 보존했다. 당시 C: 절대경로가 남은 원본 기록을 현재 실행 경로로 오해하지 않는다.
  변경한 실행 포인터의 원본은 migration 폴더의 original-pointers에 있다. 새 실행은 E:를 기록한다.
- CPU/GPU Release와 GPU Debug 빌드: 각각 경고0·오류0.
- 일반 회귀201개 통과: `tests/TxSemanticLab.Test.Win/TestResults/root-migration-regression.trx`.
- 실제 GPU 모델 재사용/교체·취소/CPU전환·GPU 실패 시 CPU 대체·PDFium 원문 탐색3개 통과:
  `tests/TxSemanticLab.Test.Win/TestResults/root-migration-native.trx`.
  탐색 검증의 승인 그래프는 테스트용이며 실제 사내 RDF 승인과 구분한다.
- CPU/GPU 실행 스크립트의 준비 확인 모두 성공했다. 이전 C: 모델 폴더에 연결된 시연본은 없다.
- 평가 도구의 경로 이식성 확인은 E:의 동일 보고서를 자기 자신과 비교한 읽기 검증이다.
  709청크를 읽었으며 신규 Q01–Q15 성능 평가를 실행한 것은 아니다. 결과는 migration/path-portability에 있다.
- sources/Data/Models는 Git 제외 대상이며 이들 경로의 추적 파일이 없는지도 확인한다. 사내 자료를 외부로 전송하지 않았다.

## 확인·실행

Visual Studio에서 `TxSemanticLab.slnx`를 열고 App.Win을 시작 프로젝트로 선택한다.
추가한 `TxSemanticLab Local` 실행 프로필은 E: ROOT를 작업 폴더로 사용하고 최신 시연 자료를 연다.
기존 Visual Studio가 이전 경로를 잡고 있다면 솔루션을 닫았다가 다시 연다.

PowerShell:

```powershell
cd 'E:\DevSpace\Myspace_2025v1\MyProjects\TxSemanticLab'
.\tools\Start-LocalDemo.ps1 -CheckOnly
.\tools\Start-LocalDemo.ps1
# CPU 전용 실행
.\tools\Start-LocalDemo.ps1 -Cpu
```

GPU 확인은 CUDA 실행 파일에서 Qwen/GPU 우선을 선택하고 실제 장치 표시를 확인한다.
시연 기본 설정은 CPU다. 최초 질문은 모델/문법 초기 준비 시간을 포함한다.

빌드할 때 솔루션 파일을 명시한다. 루트에 sln과 slnx가 함께 있기 때문에 bare `dotnet build`를 사용하지 않는다.

```powershell
dotnet build TxSemanticLab.sln -c Release
dotnet build TxSemanticLab.sln -c Release -p:TxSemanticLabUseCuda=true
```

PDF 청킹은 유지한다. 단순 RAG와 RDF/RDFS/OWL의 품질 차이를 검증하는 연구 방향, 미확정 정답·공지 차이 제외·승인 RDF0을 유지한다.
RDF 방식의 우수성을 이미 실증한 것으로 표현하지 않는다. 현재 구현 현황과 수치는 Implementation-status.md와 최신 실험 보고서를 따른다.
