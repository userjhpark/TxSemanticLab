"""Prepare local Q01-Q15 DRAFTS and independent PDF text/page audit. No network, no human approval.
Never prints source text. Generated private files belong in ignored Data only.
"""
import argparse
import hashlib
import json
import re
import zipfile
from pathlib import Path
import pdfplumber

p = argparse.ArgumentParser()
p.add_argument('pdf', type=Path)
p.add_argument('output', type=Path)
p.add_argument('--body-start', type=int, default=10)
p.add_argument('--workbook', type=Path, help='Read-only supplied Q01-Q15 workbook; preserve its questions and review status')
a = p.parse_args()
if 'Data' not in a.output.parts or str(a.output).startswith('\\\\'):
    p.error('Use a local ignored Data directory')
if a.output.exists():
    p.error('Preserve existing expectations; choose a new output file')
articles = {}
current = None
with pdfplumber.open(a.pdf) as pdf:
    for page_no, page in enumerate(pdf.pages, 1):
        if page_no < a.body_start:
            continue
        text = page.crop((0, 100, page.width, page.height - 35)).extract_text() or ''
        for line in text.splitlines():
            match = re.match(r'^제\s*(\d+)\s*조(?:\s*의\s*(\d+))?\s*[(（]', line)
            if match:
                current = int(match[1]) if not match[2] else None
                if current in articles:  # supplements are not the body article
                    current = None
                if current is not None:
                    articles[current] = {'text': [], 'pages': []}
            elif re.match(r'^제\s*\d+\s*장\s|^부\s*칙\s*$', line):
                current = None
            if current is not None:
                articles[current]['text'].append(line)
                if page_no not in articles[current]['pages']:
                    articles[current]['pages'].append(page_no)

# These are new drafts, not a recovered or previously approved Q01-Q15 list.
drafts = [
    (50, '제50조에서 부모 사망 시 경조휴가 일수와 신청·유급 조건은 무엇인가요?', '부모 사망'),
    (50, '제50조에서 본인 결혼 시 경조휴가는 어떻게 정하나요?', '본인 결혼'),
    (50, '제50조에서 배우자 출산 시 경조휴가 조건은 무엇인가요?', '배우자 출산'),
    (50, '제50조의 경조휴가에서 평일 계산은 어떻게 하나요?', '경조휴가 평일'),
    (45, '제45조의 연차유급휴가 부여 조건은 무엇인가요?', '연차유급휴가'),
    (45, '제45조에서 1년 미만 근로자의 연차유급휴가는 어떻게 정하나요?', '연차유급휴가 1년'),
    (45, '제45조에서 장기 근속자의 연차유급휴가 가산 기준은 무엇인가요?', '연차유급휴가 가산'),
    (45, '제45조에서 연차유급휴가 사용과 소멸은 어떻게 정하나요?', '연차유급휴가 사용'),
    (58, '제58조의 육아휴직 대상과 자녀 연령 조건은 무엇인가요?', '육아휴직'),
    (58, '제58조의 육아휴직 기간은 어떻게 정하나요?', '육아휴직 기간'),
    (58, '제58조에서 6개월 미만 근로자의 육아휴직은 어떻게 정하나요?', '육아휴직 6개월'),
    (58, '제58조의 육아휴직 복귀와 처우는 어떻게 정하나요?', '육아휴직 복귀'),
    (1, '제1조의 내용은 무엇인가요?', '목적'),
    (2, '제2조의 내용은 무엇인가요?', '적용'),
    (None, '존재하지않는양자통근수당XYZ의 지급 기준은 무엇인가요?', '존재하지않는양자통근수당XYZ'),
]
cases = []
for i, (number, question, query) in enumerate(drafts, 1):
    reference = articles.get(number, {'text': [], 'pages': []})
    if number is not None and not reference['text']:
        raise ValueError('Required reference article absent')
    cases.append(dict(Id=f'Q{i:02}', Question=question, SearchQuery=query,
        RelevantArticles=[] if number is None else [number], ExpectedAnswerable=number is not None,
        ReviewStatus='PendingHumanReview', Reviewer='',
        ReviewNote='Independent pdfplumber text/page comparison only; not visual/human confirmation. Question applicability, conditions, numbers and absence require human review.',
        Facts=[], IndependentSourceText='\n'.join(reference['text']), PhysicalPages=reference['pages']))
suite = dict(SchemaVersion=1, FileSha256=hashlib.sha256(a.pdf.read_bytes()).hexdigest(),
    QuestionSetOrigin='New draft Q01-Q15; original numbered question set not available in supplied files or linked design thread.',
    SourceAuditMethod='Local pdfplumber cropped physical-page text; separate from production PdfPig. Text extraction cannot establish visual/semantic correctness. All answers pending human review.', Cases=cases)
if a.workbook:
    import openpyxl
    workbook_hash = hashlib.sha256(a.workbook.read_bytes()).hexdigest()
    book = openpyxl.load_workbook(a.workbook, read_only=True, data_only=True)
    sheet = book['질문세트']
    supplied = list(sheet.values)
    if supplied[4][0] != '질문 ID' or supplied[4][4] != '평가 질문' or supplied[4][8] != '정답 검증 상태':
        raise ValueError('Unexpected workbook columns; do not guess the mapping')
    probes = ['부모 사망', '배우자 부모', '결혼', '자녀 결혼', '사망 경조휴가', '출근율 연차', '1년 미만', '출근율',
              '연차휴가', '업무상 부상', '육아휴직', '육아휴직', '육아휴직 기간', '육아휴직', '육아휴직 복귀']
    cases = []
    mapping_audit = []
    for i, row in enumerate(supplied[5:], 1):
        if not row[0]:
            continue
        if row[0] != f'Q{i:02}':
            raise ValueError('Question ID order differs; explicit mapping required')
        number = int(re.search(r'\d+', str(row[1]))[0])
        reference = articles[number]
        required = [t.strip() for t in re.split(r'[,;·\n]', str(row[7] or '')) if t.strip()]
        notice = str(row[9] or '')
        secondary = '그룹웨어' in notice or '공지' in notice
        confirmed = row[8] == '검증 완료'
        c = dict(Id=row[0], Question=str(row[4]), SearchQuery=probes[i-1], RelevantArticles=[number], ExpectedAnswerable=True,
            ReviewStatus='Confirmed' if confirmed else 'PendingHumanReview', Reviewer=f'User-supplied workbook 질문세트!I{i+5}' if confirmed else '',
            ReviewNote='Supplied review status preserved. PDF revision is primary by explicit user instruction; secondary notice is separate. Required-element literal matching is a proxy, not human semantic grading.',
            Facts=[dict(Alternatives=[t]) for t in required], IndependentSourceText='\n'.join(reference['text']), PhysicalPages=reference['pages'],
            AccuracyEligible=confirmed and not secondary,
            AccuracyExclusionReason='Secondary notice change memo: PDF-specific expected answer needs separate confirmation' if secondary else '' if confirmed else 'Supplied expected answer is pending review',
            SuppliedExpectedAnswer=str(row[5] or ''), SuppliedRequiredElements=str(row[7] or ''), SuppliedReviewStatus=str(row[8] or ''), SecondarySourceNote=notice)
        cases.append(c)
        normalize = lambda s: re.sub(r'\s+', '', s)
        mapping_audit.append(dict(Id=c['Id'], WorkbookRow=i+5, RawReviewStatus=row[8], PrimaryBasis='Provided PDF revision',
            SecondaryNoticeMemo=secondary, AccuracyEligible=c['AccuracyEligible'], RequiredElementCount=len(required),
            RequiredElementsVerbatimInPdf=sum(normalize(t) in normalize(c['IndependentSourceText']) for t in required),
            QuestionSha256=hashlib.sha256(c['Question'].encode()).hexdigest(), ExpectedAnswerDraft=c['SuppliedExpectedAnswer'],
            SourceReference=str(row[6] or ''), SourceNote=notice, PrivateDataLocalOnly=True))
    book.close()
    if len(cases) != 15 or hashlib.sha256(a.workbook.read_bytes()).hexdigest() != workbook_hash:
        raise ValueError('Workbook changed or Q01-Q15 incomplete')
    suite.update(Cases=cases, QuestionSetOrigin=f'Supplied workbook; SHA256={workbook_hash}; sheet=질문세트; rows=6:20; original E questions unchanged',
        SourceAuditMethod='Local independent pdfplumber text/pages; supplied I review status preserved. User chose original PDF as primary; notice memo cases excluded until PDF-specific gold is confirmed. H required-element literal scoring is a technical proxy.')
    a.output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(a.workbook) as archive:
        images = [n for n in archive.namelist() if n.startswith('xl/media/') and not n.endswith('/')]
        for name in images:
            (a.output.parent / ('supplied-notice-' + Path(name).name)).write_bytes(archive.read(name))
    audit = dict(WorkbookSha256=workbook_hash, WorkbookUnchanged=True, QuestionCount=15, RawConfirmed=sum(c['ReviewStatus']=='Confirmed' for c in cases),
        AccuracyEligible=sum(c['AccuracyEligible'] for c in cases), PrimaryBasis='PDF per user instruction',
        EmbeddedImages=len(images), EmbeddedNoticeOcrVerified=False, Rows=mapping_audit)
    (a.output.parent / 'workbook-source-audit.json').write_text(json.dumps(audit, ensure_ascii=False, indent=2), encoding='utf-8')
a.output.parent.mkdir(parents=True, exist_ok=True)
a.output.write_text(json.dumps(suite, ensure_ascii=False, indent=2), encoding='utf-8')
print(f'Saved {len(cases)} local cases; confirmed={sum(c["ReviewStatus"]=="Confirmed" for c in cases)}; no source text printed.')
