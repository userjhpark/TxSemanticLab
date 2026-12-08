"""Same-approved-state parental selection comparison; never changes gold or scoring."""
import argparse, json, statistics
from pathlib import Path
import compare_rdf_approval_runs as base


def validate_boundary(before, after, approval):
    if approval.get('UnconfirmedItems')!=37 or approval.get('BlockedApplicabilityRules')!=2 or approval.get('BlockedAutomaticScopeRelations')!=0:
        raise ValueError('Unresolved items or scope blocks changed')
    generation = approval.get('AfterGeneration')
    if approval.get('ApprovedRules') != 15 or approval.get('CandidateRevision') != 3 or not generation:
        raise ValueError('Expected preserved approval of fifteen candidate-v3 Rules')
    if before.get('ApprovalGeneration') != generation or after.get('ApprovalGeneration') != generation:
        raise ValueError('Selection comparison must keep the same approved generation')
    for report in [before, after]:
        if any(o.get('Execution') and o['Execution']['Scope']['DatasetId'] != approval['DatasetId'] for o in report['Observations']):
            raise ValueError('Cross-dataset comparison is not allowed')


def compare(root):
    root = Path(root).resolve()
    before = base.read(root/'evaluation-before/results.json')
    after = base.read(root/'evaluation-after/results.json')
    approval = base.read(root/'approval-verification.json')
    validate_boundary(before, after, approval)
    for phase in ['before', 'after']:
        if base.read(root/f'evaluation-{phase}/completed.json').get('ApprovedRules') != 15:
            raise ValueError('Both phases must be Approved15')
    base.compare(root)  # Exact suite, PDF, snapshot, indexes, models, complete matrix and unchanged scorer.
    result = base.read(root/'comparison.json')
    required = {q['CaseId']: q['SelectedRuleIds'] for q in base.read(root/'selection-preflight.json')['Questions']}
    cases = {c['Id']: c for c in before['Suite']['Cases']}
    details, scope, timings = [], [], []
    for phase, data in [('before', before), ('after', after)]:
        for o in data['Observations']:
            ex = o.get('Execution')
            answer = ex['Rdf'] if ex else {'Claims': [], 'Evidence': [], 'Status': 'ExecutionError'}
            sources = {e['Id']: e for e in answer['Evidence']}
            adopted = [sources[c['EvidenceId']]['RdfSource']['RuleId'] for c in answer['Claims'] if c['EvidenceId'] in sources]
            retentions = [a for a in ex.get('SourceConditionRetentions', []) if a['Kind'] == 'Rdf'] if ex else []
            original = ([sources[c['evidenceId']]['RdfSource']['RuleId'] for c in json.loads(retentions[0]['ModelSelection'])['claims'] if c['evidenceId'] in sources] if retentions else adopted)
            wanted = required[o['CaseId']]
            row = {'Phase': phase, 'Configuration': o['ConfigurationId'], 'CaseId': o['CaseId'],
                   'WithinApprovedArticle58Scope': 58 in cases[o['CaseId']]['RelevantArticles'],
                   'SelectedApprovedRuleIdsFromPreflight': wanted, 'AdoptedRuleIds': adopted,
                   'OriginalModelRuleIds': original,
                   'CodeRetainedRuleIds': [sources[a['EvidenceId']]['RdfSource']['RuleId'] for a in retentions],
                   'DuplicateRuleClaims': len(adopted)-len(set(adopted)),
                   'AllSelectedApprovedSummariesPreserved': bool(wanted) and set(wanted).issubset(adopted),
                   'RdfStatus': answer['Status'], 'Diagnostics': ex.get('RdfSelectionDiagnostics', []) if ex else [],
                   'IsGoldAccuracy': False}
            details.append(row)
        for config in [c['Id'] for c in data['Configurations']]:
            chosen = [d for d in details if d['Phase'] == phase and d['Configuration'] == config]
            scope.append({'Phase': phase, 'Configuration': config,
                          'Article58Questions': sum(d['WithinApprovedArticle58Scope'] for d in chosen),
                          'WithinArticle58ScopeAnswered': sum(d['WithinApprovedArticle58Scope'] and bool(d['AdoptedRuleIds']) for d in chosen),
                          'OutsideArticle58ScopeAnswered': sum(not d['WithinApprovedArticle58Scope'] and bool(d['AdoptedRuleIds']) for d in chosen),
                          'AllSelectedSummarySetsPreserved': sum(d['AllSelectedApprovedSummariesPreserved'] for d in chosen),
                          'DuplicateRuleClaims': sum(d['DuplicateRuleClaims'] for d in chosen),
                          'OriginalModelClaims': sum(len(d['OriginalModelRuleIds']) for d in chosen),
                          'CodeRetainedClaims': sum(len(d['CodeRetainedRuleIds']) for d in chosen)})
            for inside in [True, False]:
                obs = [o for o in data['Observations'] if o['ConfigurationId'] == config and (58 in cases[o['CaseId']]['RelevantArticles']) == inside]
                timings.append({'Phase': phase, 'Configuration': config, 'Scope': 'ApprovedArticle58' if inside else 'OutsideApprovedArticle58',
                                'Observations': len(obs), 'MeanWholeQuerySeconds': statistics.mean(o['EndToEndMilliseconds'] for o in obs)/1000})
    result.update({'ComparisonKind': 'Approved article58 fifteen candidate-v3 Rules, before/after parental selection code',
                   'SameApprovalState': True, 'ReapprovalPerformed': False, 'ApprovedArticle': 58,
                   'BlockedRuleAdoptionsAfter': sum(len(set(d['AdoptedRuleIds']) & {'a58-p3-split','a58-p4-business-exception'}) for d in details if d['Phase']=='after'),
                   'DatasetId': approval['DatasetId'], 'RdfScopeDiagnostics': scope, 'ScopeTimings': timings,
                   'Caution': 'Same Approved15 generation, old actual60 versus new actual60. Q01-Q05 excluded, Q14 unconfirmed. All37 unresolved items and two applicability blocks remain. Article45/50 stay separate. Selected-summary preservation is code coverage, not independent gold accuracy. No personal eligibility/date or general RDFS/OWL inference. Whole-query serial single-repeat timing at different times; no causal speed claim. No concurrent regression/build during native evaluation.' })
    if result['BlockedRuleAdoptionsAfter']!=0:raise ValueError('Unresolved scope was automatically adopted')
    (root/'comparison.json').write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding='utf-8')
    (root/'rdf-coverage-audit.json').write_text(json.dumps(details, ensure_ascii=False, indent=2), encoding='utf-8')
    (root/'rule-selection-cases.json').write_text(json.dumps(details, ensure_ascii=False, indent=2), encoding='utf-8')
    print(json.dumps({'SameApprovalState': True, 'RdfScopeDiagnostics': scope}, ensure_ascii=False))


if __name__ == '__main__':
    p = argparse.ArgumentParser(); p.add_argument('--root', type=Path, required=True); compare(p.parse_args().root)
