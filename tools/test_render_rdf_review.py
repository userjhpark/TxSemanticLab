import unittest
from render_rdf_review import render
class ReviewRenderingTests(unittest.TestCase):
    def bundle(self,article,page):
        ref='synthetic/main/article/'+str(article)+'/paragraph/1'
        return {'Title':'Synthetic Article '+str(article),'DatasetId':'synthetic-review','SnapshotId':'snapshot','PdfSha256':'a'*64,'ChunkCount':3,'CandidateRevision':2,'ModelLimit':'review only','Approval':'Pending only','NoticeDifference':'No approval','RelatedContext':[],
            'Sources':[{'ProvisionId':ref,'PageStart':page,'PageEnd':page,'Content':'Exact synthetic source <script>untrusted</script>','ContentHash':'b'*64}],
            'Rules':[{'RuleId':'synthetic-rule','Title':'Synthetic grant','Summary':'Source-linked candidate','SourceProvisionIds':[ref],'Conditions':['Condition'],'Result':{'Days':7},'LinkedRuleIds':[],'HumanChecks':['Human review required']}]}
    def test_dynamic_article_page_and_safe_local_notes(self):
        text=render(self.bundle(45,21),{'ApprovedRules':0})
        self.assertIn('Synthetic Article 45',text);self.assertIn('source.pdf#page=21',text);self.assertIn('pages/page-21.png',text)
        self.assertNotIn('page=22',text);self.assertNotIn('page-23.png',text);self.assertNotIn('제50조',text)
        self.assertIn('approvalPerformed:false',text);self.assertIn("connect-src 'none'",text);self.assertIn('rdf-human-review-notes.json',text)
        self.assertIn('&lt;script&gt;untrusted&lt;/script&gt;',text);self.assertIn('aria-label="Rule 목록"',text)
    def test_existing_two_page_review_remains_supported(self):
        bundle=self.bundle(50,22);bundle['Sources'][0]['PageEnd']=23
        text=render(bundle,{'ApprovedRules':0});self.assertIn('source.pdf#page=22',text);self.assertIn('source.pdf#page=23',text)
        self.assertIn('pages/page-22.png',text);self.assertIn('pages/page-23.png',text)
    def test_annual_meanings_are_visible_in_plain_language(self):
        b=self.bundle(45,21);b['Rules'][0]['StructuredRule']={'Modality':'Required','RuleType':'AnnualLeaveRule','Conditions':[],'SourceBindings':[],'EffectSourceBindingIds':[],'RequiresRuleIds':[],'AppliesToRuleIds':[],'OverridesRuleIds':[],'AnnualSemantics':{'DayValueMeaning':'BaseGrant','Periods':[{'Role':'AttendanceAssessment','Kind':'Duration','Amount':4,'Unit':'Year','Anchor':'AssessmentPeriodToConfirm'}],'EntitlementGroup':{'GroupId':'synthetic'},'ScopedRelations':[{'TargetRuleId':'synthetic-rule','TargetAspect':'RequestedTime','Treatment':'MayChangeWhenConditionsSatisfied'}]}}
        text=render(b,{'ApprovedRules':0})
        for phrase in ['출근율 산정기간','기본 부여일수','같은 직원·같은 개근월','휴가 사용 시기','필수 조건·의무','Rule 전체를 없애는 관계가 아니며']:
            self.assertIn(phrase,text)
    def test_source_comparison_is_not_approval_and_unknown_scope_is_visible(self):
        b=self.bundle(58,25);b['Rules'][0]['StructuredRule']={'Modality':'Required','RuleType':'ParentalLeaveRule','Conditions':[],'SourceBindings':[],'EffectSourceBindingIds':[],'RequiresRuleIds':[],'AppliesToRuleIds':[],'OverridesRuleIds':[],
            'ReviewAnnotations':{'InterpretationStatements':['Confirmed <unsafe> text'],'UnconfirmedItems':[{'Label':'Unresolved scope'}],'ApplicabilityUnconfirmed':True}}
        text=render(b,{'ApprovedRules':0})
        for phrase in ['원문 대조 확인 의견 반영 (RDF 승인 아님)','적용 범위 미확정 — 자동 적용 금지','Unresolved scope','Confirmed &lt;unsafe&gt; text']:
            self.assertIn(phrase,text)
if __name__=='__main__':unittest.main()
