"""Source comparison annotations. Neither approval nor automatic applicability."""
import re


def validate(rules):
    blocked = {r['RuleId'] for r in rules if r.get('ReviewAnnotations', {}).get('ApplicabilityUnconfirmed') is True}
    for r in rules:
        if any(set(r[k])&blocked for k in ['AppliesToRuleIds','OverridesRuleIds']):raise ValueError('Cannot apply another rule to unknown scope')
        meta = r.get('ReviewAnnotations')
        if meta is None:continue
        def check(value, message):
            if not value:raise ValueError(message)
        check(r['RuleType']=='ParentalLeaveRule', 'Parental annotations on wrong rule type')
        check(set(meta)=={'Version','OpinionId','ReviewStatus','InterpretationStatements','UnconfirmedItems','ApplicabilityUnconfirmed'}, 'Unsupported annotation fields')
        check(meta['Version']==1 and meta['ReviewStatus']=='SourceComparedNotApproved', 'Invalid source comparison status')
        check(isinstance(meta['OpinionId'],str) and re.fullmatch('[a-z0-9-]+',meta['OpinionId']), 'Invalid opinion ID')
        check(meta['InterpretationStatements'] and all(isinstance(s,str) and s.strip() for s in meta['InterpretationStatements']), 'Missing confirmed interpretation')
        check(type(meta['ApplicabilityUnconfirmed']) is bool, 'Invalid applicability flag')
        sources={b['BindingId'] for b in r['SourceBindings']};ids=set()
        for item in meta['UnconfirmedItems']:
            check(set(item)=={'ItemId','Label','Status','SourceBindingIds'}, 'Unsupported unresolved item fields')
            check(re.fullmatch('[a-z0-9-]+',item['ItemId']) and item['ItemId'] not in ids, 'Invalid unresolved item ID');ids.add(item['ItemId'])
            check(item['Status']=='Unconfirmed' and item['Label'].strip(), 'Unknown item cannot be resolved implicitly')
            refs=item['SourceBindingIds'];check(refs and len(refs)==len(set(refs)) and set(refs)<=sources, 'Unresolved item source missing')
        if meta['ApplicabilityUnconfirmed']:
            check(meta['UnconfirmedItems'] and not any(r[k] for k in ['AppliesToRuleIds','OverridesRuleIds','RequiresRuleIds']), 'Unknown scope cannot carry operative relations')
        check(not any(set(r[k])&blocked for k in ['AppliesToRuleIds','OverridesRuleIds']), 'Cannot apply another rule to unknown scope')


def project(rule,dataset,lines,triple,text,node,uri):
    meta=rule.get('ReviewAnnotations')
    if meta is None:return
    root=node(rule['RuleId']);owner=uri(dataset+'/'+rule['RuleId']+'/source-comparison')
    lines.append(f'{owner} a rv:SourceComparisonReview .');triple(root,'sourceComparisonReview',owner)
    for key,prop in [('OpinionId','opinionId'),('ReviewStatus','reviewStatus'),('ApplicabilityUnconfirmed','applicabilityUnconfirmed')]:text(owner,prop,meta[key])
    text(owner,'reviewAnnotationVersion',meta['Version'])
    for value in meta['InterpretationStatements']:text(owner,'interpretationStatement',value)
    for item in meta['UnconfirmedItems']:
        child=uri(dataset+'/'+rule['RuleId']+'/unconfirmed/'+item['ItemId']);lines.append(f'{child} a rv:UnconfirmedReviewItem .');triple(owner,'unconfirmedItem',child)
        for key,prop in [('ItemId','itemId'),('Label','itemLabel'),('Status','resolutionStatus')]:text(child,prop,item[key])
        for binding in item['SourceBindingIds']:triple(child,'source',uri(dataset+'/'+rule['RuleId']+'/'+binding))
