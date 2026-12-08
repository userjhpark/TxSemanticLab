import copy,unittest
from annual_review_semantics import validate
class AnnualReviewBoundaries(unittest.TestCase):
    def base(self):
        return {'RuleId':'synthetic-base','RuleType':'AnnualLeaveRule','SourceBindings':[{'BindingId':'source'}],'Effect':{'Days':7,'Action':'GrantBaseLeave'},'OverridesRuleIds':[],'RequiresRuleIds':[],'AppliesToRuleIds':[],'LinkedRuleIds':[],'AnnualSemantics':{'Version':1,'DayValueMeaning':'BaseGrant','Periods':[{'PeriodId':'assessment','Role':'AttendanceAssessment','Kind':'Duration','Amount':4,'Unit':'Year','Anchor':'AssessmentPeriodToConfirm','SourceBindingIds':['source']}],'EntitlementGroup':None,'ScopedRelations':[]}}
    def monthly(self):
        rules=[]
        for id in ['synthetic-new','synthetic-low']:
            r=self.base();r['RuleId']=id;r['Effect']['Action']='GrantPerCompleteMonth';r['AnnualSemantics']['DayValueMeaning']='PerCompleteMonthGrant';p=r['AnnualSemantics']['Periods'][0];p.update(Role='MonthlyAccrual',Unit='Month',Anchor='AccrualMonthToConfirm')
            r['AnnualSemantics']['EntitlementGroup']={'GroupId':'synthetic-shared','MemberRuleIds':['synthetic-new','synthetic-low'],'EligibilityCombination':'AnyOfInclusive','AggregationPolicy':'OncePerCompletedMonth','DeduplicationKey':'EmployeeAndAccrualMonth','SourceBindingIds':['source']};rules.append(r)
        return rules
    def test_accepts_role_and_inclusive_shared_entitlement_without_private_answers(self):validate([self.base()]);validate(self.monthly())
    def test_rejects_period_role_anchor_and_day_role_mixups(self):
        for field,value in [('Role','LeaveExercise'),('Anchor','FirstServiceYearEnd'),('Unit','Month')]:
            r=self.base();r['AnnualSemantics']['Periods'][0][field]=value
            with self.subTest(field=field),self.assertRaises(ValueError):validate([r])
        r=self.base();r['AnnualSemantics']['DayValueMeaning']='TotalCap'
        with self.assertRaises(ValueError):validate([r])
    def test_rejects_unknown_source_and_whole_rule_override(self):
        for field in ['source','override']:
            r=self.base()
            if field=='source':r['AnnualSemantics']['Periods'][0]['SourceBindingIds']=['missing']
            else:r['OverridesRuleIds']=['other']
            with self.subTest(field=field),self.assertRaises(ValueError):validate([r])
    def test_rejects_exclusive_or_double_grant_policy(self):
        for field,value in [('EligibilityCombination','OneOf'),('AggregationPolicy','PerRule'),('DeduplicationKey','RuleId')]:
            rules=self.monthly();rules[0]['AnnualSemantics']['EntitlementGroup'][field]=value
            with self.subTest(field=field),self.assertRaises(ValueError):validate(rules)
    def test_rejects_membership_and_amount_disagreement(self):
        for field in ['members','days']:
            rules=self.monthly()
            if field=='members':rules[0]['AnnualSemantics']['EntitlementGroup']['MemberRuleIds'].append('missing')
            else:rules[0]['Effect']['Days']=8
            with self.subTest(field=field),self.assertRaises(ValueError):validate(rules)
    def test_rejects_effect_scope_expansion_and_unconditional_exception(self):
        base=self.base();time=self.base();time['RuleId']='time';time['Effect']={'Action':'GrantAtRequestedTime'};time['AnnualSemantics'].update(DayValueMeaning='None',Periods=[])
        ex=copy.deepcopy(time);ex['RuleId']='exception';ex['Effect']['Action']='MayChangeRequestedTime';ex['AppliesToRuleIds']=['time'];ex['AnnualSemantics']['ScopedRelations']=[{'RelationId':'scope','TargetRuleId':'time','TargetAspect':'RequestedTime','Treatment':'MayChangeWhenConditionsSatisfied','Trigger':'ConditionsSatisfied','SourceBindingIds':['source']}]
        validate([base,time,ex])
        for field,value in [('TargetAspect','Expiry'),('TargetRuleId','synthetic-base'),('Trigger','Always')]:
            rows=copy.deepcopy([base,time,ex]);rows[2]['AnnualSemantics']['ScopedRelations'][0][field]=value
            with self.subTest(field=field),self.assertRaises(ValueError):validate(rows)
        ex['AnnualSemantics']['ScopedRelations']=[]
        with self.assertRaises(ValueError):validate([base,time,ex])
if __name__=='__main__':unittest.main()
