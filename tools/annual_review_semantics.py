"""Source-bound annual review annotations, never an applicability/date/approval engine."""
import re

def references(rule):
    meta=rule.get('AnnualSemantics')
    if not meta:return []
    ids=[r['TargetRuleId'] for r in meta['ScopedRelations']]
    if meta['EntitlementGroup']:ids+=meta['EntitlementGroup']['MemberRuleIds']
    return [i for i in ids if i!=rule['RuleId']]

def validate(rules):
    by_id={r['RuleId']:r for r in rules}
    def check(test,message):
        if not test:raise ValueError(message)
    def keys(obj,allowed):check(not set(obj)-set(allowed),'Unknown annual metadata field')
    scope={
        ('AddToParagraphOneLeave','GrantBaseLeave'):('TotalGrantedDays','AddToBaseGrant'),
        ('CapIncludingSeniorityAddition','GrantBaseLeave'):('TotalGrantedDays','LimitTotalIncludingAddition'),
        ('CapIncludingSeniorityAddition','AddToParagraphOneLeave'):('TotalGrantedDays','LimitTotalIncludingAddition'),
        ('MayChangeRequestedTime','GrantAtRequestedTime'):('RequestedTime','MayChangeWhenConditionsSatisfied'),
        ('DeemAttendanceForParagraphsOneAndTwo','GrantBaseLeave'):('AttendanceAssessment','CountPeriodAsAttendance'),
        ('DeemAttendanceForParagraphsOneAndTwo','GrantPerCompleteMonth'):('MonthlyCompleteness','CountPeriodAsAttendance'),
        ('UseFirstServiceYearEndInsteadOfGeneralWindow','ExpireIfUnusedSubjectToExceptions'):('ExerciseWindow','UseFirstServiceYearEnd'),
        ('DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault','ExpireIfUnusedSubjectToExceptions'):('Expiry','DoNotExpireWhenConditionsSatisfied'),
        ('DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault','UseFirstServiceYearEndInsteadOfGeneralWindow'):('Expiry','DoNotExpireWhenConditionsSatisfied')}
    for rule in rules:
        meta=rule.get('AnnualSemantics')
        if meta is None:continue
        keys(meta,['Version','DayValueMeaning','Periods','EntitlementGroup','ScopedRelations'])
        check(type(meta['Version']) is int and meta['Version']==1 and rule['RuleType']=='AnnualLeaveRule','Annual type/version mismatch')
        check('Window' not in rule['Effect'] and not rule['OverridesRuleIds'],'Ambiguous Window/whole-rule override')
        action=rule['Effect']['Action']
        meaning={'GrantBaseLeave':'BaseGrant','GrantPerCompleteMonth':'PerCompleteMonthGrant','AddToParagraphOneLeave':'SeniorityIncrement','CapIncludingSeniorityAddition':'TotalCap'}.get(action,'None')
        check(meta['DayValueMeaning']==meaning and ('Days' in rule['Effect'])==(meaning!='None'),'Wrong day role')
        source_ids={b['BindingId'] for b in rule['SourceBindings']}
        def sources(owner):check(bool(owner['SourceBindingIds']) and len(set(owner['SourceBindingIds']))==len(owner['SourceBindingIds']) and set(owner['SourceBindingIds'])<=source_ids,'Missing annotation source')
        role={'GrantBaseLeave':'AttendanceAssessment','GrantPerCompleteMonth':'MonthlyAccrual','AddToParagraphOneLeave':'SeniorityIncrementCycle','ExpireIfUnusedSubjectToExceptions':'LeaveExercise','UseFirstServiceYearEndInsteadOfGeneralWindow':'LeaveExercise'}.get(action)
        check(len(meta['Periods'])==(1 if role else 0),'Missing/excess period')
        period_ids=[]
        for period in meta['Periods']:
            keys(period,['PeriodId','Role','Kind','Amount','Unit','Anchor','SourceBindingIds']);sources(period)
            check(re.fullmatch('[a-z0-9-]+',period['PeriodId']) is not None and period['PeriodId'] not in period_ids,'Invalid/duplicate period ID');period_ids.append(period['PeriodId'])
            check(period['Role']==role,'Wrong period role')
            if period['Kind']=='Deadline':check(action=='UseFirstServiceYearEndInsteadOfGeneralWindow' and period['Anchor']=='FirstServiceYearEnd' and 'Amount' not in period and 'Unit' not in period,'Deadline must not reset duration')
            else:
                check(period['Kind']=='Duration' and type(period['Amount']) is int and period['Amount']>0,'Invalid duration')
                anchor={'AttendanceAssessment':'AssessmentPeriodToConfirm','MonthlyAccrual':'AccrualMonthToConfirm','SeniorityIncrementCycle':'AfterFirstServiceYear','LeaveExercise':'ExercisePeriodToConfirm'}[role]
                check(action!='UseFirstServiceYearEndInsteadOfGeneralWindow' and period['Unit']==('Month' if role=='MonthlyAccrual' else 'Year') and period['Anchor']==anchor,'Wrong period unit/anchor')
        group=meta['EntitlementGroup'];check(bool(group)==(action=='GrantPerCompleteMonth'),'Missing/excess shared entitlement')
        if group:
            keys(group,['GroupId','MemberRuleIds','EligibilityCombination','AggregationPolicy','DeduplicationKey','SourceBindingIds']);sources(group)
            members=group['MemberRuleIds'];check(re.fullmatch('[a-z0-9-]+',group['GroupId']) is not None and len(members)>=2 and len(set(members))==len(members) and rule['RuleId'] in members,'Invalid entitlement group')
            check((group['EligibilityCombination'],group['AggregationPolicy'],group['DeduplicationKey'])==('AnyOfInclusive','OncePerCompletedMonth','EmployeeAndAccrualMonth'),'Exclusive or double-grant monthly branches')
            for member in members:
                check(member in by_id,'Dangling entitlement member');other=by_id[member];other_group=other['AnnualSemantics']['EntitlementGroup']
                check(other['Effect']['Action']==action and other['Effect']['Days']==rule['Effect']['Days'] and other_group['GroupId']==group['GroupId'] and set(other_group['MemberRuleIds'])==set(members),'Entitlement membership/amount mismatch')
        if action=='AddToParagraphOneLeave':required_targets=rule['RequiresRuleIds']
        elif action in ['CapIncludingSeniorityAddition','MayChangeRequestedTime','DeemAttendanceForParagraphsOneAndTwo','DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault']:required_targets=rule['AppliesToRuleIds']
        elif action=='UseFirstServiceYearEndInsteadOfGeneralWindow':required_targets=[i for i in rule['LinkedRuleIds'] if i in by_id and by_id[i]['Effect']['Action']=='ExpireIfUnusedSubjectToExceptions']
        else:required_targets=[]
        targets=[x['TargetRuleId'] for x in meta['ScopedRelations']]
        check(len(targets)==len(set(targets)) and set(targets)==set(required_targets),'Missing/excess scoped targets')
        relation_ids=[]
        for relation in meta['ScopedRelations']:
            keys(relation,['RelationId','TargetRuleId','TargetAspect','Treatment','Trigger','SourceBindingIds']);sources(relation)
            check(re.fullmatch('[a-z0-9-]+',relation['RelationId']) is not None and relation['RelationId'] not in relation_ids,'Invalid/duplicate relation ID');relation_ids.append(relation['RelationId'])
            target=relation['TargetRuleId'];check(target!=rule['RuleId'] and target in by_id,'Dangling/self relation')
            check(scope.get((action,by_id[target]['Effect']['Action']))==(relation['TargetAspect'],relation['Treatment']) and relation['Trigger']=='ConditionsSatisfied','Scope expansion or unconditional exception')

def project(rule,dataset,lines,triple,text,node,uri):
    meta=rule.get('AnnualSemantics')
    if not meta:return
    root=node(rule['RuleId'])
    def sources(owner,body):
        for ref in body['SourceBindingIds']:triple(owner,'source',uri(dataset+'/'+rule['RuleId']+'/'+ref))
    def typed(owner,kind):lines.append(f'{owner} a rv:{kind} .')
    text(root,'dayValueMeaning',meta['DayValueMeaning'])
    for p in meta['Periods']:
        owner=uri(dataset+'/'+rule['RuleId']+'/period/'+p['PeriodId']);typed(owner,'ReviewPeriod');triple(root,'reviewPeriod',owner)
        for key in ['PeriodId','Role','Kind','Amount','Unit','Anchor']:
            if key in p:text(owner,'periodId' if key=='PeriodId' else 'period'+key,p[key])
        sources(owner,p)
    group=meta['EntitlementGroup']
    if group:
        owner=uri(dataset+'/entitlement/'+group['GroupId']);typed(owner,'SharedEntitlementGroup');triple(root,'entitlementGroup',owner)
        for key in ['GroupId','EligibilityCombination','AggregationPolicy','DeduplicationKey']:text(owner,key[0].lower()+key[1:],group[key])
        for member in group['MemberRuleIds']:triple(owner,'memberRule',node(member))
        sources(owner,group)
    for rel in meta['ScopedRelations']:
        owner=uri(dataset+'/'+rule['RuleId']+'/scope/'+rel['RelationId']);typed(owner,'ScopedEffectRelation');triple(root,'scopedEffectRelation',owner)
        for key in ['RelationId','TargetAspect','Treatment','Trigger']:text(owner,key[0].lower()+key[1:],rel[key])
        triple(owner,'targetsRule',node(rel['TargetRuleId']));sources(owner,rel)
