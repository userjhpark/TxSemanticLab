import copy,unittest
from parental_review_annotations import validate

class ParentalReviewAnnotationTests(unittest.TestCase):
    def fixture(self):
        return [{'RuleId':'synthetic','RuleType':'ParentalLeaveRule','SourceBindings':[{'BindingId':'source'}],
            'AppliesToRuleIds':[],'OverridesRuleIds':[],'RequiresRuleIds':[],'LinkedRuleIds':['other'],
            'ReviewAnnotations':{'Version':1,'OpinionId':'synthetic-opinion','ReviewStatus':'SourceComparedNotApproved',
            'InterpretationStatements':['Source-compared statement, not approval'],'UnconfirmedItems':[{'ItemId':'unknown-1','Label':'Unknown scope','Status':'Unconfirmed','SourceBindingIds':['source']}],
            'ApplicabilityUnconfirmed':True}}]
    def test_unresolved_scope_and_descriptive_link_accepted(self):validate(self.fixture())
    def test_unknown_scope_rejects_all_operative_relations(self):
        for key in ['AppliesToRuleIds','OverridesRuleIds','RequiresRuleIds']:
            rules=self.fixture();rules[0][key]=['other']
            with self.subTest(key=key),self.assertRaises(ValueError):validate(rules)
    def test_unknown_cannot_be_implicitly_resolved_or_unsourced(self):
        for mutation in ['status','source','empty','approval']:
            rules=self.fixture();m=rules[0]['ReviewAnnotations']
            if mutation=='status':m['UnconfirmedItems'][0]['Status']='Confirmed'
            if mutation=='source':m['UnconfirmedItems'][0]['SourceBindingIds']=[]
            if mutation=='empty':m['UnconfirmedItems']=[]
            if mutation=='approval':m['ReviewStatus']='Approved'
            with self.subTest(mutation=mutation),self.assertRaises(ValueError):validate(rules)
    def test_inbound_application_from_legacy_rule_also_rejected(self):
        rules=self.fixture();rules.append({'RuleId':'other','AppliesToRuleIds':['synthetic'],'OverridesRuleIds':[]})
        with self.assertRaises(ValueError):validate(rules)
if __name__=='__main__':unittest.main()
