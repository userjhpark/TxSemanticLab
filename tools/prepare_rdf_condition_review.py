"""Prepare source-linked, unapproved RDF review packages from local private blueprints.
No model calls, network access, approval decisions, or production dataset writes.
"""
import annual_review_semantics
import parental_review_annotations
import argparse
import hashlib
import json
import re
import unicodedata
from pathlib import Path

NS = 'urn:txsemanticlab:review:condition:v1:'
RULE_TYPES = {'LeaveDaysRule', 'ApplicationRule', 'TimingPrincipleRule', 'StartChoiceRule', 'StartExceptionRule', 'AnnualLeaveRule', 'ParentalLeaveRule'}
EFFECT_FIELDS = {'Days', 'Unit', 'Paid', 'Window', 'Continuous', 'IncludeEventDay', 'StartOffsetDays', 'StartChoiceOffsetsDays', 'Action'}

def digest(data):
    return hashlib.sha256(data).hexdigest()

def content_hash(text):
    return digest(re.sub(r'\s+', ' ', unicodedata.normalize('NFC', text)).strip().encode('utf-8'))

def local_data(path):
    path = Path(path).resolve()
    if not path.is_relative_to(Path('Data').resolve()) or str(path).startswith('\\\\'):
        raise ValueError('Use local private Data paths only')
    return path

def validate_blueprint(document, blueprint):
    if blueprint['PdfSha256'] != document['FileSha256']:
        raise ValueError('PDF version mismatch')
    rules = blueprint['Rules']
    ids = [r['RuleId'] for r in rules]
    if not rules or len(ids) != len(set(ids)) or any(not re.fullmatch(r'[a-z0-9-]+', i) for i in ids):
        raise ValueError('Invalid or duplicate RuleId')
    if blueprint.get('CandidateRevision',1)>=3 and any(r['RuleType']=='AnnualLeaveRule' and not r.get('AnnualSemantics') for r in rules):
        raise ValueError('Annual candidate revision 3 requires complete period/effect annotations')
    chunks = {c['ProvisionId']: c for c in document['Chunks']}
    for r in rules:
        if r.get('Status', 'Pending') != 'Pending' or r.get('ApprovalDigest') is not None:
            raise ValueError('Review preparation cannot carry approval')
        if r['RuleType'] not in RULE_TYPES or r['Modality'] not in {'Grant', 'Required', 'Principle', 'PermittedChoice', 'MandatoryStart'}:
            raise ValueError('Unsupported review semantics')
        if set(r['Effect']) - EFFECT_FIELDS or not r['EffectSourceBindingIds']:
            raise ValueError('Unsupported or unsourced effect')
        bindings = {x['BindingId']: x for x in r['SourceBindings']}
        if len(bindings) != len(r['SourceBindings']) or not bindings:
            raise ValueError('Invalid source bindings')
        for binding in bindings.values():
            c = chunks[binding['ProvisionId']]
            if c['ArticleNo'] != blueprint['ArticleNo'] or content_hash(c['Content']) != c['ContentHash']:
                raise ValueError('Source article/hash mismatch')
            quote = binding['Quote']
            if not quote or quote not in c['Content']:
                raise ValueError('Quote is not an exact source span')
        if any(x not in bindings for x in r['EffectSourceBindingIds']):
            raise ValueError('Effect source missing')
        condition_ids = [c['ConditionId'] for c in r['Conditions']]
        if len(condition_ids) != len(set(condition_ids)):
            raise ValueError('Duplicate condition')
        for c in r['Conditions']:
            if not re.fullmatch(r'[a-z0-9-]+', c['ConditionId']) or c['Kind'] not in {'RequiredCondition', 'AlternativeCondition'}:
                raise ValueError('Invalid condition')
            if not c['SourceBindingIds'] or any(x not in bindings for x in c['SourceBindingIds']):
                raise ValueError('Condition source missing')
        for name in ['LinkedRuleIds', 'RequiresRuleIds', 'AppliesToRuleIds', 'OverridesRuleIds']:
            if any(x not in ids or x == r['RuleId'] for x in r[name]):
                raise ValueError('Invalid Rule relation')
        if any(c['Kind'] == 'AlternativeCondition' for c in r['Conditions']) and r.get('AlternativeSemantics') != 'OneOf':
            raise ValueError('Alternative choices must retain OneOf semantics')
    if blueprint.get('CandidateRevision',1)>=3 and any(r['RuleType']=='ParentalLeaveRule' and not r.get('ReviewAnnotations') for r in rules):
        raise ValueError('Parental revision 3 requires source-comparison annotations')
    parental_review_annotations.validate(rules)
    annual_review_semantics.validate(rules)
    validate_effect_qualifications(rules)
    return chunks

def validate_effect_qualifications(rules):
    by_id = {r['RuleId']: r for r in rules}
    for owner in rules:
        qualifiers = owner.get('EffectQualifications', [])
        semantics = owner.get('EffectSemantics', 'AsStated')
        if semantics not in {'AsStated', 'DefeasiblePrinciple'}:
            raise ValueError('Unknown effect semantics')
        if qualifiers and (owner['RuleType'] != 'TimingPrincipleRule' or owner['Modality'] != 'Principle' or semantics != 'DefeasiblePrinciple'):
            raise ValueError('Qualifications require an explicitly defeasible principle')
        ids = [q['QualificationId'] for q in qualifiers]
        if len(ids) != len(set(ids)):
            raise ValueError('Duplicate qualification')
        bindings = {b['BindingId'] for b in owner['SourceBindings']}
        for q in qualifiers:
            if not re.fullmatch(r'[a-z0-9-]+', q['QualificationId']):
                raise ValueError('Invalid qualification identifier')
            target = by_id.get(q['QualifyingRuleId'])
            if target is None or target is owner:
                raise ValueError('Unknown qualifying rule')
            if q['EffectProperty'] != 'IncludeEventDay' or owner['Effect'].get('IncludeEventDay') is not True:
                raise ValueError('Only event-day inclusion may be qualified')
            if q['Treatment'] != 'NotRequiredWhenTriggered' or q['Basis'] != 'HumanConfirmedInterpretation':
                raise ValueError('Unsupported qualification interpretation')
            if not q['SourceBindingIds'] or any(x not in bindings for x in q['SourceBindingIds']):
                raise ValueError('Qualification source missing')
            scope = q['AppliesToRuleIds']
            if not scope or len(scope) != len(set(scope)) or set(scope) != set(target['AppliesToRuleIds']) or not set(scope) <= set(owner['AppliesToRuleIds']):
                raise ValueError('Qualification scope must match the special rule and stay within the principle')
            if q['PreservedEffectProperties'] != ['Continuous'] or owner['Effect'].get('Continuous') is not True:
                raise ValueError('Continuity principle must be preserved')
            if q['Trigger'] == 'SelectedStartOffsetDays':
                if target['RuleType'] != 'StartChoiceRule' or type(q.get('StartOffsetDays')) is not int or q['StartOffsetDays'] != 1 or 1 not in target['Effect'].get('StartChoiceOffsetsDays', []):
                    raise ValueError('Invalid selected next-day trigger')
            elif q['Trigger'] == 'QualifyingRuleConditionsSatisfied':
                if target['RuleType'] != 'StartExceptionRule' or target['Modality'] != 'MandatoryStart' or target['Effect'].get('StartOffsetDays') != 1:
                    raise ValueError('Invalid mandatory next-day trigger')
            else:
                raise ValueError('Unknown qualification trigger')

def make_turtle(document, blueprint, chunks):
    lines = ['@prefix rv: <' + NS + '> .', '@prefix xsd: <http://www.w3.org/2001/XMLSchema#> .', '# PRIVATE REVIEW ONLY. Pending; never load as approved production facts.']
    def uri(value):
        return '<urn:txsemanticlab:review:node:' + digest(value.encode('utf-8')) + '>'
    def literal(value):
        if isinstance(value, bool): return 'true' if value else 'false'
        if isinstance(value, int): return str(value)
        return json.dumps(value, ensure_ascii=False)
    def triple(subject, prop, obj): lines.append(f'{subject} rv:{prop} {obj} .')
    def text(subject, prop, value): triple(subject, prop, literal(value))
    def node(rule_id): return uri(blueprint['DatasetId'] + '/' + rule_id)
    for r in blueprint['Rules']:
        subject = node(r['RuleId'])
        lines.append(f'{subject} a rv:{r["RuleType"]} .')
        for prop, value in [('ruleId', r['RuleId']), ('summary', r['Summary']), ('status', 'Pending'), ('modality', r['Modality']), ('requiredSemantics', 'AllOf')]: text(subject, prop, value)
        if r.get('AlternativeSemantics'): text(subject, 'alternativeSemantics', r['AlternativeSemantics'])
        text(subject, 'effectSemantics', r.get('EffectSemantics', 'AsStated'))
        sources = {}
        for binding in r['SourceBindings']:
            c = chunks[binding['ProvisionId']];source = uri(blueprint['DatasetId'] + '/' + r['RuleId'] + '/' + binding['BindingId']);sources[binding['BindingId']] = source
            lines.append(f'{source} a rv:SourceSpan .');triple(subject, 'source', source)
            for prop, value in [('bindingId', binding['BindingId']), ('documentId', document['DocumentId']), ('snapshotId', document['SnapshotId']), ('revision', document['Revision']), ('fileName', document['FileName']), ('fileSha256', document['FileSha256']), ('provisionId', c['ProvisionId']), ('chunkId', c['ChunkId']), ('contentHash', c['ContentHash']), ('pageStart', c['PageStart']), ('pageEnd', c['PageEnd']), ('quote', binding['Quote']), ('sourceStart', c['Content'].index(binding['Quote']))]: text(source, prop, value)
        for c in r['Conditions']:
            condition = uri(blueprint['DatasetId'] + '/' + r['RuleId'] + '/condition/' + c['ConditionId'])
            lines.append(f'{condition} a rv:{c["Kind"]} .');triple(subject, 'requiresCondition' if c['Kind']=='RequiredCondition' else 'hasAlternativeCondition', condition)
            text(condition, 'label', c['Label'])
            if 'StartOffsetDays' in c: text(condition, 'startOffsetDays', c['StartOffsetDays'])
            for ref in c['SourceBindingIds']: triple(condition, 'source', sources[ref])
        effect = uri(blueprint['DatasetId'] + '/' + r['RuleId'] + '/effect');triple(subject, 'effect', effect);lines.append(f'{effect} a rv:Effect .')
        for key, values in r['Effect'].items():
            for value in values if isinstance(values,list) else [values]:text(effect, key[0].lower()+key[1:], value)
        for ref in r['EffectSourceBindingIds']:triple(effect, 'source', sources[ref])
        for q in r.get('EffectQualifications', []):
            qualifier = uri(blueprint['DatasetId'] + '/' + r['RuleId'] + '/qualification/' + q['QualificationId'])
            triple(subject, 'effectQualification', qualifier)
            lines.append(f'{qualifier} a rv:EffectQualification .')
            text(qualifier, 'qualificationId', q['QualificationId'])
            triple(qualifier, 'effectProperty', 'rv:' + q['EffectProperty'][0].lower() + q['EffectProperty'][1:])
            triple(qualifier, 'qualifyingRule', node(q['QualifyingRuleId']))
            for key in ['Trigger', 'Treatment', 'Basis']: text(qualifier, key[0].lower()+key[1:], q[key])
            if q['Trigger'] == 'SelectedStartOffsetDays': text(qualifier, 'selectedStartOffsetDays', q['StartOffsetDays'])
            for target in q['AppliesToRuleIds']: triple(qualifier, 'appliesToRule', node(target))
            for key in q['PreservedEffectProperties']: triple(qualifier, 'preservesEffectProperty', 'rv:' + key[0].lower()+key[1:])
            for ref in q['SourceBindingIds']: triple(qualifier, 'source', sources[ref])
        for key, prop in [('LinkedRuleIds','linkedRule'),('RequiresRuleIds','requiresRule'),('AppliesToRuleIds','appliesToRule'),('OverridesRuleIds','overridesRule')]:
            for target in r[key]: triple(subject, prop, node(target))
        annual_review_semantics.project(r,blueprint['DatasetId'],lines,triple,text,node,uri)
        parental_review_annotations.project(r,blueprint['DatasetId'],lines,triple,text,node,uri)
    return '\n'.join(lines) + '\n'

def prepare(manifest, blueprint_path, output):
    manifest, blueprint_path, output = map(local_data, [manifest, blueprint_path, output])
    if output.exists(): raise ValueError('Never overwrite a review package')
    document = json.loads(manifest.read_text('utf-8-sig'));blueprint = json.loads(blueprint_path.read_text('utf-8-sig'))
    chunks = validate_blueprint(document, blueprint)
    output.mkdir(parents=True)
    selected = {binding['ProvisionId'] for r in blueprint['Rules'] for binding in r['SourceBindings']}
    sources = [dict(c, SnapshotId=document['SnapshotId'], FileSha256=document['FileSha256']) for c in document['Chunks'] if c['ProvisionId'] in selected]
    def source_ref(c):
        return {k:v for k,v in dict(c, SnapshotId=document['SnapshotId'], FileSha256=document['FileSha256']).items() if k in ['DocumentId','SnapshotId','Revision','ProvisionId','FileName','PageStart','PageEnd','FileSha256','ContentHash']}
    drafts = {'SchemaVersion':1,'Rules':[{'RuleId':r['RuleId'],'Summary':r['Summary'],'Sources':[source_ref(chunks[p]) for p in dict.fromkeys(x['ProvisionId'] for x in r['SourceBindings'])]} for r in blueprint['Rules']]}
    bundle = {'SchemaVersion':2,'Title':blueprint['Title'],'ArticleNo':blueprint['ArticleNo'],'DatasetId':blueprint['DatasetId'],'DocumentId':document['DocumentId'],'SnapshotId':document['SnapshotId'],'PdfSha256':document['FileSha256'],'ChunkCount':len(document['Chunks']),'Sources':sources,'ArticleText':next(c['Content'] for c in document['Chunks'] if c['ArticleNo']==blueprint['ArticleNo'] and c['Kind']==3),'Approval':'전부 Pending. 원문 대조·메모 작성은 RDF 승인이 아니며 답변 근거로 사용하지 않습니다.','NoticeDifference':blueprint['RelatedContextNote'],'ModelLimit':'조건·효과 TTL은 검토 전용입니다. 승인 계약 v2에 묶어 검토하되 조건·효과를 자동 승인/계산/추론에 반영하지 않습니다.','RelatedContext':blueprint['RelatedContext'],'Rules':[]}
    bundle['CandidateRevision'] = blueprint.get('CandidateRevision', 1)
    bundle['ParentReviewPackage'] = blueprint.get('ParentReviewPackage')
    for r in blueprint['Rules']:
        bundle['Rules'].append(dict(RuleId=r['RuleId'],Title=r['Title'],Summary=r['Summary'],SourceProvisionIds=list(dict.fromkeys(x['ProvisionId'] for x in r['SourceBindings'])),Conditions=[c['Label'] for c in r['Conditions']],Result=r['Effect'],LinkedRuleIds=r['LinkedRuleIds'],HumanChecks=r['HumanChecks'],StructuredRule=r))
    for name,data in [('candidates.json',drafts),('review-package.json',bundle),('blueprint.json',blueprint)]: (output/name).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
    if blueprint.get('CandidateRevision',1) >= 2:
        structured = {k:blueprint[k] for k in ['SchemaVersion','CandidateRevision','DatasetId','PdfSha256','Rules']}
        structured['SchemaVersion'] = 2
        (output/'structured-candidates.json').write_text(json.dumps(structured,ensure_ascii=False,indent=2),encoding='utf-8')
    (output/'candidate-facts.ttl').write_text(make_turtle(document,blueprint,chunks),encoding='utf-8')
    (output/'preparation.json').write_text(json.dumps({'ManifestSha256':digest(manifest.read_bytes()),'BlueprintSha256':digest(blueprint_path.read_bytes()),'PdfSha256':document['FileSha256'],'Rules':len(drafts['Rules']),'Status':'Pending','ApprovalPerformed':False,'GeneratedBy':'Local source-reviewed blueprint; no LLM extraction call','ProductionImportOfTypedTurtle':False,'CandidateRevision':blueprint.get('CandidateRevision',1),'ParentReviewPackage':blueprint.get('ParentReviewPackage')},indent=2),encoding='utf-8')
    return len(drafts['Rules'])

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--manifest',required=True);parser.add_argument('--blueprint',required=True);parser.add_argument('--output',required=True);a=parser.parse_args()
    print(json.dumps({'PreparedRules':prepare(a.manifest,a.blueprint,a.output),'Output':a.output}))

if __name__=='__main__': main()
