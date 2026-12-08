"""Fail-closed preparation checks using synthetic local data only."""
import copy
import unittest
from prepare_rdf_condition_review import content_hash, validate_blueprint, validate_effect_qualifications

class PreparationBoundaryTests(unittest.TestCase):
    def setUp(self):
        text='An employee applies for leave.'
        self.document={'FileSha256':'a'*64,'Chunks':[{'ProvisionId':'doc/article/1','ArticleNo':1,'Content':text,'ContentHash':content_hash(text)}]}
        self.blueprint={'PdfSha256':'a'*64,'ArticleNo':1,'Rules':[{'RuleId':'synthetic-rule','RuleType':'ApplicationRule','Modality':'Required','Effect':{'Paid':True},'EffectSourceBindingIds':['source'],'SourceBindings':[{'BindingId':'source','ProvisionId':'doc/article/1','Quote':text}],'Conditions':[{'ConditionId':'application','Kind':'RequiredCondition','SourceBindingIds':['source']}],'LinkedRuleIds':[],'RequiresRuleIds':[],'AppliesToRuleIds':[],'OverridesRuleIds':[]}]}
        validate_blueprint(self.document,self.blueprint)

    def test_parental_type_keeps_same_source_and_pending_contract(self):
        data=copy.deepcopy(self.blueprint);data['Rules'][0]['RuleType']='ParentalLeaveRule'
        validate_blueprint(self.document,data)
        data['Rules'][0]['Status']='Approved'
        with self.assertRaises(ValueError):validate_blueprint(self.document,data)

    def test_revision_three_parental_annotations_cannot_be_omitted(self):
        data=copy.deepcopy(self.blueprint);data['CandidateRevision']=3;data['Rules'][0]['RuleType']='ParentalLeaveRule'
        with self.assertRaises(ValueError):validate_blueprint(self.document,data)

    def test_revision_three_annual_metadata_cannot_be_omitted(self):
        data=copy.deepcopy(self.blueprint);data['CandidateRevision']=3;data['Rules'][0]['RuleType']='AnnualLeaveRule'
        with self.assertRaises(ValueError):validate_blueprint(self.document,data)

    def test_rejects_approval_and_cross_version_source(self):
        for mutation in ['approval','revision']:
            data=copy.deepcopy(self.blueprint)
            if mutation=='approval':data['Rules'][0]['Status']='Approved'
            else:data['PdfSha256']='b'*64
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate_blueprint(self.document,data)

    def test_rejects_fabricated_or_disconnected_source(self):
        for mutation in ['quote','hash','condition','effect']:
            data=copy.deepcopy(self.blueprint);document=copy.deepcopy(self.document)
            if mutation=='quote':data['Rules'][0]['SourceBindings'][0]['Quote']='Unsupported assertion'
            if mutation=='hash':document['Chunks'][0]['ContentHash']='0'*64
            if mutation=='condition':data['Rules'][0]['Conditions'][0]['SourceBindingIds']=[]
            if mutation=='effect':data['Rules'][0]['EffectSourceBindingIds']=[]
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate_blueprint(document,data)

    def test_rejects_lost_choice_semantics_and_dangling_exception(self):
        for mutation in ['choice','exception']:
            data=copy.deepcopy(self.blueprint)
            if mutation=='choice':data['Rules'][0]['Conditions'][0]['Kind']='AlternativeCondition'
            else:data['Rules'][0]['OverridesRuleIds']=['nonexistent-rule']
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate_blueprint(self.document,data)

class QualificationBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.rules=[{'RuleId':'general','RuleType':'TimingPrincipleRule','Modality':'Principle','EffectSemantics':'DefeasiblePrinciple','Effect':{'IncludeEventDay':True,'Continuous':True},'SourceBindings':[{'BindingId':'general-source'},{'BindingId':'special-source'}],'AppliesToRuleIds':['covered','other'],'EffectQualifications':[{'QualificationId':'selected-next-day','QualifyingRuleId':'choice','EffectProperty':'IncludeEventDay','Treatment':'NotRequiredWhenTriggered','Basis':'HumanConfirmedInterpretation','SourceBindingIds':['general-source','special-source'],'AppliesToRuleIds':['covered'],'PreservedEffectProperties':['Continuous'],'Trigger':'SelectedStartOffsetDays','StartOffsetDays':1}]}, {'RuleId':'choice','RuleType':'StartChoiceRule','Effect':{'StartChoiceOffsetsDays':[0,1]},'SourceBindings':[],'AppliesToRuleIds':['covered']}]

    def test_accepts_only_scoped_next_day_qualification(self):
        validate_effect_qualifications(self.rules)

    def test_rejects_scope_expansion_or_unconditional_principle(self):
        for mutation in ['scope','strength']:
            rows=copy.deepcopy(self.rules)
            if mutation=='scope':rows[0]['EffectQualifications'][0]['AppliesToRuleIds'].append('other')
            else:rows[0]['EffectSemantics']='AsStated'
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate_effect_qualifications(rows)

    def test_rejects_lost_continuity_wrong_trigger_or_missing_source(self):
        for mutation in ['continuous','trigger','source','effect']:
            rows=copy.deepcopy(self.rules);q=rows[0]['EffectQualifications'][0]
            if mutation=='continuous':q['PreservedEffectProperties']=[]
            if mutation=='trigger':q['StartOffsetDays']=0
            if mutation=='source':q['SourceBindingIds']=[]
            if mutation=='effect':q['EffectProperty']='Continuous'
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate_effect_qualifications(rows)

if __name__=='__main__':unittest.main()
