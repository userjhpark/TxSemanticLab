"""Diagnostic source-grounding audit; never reads gold phrases or changes a score."""
import argparse,json,re,hashlib,unicodedata
from pathlib import Path


def read(p):return json.loads(Path(p).read_text(encoding='utf-8-sig'))
def units(s):return len(s.encode('utf-16-le'))//2
def slice_units(s,start,count):return s.encode('utf-16-le')[start*2:(start+count)*2].decode('utf-16-le')
def require(ok,message):
    if not ok:raise ValueError(message)
def validate_fact(fact,candidate,snapshot,generation,claim,evidence):
    require(candidate['Status']=='Approved' and not candidate['NeedsSourceRefresh'],'Unapproved/stale fact')
    rule=json.loads(candidate['Structured']['RuleJson'])
    require(fact['ApprovalGeneration']==generation==evidence['RdfSource']['DatasetVersionId'],'Fact generation changed')
    require(fact['EvidenceId']==claim['EvidenceId']==evidence['Id'] and fact['RuleId']==candidate['Draft']['RuleId']==evidence['RdfSource']['RuleId'],'Fact evidence identity changed')
    require(claim['Quote']==candidate['Draft']['Summary']==rule['Summary']==evidence['Content'],'Fact did not originate in adopted approved summary')
    sentences=re.split(r'(?<=\.)\s+',rule['Summary'])
    version=fact.get('ProjectionVersion',1)
    context=fact.get('SubjectContext')
    projection=version
    if version==3:
        require(context is not None,'Missing source subject context')
        projection=2 if any(re.search(r'(?:또는|그리고)\s*관계|자동\s*금지',text) for text in sentences[1:]) else 1
    else:require(context is None,'Unexpected subject context on old projection')
    if projection==1:
        expected_lead,expected_qualifications=sentences[0],sentences[1:]
    elif projection==2:
        last=max((i for i,text in enumerate(sentences) if re.search(r'(?:또는|그리고)\s*관계|자동\s*금지',text)),default=-1)
        require(last>0,'Version2 requires an existing approved logical qualifier')
        expected_lead=sentences[0].rstrip('.')+'('+'; '.join(text.rstrip('.') for text in sentences[1:last+1])+').'
        expected_qualifications=sentences[last+1:]
    else:raise ValueError('Unknown factual text projection version')
    if version==3:
        articles=[]
        for binding in rule['SourceBindings']:
            node=next(c for c in snapshot['Chunks'] if c['ProvisionId']==binding['ProvisionId']);seen=set()
            while node['Kind']!=3:
                require(node['ChunkId'] not in seen,'Cyclic source ancestry');seen.add(node['ChunkId'])
                node=next(c for c in snapshot['Chunks'] if c['ChunkId']==node['ParentChunkId'])
            articles.append(node)
        require(articles and len({a['ChunkId'] for a in articles})==1,'Ambiguous subject ancestry')
        article=articles[0];header=article['Content'].split('\n')[0].rstrip('\r')
        match=re.fullmatch(r'제\s*(\d+)\s*조(?:\s*의\s*\d+)?\s*[(（]([^）)]+)[)）]\s*',header)
        require(match and int(match[1])==article['ArticleNo'] and match[2].strip()==article['ArticleTitle'],'Invalid subject heading')
        require(article['ContentHash']==hashlib.sha256(re.sub(r'\s+',' ',unicodedata.normalize('NFC',article['Content'])).strip().encode('utf-8')).hexdigest(),'Subject source hash mismatch')
        require(article['ArticleTitle'] not in expected_lead,'Duplicate subject projection')
        require(context['BindingId']=='source-article-heading' and context['Start']==0 and context['Text']==header,'Subject excerpt changed')
        require(context['SnapshotId']==snapshot['SnapshotId'] and context['FileSha256']==snapshot['FileSha256'],'Subject snapshot changed')
        require(context['Source']=={k:article[k] for k in ['DocumentId','Revision','ProvisionId','FileName','PageStart','PageEnd']},'Subject source identity changed')
        expected_lead=header+': '+expected_lead
    require(fact['Text']==expected_lead and fact['Qualifications']==expected_qualifications,'Reviewed summary/qualification omitted or rewritten')
    require(fact['Conditions']==[c['Label'] for c in rule['Conditions']],'Reviewed condition omitted or added')
    review=rule.get('ReviewAnnotations',{})
    require(not review.get('ApplicabilityUnconfirmed',False),'Blocked rule projected as fact')
    require(fact['UnconfirmedItems']==[x['Label'] for x in review.get('UnconfirmedItems',[])],'Unconfirmed item omitted or rewritten')
    bindings={b['BindingId']:b for b in rule['SourceBindings']}
    require(set(bindings)=={q['BindingId'] for q in fact['OriginalQuotes']},'Original binding missing or invented')
    for bid,binding in bindings.items():
        quotes=[q for q in fact['OriginalQuotes'] if q['BindingId']==bid]
        chunk=next(c for c in snapshot['Chunks'] if c['ProvisionId']==binding['ProvisionId'])
        source=next(s for s in candidate['Draft']['Sources'] if s['ProvisionId']==binding['ProvisionId'])
        require(source['ContentHash']==chunk['ContentHash'] and source['SnapshotId']==snapshot['SnapshotId'] and source['FileSha256']==snapshot['FileSha256'],'Bound source changed')
        pos=chunk['Content'].find(binding['Quote']);require(pos>=0,'Approved binding not in snapshot')
        offset=units(chunk['Content'][:pos])
        require(''.join(q['Text'] for q in quotes)==binding['Quote'],'Literal binding continuation omitted/replaced')
        for quote in quotes:
            require(quote['SnapshotId']==snapshot['SnapshotId'] and quote['FileSha256']==snapshot['FileSha256'],'Quote document version changed')
            expected={k:source[k] for k in ['DocumentId','Revision','ProvisionId','FileName','PageStart','PageEnd']}
            require(quote['Source']==expected,'Original quote source metadata changed')
            require(quote['Start']==offset and 0<units(quote['Text'])<=240,'Invalid original quote position/length')
            require(slice_units(chunk['Content'],offset,units(quote['Text']))==quote['Text'],'Original quote differs from snapshot')
            offset+=units(quote['Text'])
    return {'RuleId':fact['RuleId'],'LiteralOriginalQuotes':len(fact['OriginalQuotes']),
            'Conditions':len(fact['Conditions']),'UnconfirmedItems':len(fact['UnconfirmedItems']),
            'ApprovedSentencesPreserved':True,'SnapshotQuoteBindingsValid':True}


def audit(root):
    root=Path(root).resolve();repo=Path.cwd()
    require(root.is_relative_to((repo/'Data').resolve()),'Private local Data root required')
    after=read(root/'evaluation-after/results.json');before=read(root/'evaluation-before/results.json')
    require(len(after['Observations'])==60 and len(before['Observations'])==60,'Incomplete actual observations')
    approval=read(root/'approval-verification.json');generation=approval['AfterGeneration']
    pointer=next((repo/'Data/approved/article58-v3-20261114/Data/RDF/Workflow').rglob('current.json'))
    require(read(pointer)==generation,'Live approval changed')
    state=read(pointer.parent/'versions'/generation/'state.json');candidates={c['Draft']['RuleId']:c for c in state['Candidates']}
    snapshot=read(repo/'Data/verification/article58-approval/20261114/reviewed-inputs/source-snapshot.json')
    require(snapshot['SnapshotId']==after['SnapshotId'] and snapshot['FileSha256']==after['FileSha256'],'Wrong document snapshot')
    rows=[];changed=0;displayed_quotes=0;old_characters=0;lead_characters=0
    baseline={(o['ConfigurationId'],o['CaseId'],o['Repetition']):o for o in before['Observations']}
    for obs in after['Observations']:
        ex=obs['Execution'];require(ex is not None,'Missing new execution')
        rdf=ex['Rdf'];facts=rdf.get('Facts',[])
        displayed_quotes+=len({(q['Source']['DocumentId'],q['Source']['ProvisionId'],q['Start'],q['Text']) for f in facts for q in f['OriginalQuotes']})
        require(len(facts)==len(rdf['Claims']),'Adopted fact projection absent or duplicated')
        require(len({f['EvidenceId'] for f in facts})==len(facts),'Duplicate fact evidence')
        for fact in facts:
            claim=next(c for c in rdf['Claims'] if c['EvidenceId']==fact['EvidenceId'])
            evidence=next(e for e in rdf['Evidence'] if e['Id']==fact['EvidenceId'])
            detail=validate_fact(fact,candidates[fact['RuleId']],snapshot,generation,claim,evidence)
            rows.append({'Configuration':obs['ConfigurationId'],'CaseId':obs['CaseId'],**detail})
            old_characters+=units(claim['Quote']);lead_characters+=units(fact['Text'])
        require(not ex['Pdf'].get('Facts',[]),'RDF facts leaked into PDF answer')
        require(ex['Integrated'].get('Facts',[])==facts,'Integrated facts dropped, mixed or rewritten')
        old=baseline[(obs['ConfigurationId'],obs['CaseId'],obs['Repetition'])]['Execution']
        changed+=bool(facts and not old['Rdf'].get('Facts',[]))
    result={'ActualAfterObservations':60,'NewSeparatedRdfAnswers':changed,'GroundedFacts':len(rows),
            'OriginalQuoteExcerpts':sum(r['LiteralOriginalQuotes'] for r in rows),
            'DistinctDisplayedOriginalQuotes':displayed_quotes,
            'MeanApprovedSummaryCharacters':old_characters/len(rows) if rows else None,
            'MeanFactLeadCharacters':lead_characters/len(rows) if rows else None,
            'ApprovedConditionsPreserved':sum(r['Conditions'] for r in rows),
            'UnconfirmedAnnotationsPreserved':sum(r['UnconfirmedItems'] for r in rows),
            'AllOriginalBindingsAndContinuationsVerified':True,'AllApprovedSummarySentencesPreserved':True,
            'FactTextIncludedInOfficialScore':False,'IndependentHumanSemanticAccuracy':False,
            'NewFreeModelParaphrases':0,'GoldPhraseAliasesAdded':False,'NoPersonalEligibilityOrAutomaticScopeInference':True}
    (root/'fact-separation-cases.json').write_text(json.dumps(rows,ensure_ascii=False,indent=2),encoding='utf-8')
    (root/'fact-separation-audit.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
    print(json.dumps(result,ensure_ascii=False));return result


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);audit(p.parse_args().root)
