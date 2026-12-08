import copy,json,unittest
from audit_rdf_fact_separation import validate_fact,units


class FactAuditTests(unittest.TestCase):
    def fixture(self):
        original='원문 문맥: 사전 조건이 있으면 합성 휴무 11일. 예외 확인.'
        summary='조건 충족 시 합성 휴무 11일이다. 예외는 별도로 확인한다.'
        source=dict(DocumentId='doc',Revision='rev',ProvisionId='doc/main/article/7',FileName='synthetic.pdf',PageStart=2,PageEnd=2,SnapshotId='snapshot',FileSha256='file',ContentHash='content')
        rule=dict(Summary=summary,Conditions=[dict(Label='사전 조건')],SourceBindings=[dict(BindingId='source',ProvisionId=source['ProvisionId'],Quote=original)],ReviewAnnotations=dict(ApplicabilityUnconfirmed=False,UnconfirmedItems=[dict(Label='기준일')]))
        candidate=dict(Status='Approved',NeedsSourceRefresh=False,Draft=dict(RuleId='r',Summary=summary,Sources=[source]),Structured=dict(RuleJson=json.dumps(rule,ensure_ascii=False)))
        snapshot=dict(SnapshotId='snapshot',FileSha256='file',Chunks=[dict(ProvisionId=source['ProvisionId'],ContentHash='content',Content='머리말\n'+original)])
        fact=dict(EvidenceId='R01',RuleId='r',ApprovalGeneration='gen',Text='조건 충족 시 합성 휴무 11일이다.',Qualifications=['예외는 별도로 확인한다.'],Conditions=['사전 조건'],UnconfirmedItems=['기준일'],OriginalQuotes=[dict(BindingId='source',Source={k:v for k,v in source.items() if k not in ['SnapshotId','FileSha256','ContentHash']},SnapshotId='snapshot',FileSha256='file',Start=4,Text=original)])
        return [fact,candidate,snapshot,'gen',dict(EvidenceId='R01',Quote=summary),dict(Id='R01',Content=summary,RdfSource=dict(RuleId='r',DatasetVersionId='gen'))]

    def test_complete_reviewed_projection_passes(self):
        self.assertTrue(validate_fact(*self.fixture())['ApprovedSentencesPreserved'])

    def test_dropped_condition_qualification_or_unknown_is_rejected(self):
        for key in ['Qualifications','Conditions','UnconfirmedItems','OriginalQuotes']:
            data=self.fixture();data[0][key]=[]
            with self.subTest(field=key),self.assertRaises(ValueError):validate_fact(*data)

    def test_summary_as_original_pdf_quote_is_rejected(self):
        data=self.fixture();data[0]['OriginalQuotes'][0]['Text']=data[0]['Text']
        with self.assertRaises(ValueError):validate_fact(*data)

    def test_source_version_and_identity_cannot_be_rebound(self):
        for key in ['SnapshotId','FileSha256','BindingId','Start']:
            data=self.fixture();data[0]['OriginalQuotes'][0][key]=99 if key=='Start' else 'other'
            with self.subTest(field=key),self.assertRaises((ValueError,StopIteration)):validate_fact(*data)

    def test_approved_but_scope_blocked_rule_is_rejected(self):
        data=self.fixture();r=json.loads(data[1]['Structured']['RuleJson']);r['ReviewAnnotations']['ApplicabilityUnconfirmed']=True;data[1]['Structured']['RuleJson']=json.dumps(r)
        with self.assertRaises(ValueError):validate_fact(*data)

    def test_new_fact_without_adopted_claim_is_rejected(self):
        data=self.fixture();data[0]['EvidenceId']='R99'
        with self.assertRaises(ValueError):validate_fact(*data)

    def test_utf16_position_and_complete_continuations_are_verified(self):
        data=self.fixture();original=data[0]['OriginalQuotes'][0]['Text'];data[2]['Chunks'][0]['Content']='😀'+original
        quote=data[0]['OriginalQuotes'][0];quote['Start']=2
        self.assertEqual(2,units('😀'));validate_fact(*data)
        q=copy.deepcopy(quote);quote['Text']=original[:10];q['Text']=original[10:];q['Start']=2+units(original[:10]);data[0]['OriginalQuotes'].append(q)
        validate_fact(*data)
        data[0]['OriginalQuotes'].pop()
        with self.assertRaises(ValueError):validate_fact(*data)

    def test_version2_promotion_retains_all_approved_clauses_in_order(self):
        data=self.fixture();fact,candidate=data[:2]
        rule=json.loads(candidate['Structured']['RuleJson']);summary=rule['Summary']+' 다른 가지와는 또는 관계이다.'
        rule['Summary']=summary;candidate['Draft']['Summary']=summary;candidate['Structured']['RuleJson']=json.dumps(rule)
        data[4]['Quote']=summary;data[5]['Content']=summary
        fact['ProjectionVersion']=2
        fact['Text']='조건 충족 시 합성 휴무 11일이다(예외는 별도로 확인한다; 다른 가지와는 또는 관계이다).'
        fact['Qualifications']=[]
        validate_fact(*data)
        fact['Text']=fact['Text'].replace('또는','그리고')
        with self.assertRaises(ValueError):validate_fact(*data)

    def test_version2_cannot_add_unapproved_logic_or_negation(self):
        data=self.fixture();data[0]['ProjectionVersion']=2
        data[0]['Text']+=' 자동 금지가 아니다.'
        with self.assertRaises(ValueError):validate_fact(*data)


if __name__=='__main__':unittest.main()
