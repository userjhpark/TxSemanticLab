"""Local-only HTML review board; private rule content is supplied under Data, never in this tool."""
import argparse
import hashlib
import html
import json
import re
from pathlib import Path

def render(bundle, verification):
    esc = lambda value: html.escape(str(value), quote=True)
    sources = {s['ProvisionId']:s for s in bundle['Sources']}
    model_limit = bundle['ModelLimit']
    if bundle.get('CandidateRevision',1) >= 2:
        model_limit = '상세 조건·효과·적용 관계와 JSON·TTL·스키마·원문 해시를 포함하는 승인 계약 v2를 지원합니다. 이 화면은 원문 대조용이며 실제 RDF 승인은 하지 않았습니다. 조건·날짜 계산 엔진은 별도입니다.'
    pages = sorted({p for source in bundle['Sources'] for p in range(source['PageStart'], source['PageEnd']+1)})
    page_links = ' · '.join(f'<a href="source.pdf#page={p}">원본 PDF {p}쪽</a>' for p in pages)
    page_gallery = '<details class="pages"><summary>원본 화면 펼치기</summary>' + ''.join(f'<a href="pages/page-{p}.png"><img src="pages/page-{p}.png" alt="PDF 물리 {p}쪽"></a>' for p in pages) + '</details>'
    cards = []
    for rule in bundle['Rules']:
        excerpts = []
        for position, ref in enumerate(rule['SourceProvisionIds']):
            source = sources[ref]
            article = re.search(r'/article/(\d+)', ref)
            paragraph = re.search(r'/paragraph/(\d+)', ref)
            item = re.search(r'/item/(\d+)', ref)
            label = (f"제{article[1]}조" if article else ref) + (f" 제{paragraph[1]}항" if paragraph else '') + (f" 제{item[1]}호" if item else '')
            opened = ' open' if position == 0 else ''
            excerpts.append(f"<details{opened}><summary>{esc(label)} · {source['PageStart']}–{source['PageEnd']}쪽</summary><pre>{esc(source['Content'])}</pre><details><summary>출처 식별정보</summary><small>{esc(ref)}<br>SHA: {esc(source['ContentHash'])}</small></details></details>")
        structured = ''
        if 'StructuredRule' in rule:
            data = rule['StructuredRule']
            labels = {'Grant':'부여', 'Required':'필수 조건·의무', 'Principle':'원칙', 'PermittedChoice':'선택 가능', 'MandatoryStart':'예외 시 다음 날 시작'}
            condition_rows = ''.join('<tr><td>'+esc('필수 (모두)' if c['Kind']=='RequiredCondition' else '대안 (하나 선택)')+'</td><td>'+esc(c['Label'])+'</td><td>'+esc(', '.join(c['SourceBindingIds']))+'</td></tr>' for c in data['Conditions'])
            spans = ''.join('<details><summary>'+esc(b['BindingId'])+' · 정확한 원문 구간</summary><pre>'+esc(b['Quote'])+'</pre></details>' for b in data['SourceBindings'])
            relation_labels = {'RequiresRuleIds':'함께 필요한 Rule', 'AppliesToRuleIds':'적용 대상 Rule', 'OverridesRuleIds':'선택 범위를 제한하는 예외 관계 (실행 아님)'}
            relations = ''.join('<p><b>'+label+'</b> '+(' / '.join('<a href="#'+esc(x)+'">'+esc(x)+'</a>' for x in data[key]) or '없음')+'</p>' for key,label in relation_labels.items())
            qualification_cards = ''
            for q in data.get('EffectQualifications', []):
                trigger = '다음 날 개시를 선택한 경우' if q['Trigger']=='SelectedStartOffsetDays' else '해당 특수 Rule의 조건을 충족한 경우'
                qualification_cards += '<p><b>발생일 포함 원칙의 적용 조정:</b> '+esc(trigger)+' → 발생일 포함을 강제하지 않음. 연속 사용 원칙 유지.<br>적용 Rule: '+esc(', '.join(q['AppliesToRuleIds']))+'<br>연결: <a href="#'+esc(q['QualifyingRuleId'])+'">'+esc(q['QualifyingRuleId'])+'</a> · 원문 연결: '+esc(', '.join(q['SourceBindingIds']))+'</p>'
            if qualification_cards:
                qualification_cards = '<h3>일반 원칙과 특수 개시의 관계</h3><p>효과에 표시된 true 값은 원칙 범위의 선언이며 모든 경우에 강제하는 계산 조건이 아닙니다.</p>'+qualification_cards
            structured = '<h3>구조화한 검토 후보</h3><p><b>강도:</b> '+esc(labels[data['Modality']])+' · '+esc(data['RuleType'])+'</p><table><tr><th>조건 관계</th><th>내용</th><th>인용 연결</th></tr>'+condition_rows+'</table>'+relations+'<p><b>효과의 원문 연결:</b> '+esc(', '.join(data['EffectSourceBindingIds']))+'</p>'+qualification_cards+spans
        if 'StructuredRule' in rule and 'ReviewAnnotations' in rule['StructuredRule']:
            meta=rule['StructuredRule']['ReviewAnnotations']
            statements=''.join('<li>'+esc(x)+'</li>' for x in meta['InterpretationStatements'])
            unresolved=''.join('<li>'+esc(x['Label'])+' · 미확정</li>' for x in meta['UnconfirmedItems'])
            structured+='<h3>원문 대조 확인 의견 반영 (RDF 승인 아님)</h3><ul>'+statements+'</ul>'
            structured+='<h3>미확정으로 남긴 사항</h3>'+('<ul>'+unresolved+'</ul>' if unresolved else '<p>이 Rule에 별도로 기록한 미확정 항목 없음</p>')
            if meta['ApplicabilityUnconfirmed']:
                structured+='<p><b>적용 범위 미확정 — 자동 적용 금지.</b> 연결 Rule은 관련 원문 탐색용이며 적용 대상을 확정하지 않습니다.</p>'
        if 'StructuredRule' in rule and 'AnnualSemantics' in rule['StructuredRule']:
            meta=rule['StructuredRule']['AnnualSemantics']
            role={'AttendanceAssessment':'출근율 산정기간','MonthlyAccrual':'월 개근에 따른 부여 단위','SeniorityIncrementCycle':'근속 가산 산정 주기','LeaveExercise':'휴가 사용기한'}
            anchor={'AssessmentPeriodToConfirm':'실제 산정기간 추가 확인','AccrualMonthToConfirm':'실제 개근월 추가 확인','AfterFirstServiceYear':'최초 1년을 초과한 계속 근로기간','ExercisePeriodToConfirm':'실제 사용기간 기산점 추가 확인','FirstServiceYearEnd':'처음 1년의 근무가 끝날 때까지'}
            day_roles={'BaseGrant':'기본 부여일수','PerCompleteMonthGrant':'한 개근월의 부여일수','SeniorityIncrement':'매 가산 주기에 추가하는 일수','TotalCap':'기본·가산 합계의 상한'}
            if meta['DayValueMeaning']!='None':structured+='<p><b>일수 값의 의미:</b> '+esc(day_roles[meta['DayValueMeaning']])+'</p>'
            period_rows=''.join('<tr><td>'+esc(role[p['Role']])+'</td><td>'+esc(str(p['Amount'])+('년' if p['Unit']=='Year' else '개월') if p['Kind']=='Duration' else '종료 시점 기준')+'</td><td>'+esc(anchor[p['Anchor']])+'</td></tr>' for p in meta['Periods'])
            if period_rows:structured+='<h3>기간의 의미</h3><table><tr><th>용도</th><th>기간/종료 기준</th><th>기준점</th></tr>'+period_rows+'</table>'
            if meta['EntitlementGroup']:structured+='<p><b>월 개근 두 대상의 관계:</b> 어느 하나 이상 해당하면 되는 같은 급부입니다. 둘 다 해당해도 같은 직원·같은 개근월에 한 번만 부여합니다.</p>'
            aspects={'TotalGrantedDays':'기본·가산을 포함한 총일수','RequestedTime':'휴가 사용 시기','AttendanceAssessment':'출근율 산정','MonthlyCompleteness':'월 개근 산정','ExerciseWindow':'휴가 사용기한','Expiry':'기한 경과에 따른 소멸 여부'}
            treatments={'AddToBaseGrant':'기본 휴가에 가산','LimitTotalIncludingAddition':'가산 포함 합계에 상한 적용','MayChangeWhenConditionsSatisfied':'조건이 맞으면 시기 변경 가능','CountPeriodAsAttendance':'해당 기간을 출근으로 봄','UseFirstServiceYearEnd':'처음 1년 근무 종료까지의 사용기한 적용','DoNotExpireWhenConditionsSatisfied':'조건이 맞으면 기한 경과만으로 소멸시키지 않음'}
            scope_rows=''.join('<tr><td><a href="#'+esc(x['TargetRuleId'])+'">'+esc(x['TargetRuleId'])+'</a></td><td>'+esc(aspects[x['TargetAspect']])+'</td><td>'+esc(treatments[x['Treatment']])+'</td></tr>' for x in meta['ScopedRelations'])
            if scope_rows:structured+='<h3>조건을 확인한 뒤 바꾸는 부분</h3><p>Rule 전체를 없애는 관계가 아니며 실제 적용 여부를 자동 판정하지 않습니다.</p><table><tr><th>대상 Rule</th><th>적용/조정할 부분</th><th>효과</th></tr>'+scope_rows+'</table>'
        checks = ''.join(f"<li>{esc(c)}</li>" for c in rule['HumanChecks'])
        cards.append(f"""<article id="{esc(rule['RuleId'])}"><header><h2>{esc(rule['Title'])}</h2><span>Pending · 미승인</span></header>
        <div class="columns"><section><h3>대조할 원문</h3>{''.join(excerpts)}<p>{page_links}</p></section>
        <section><h3>후보 핵심</h3><p>{esc(rule['Summary'])}</p><p><b>조건</b> {esc(' / '.join(rule['Conditions']))}</p>
        <pre>{esc(json.dumps(rule['Result'], ensure_ascii=False, indent=2))}</pre>{structured}<p><b>연결 규칙</b> {esc(', '.join(rule['LinkedRuleIds']))}</p><ul>{checks}</ul>
        <label><input type="checkbox" data-reviewed="{esc(rule['RuleId'])}"> 원문 대조 완료 (승인 아님)</label>
        <textarea data-note="{esc(rule['RuleId'])}" placeholder="수정할 문구·누락 조건·질문을 기록하세요"></textarea></section></div></article>""")
    package_identity = json.dumps({'datasetId':bundle['DatasetId'], 'snapshotId':bundle['SnapshotId'], 'pdfSha256':bundle['PdfSha256'], 'reviewFiles':bundle.get('ReviewFileHashes',{})}, ensure_ascii=True).replace('<', '\\u003c')
    structured_links = '<p><a href="candidate-facts.ttl">미승인 구조화 TTL</a> · <a href="schema.ttl">검토용 스키마</a> · <a href="structured-verification.json">조건·출처·격리 검증</a></p>' if any('StructuredRule' in r for r in bundle['Rules']) else ''
    if bundle.get('CandidateRevision',1) >= 2:
        structured_links += '<p><a href="structured-candidates.json">상세 후보 JSON</a> · <a href="applicability-verification.json">적용 관계 검증</a></p>'
    related = ''.join(f"<details><summary>관련 제{x['Article']}조 · {x['PageStart']}–{x['PageEnd']}쪽 (이번 후보 승인 대상 아님)</summary><pre>{esc(x['Text'])}</pre></details>" for x in bundle['RelatedContext'])
    return """<!doctype html><html lang="ko"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' file: data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'; connect-src 'none'; base-uri 'none'; form-action 'none'">
    <title>RDF 후보 원문 대조</title><style>
    body{font:16px/1.65 'Malgun Gothic',sans-serif;background:#eef2f6;color:#172435;margin:0}main{max-width:1450px;margin:auto;padding:24px}
    h1{margin:0}h2{font-size:19px;margin:0}h3{font-size:16px}header{display:flex;justify-content:space-between;gap:16px}header span{color:#8b5100}
    .notice,article,.pages{background:white;border:1px solid #d6dee8;border-radius:10px;padding:22px;margin:18px 0}
    table{border-collapse:collapse;width:100%;font-size:14px}th,td{border:1px solid #d6dee8;padding:7px;text-align:left;overflow-wrap:anywhere}.notice{border-left:5px solid #be790e}.columns{display:grid;grid-template-columns:1fr 1fr;gap:24px}section{min-width:0}
    pre{white-space:pre-wrap;overflow-wrap:anywhere;font:14px/1.7 'Malgun Gothic',sans-serif;background:#f5f7fa;padding:12px}small{overflow-wrap:anywhere}
    textarea{display:block;width:96%;min-height:80px;margin-top:12px;font:inherit}summary{cursor:pointer}button{padding:10px 16px;font:inherit;cursor:pointer}
    .pages img{width:49%;vertical-align:top;border:1px solid #ddd}a{color:#1d5fa9}@media(max-width:900px){.columns{grid-template-columns:1fr}.pages img{width:100%}}
    </style><main><h1>""" + esc(bundle.get("Title", "RDF 후보 검토")) + """</h1>""" + f"""
    <div class="notice"><b>후보 {len(bundle['Rules'])}개 · 승인 {verification.get('ApprovedRules','미검증')}개</b>
    <p>{esc(bundle['Approval'])}</p><p>{esc(bundle['NoticeDifference'])}</p><p>{esc(model_limit)}</p>
    <p>후보 버전 {bundle.get('CandidateRevision',1)} · 미승인</p><p>청크 {bundle['ChunkCount']}개 유지 · 스냅샷 {esc(bundle['SnapshotId'])}<br>PDF SHA: {esc(bundle['PdfSha256'])}</p>
    {structured_links}<p>이 페이지의 메모는 승인 저장소를 변경하지 않습니다. 저장 버튼으로 내려받아 로컬에 보관하세요.</p>
    <nav aria-label="Rule 목록">{' · '.join('<a href="#'+esc(x['RuleId'])+'">'+esc(x['Title'])+'</a>' for x in bundle['Rules'])}</nav><label>검토자 <input id="reviewer" placeholder="이름/식별자"></label> <button id="save">검토 메모 JSON 저장</button>
    <p><a href="candidates.json">기존 승인 계약용 후보 JSON</a> · <a href="review-package.json">조건·관계 제안 전체</a> · <a href="verification.json">미승인 조회 제외 검증</a></p></div>
    {page_gallery}
    {''.join(cards)}<h2>관련 조항 — 적용 관계는 별도 확인</h2>{related}
    <script>
    document.getElementById('save').onclick=()=>{{
      const notes=[...document.querySelectorAll('[data-note]')].map(e=>({{ruleId:e.dataset.note,note:e.value,
        sourceCompared:document.querySelector('[data-reviewed="'+e.dataset.note+'"]').checked}}));
      const output={{reviewer:document.getElementById('reviewer').value,at:new Date().toISOString(),approvalPerformed:false,package:{package_identity},notes}};
      const url=URL.createObjectURL(new Blob([JSON.stringify(output,null,2)],{{type:'application/json'}}));
      const a=document.createElement('a');a.href=url;a.download='rdf-human-review-notes.json';a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
    }};
    </script></main></html>"""

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--package',type=Path,required=True)
    args=p.parse_args()
    root=args.package.resolve()
    if not root.is_relative_to(Path('Data').resolve()): p.error('Use a private local Data package')
    read=lambda name:json.loads((root/name).read_text(encoding='utf-8-sig'))
    bundle=read('review-package.json')
    verification=read('verification.json')
    if verification['ApprovedRules']!=0 or verification['PendingRules']!=len(bundle['Rules']):p.error('Review preparation must remain pending')
    bundle['ReviewFileHashes'] = {name:hashlib.sha256((root/name).read_bytes()).hexdigest() for name in ['review-package.json','candidates.json','candidate-facts.ttl','schema.ttl','structured-candidates.json','source-snapshot.json','source.pdf'] if (root/name).is_file()}
    (root/'index.html').write_text(render(bundle,verification),encoding='utf-8')
    print(json.dumps({'Rules':len(bundle['Rules']),'Approved':0,'Html':str(root/'index.html')}))

if __name__=='__main__':main()
