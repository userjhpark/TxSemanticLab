# 합성 RDF/RDFS 조건 관계 예제

사내 사실을 사용하지 않는 첫 번째 검증 예제다. schema.ttl은 클래스/관계 정의, asserted.ttl은 임의 식별자의 합성 사실이다. 운영 후보·승인 저장소나 질의 답변에 연결하지 않는다.

- requiresCondition: 필수 조건 관계
- hasAlternativeCondition: 대안 조건 관계
- 두 관계는 relatedCondition의 하위 속성이다. 상위 관계로 조회해도 필수/대안 구분은 원래 관계로 유지한다.
- RequiredCondition/AlternativeCondition → Condition → ReviewConcept의 클래스 소속을 전파한다.

subproperty.rq 및 subclass.rq를 dotNetRDF 로컬 그래프에서 반복 실행해 고정점까지 총 6트리플을 추가한다. 이는 두 가지 명시적인 RDFS 규칙의 부분 구현이며 일반 RDFS 또는 OWL 추론기를 뜻하지 않는다. 대안 조건을 필수 조건으로 변경하지 않고, 휴가 일수나 자격을 생성하지 않는다. 그래프에 사실이 없다고 권리가 없음을 추론하지 않는다.

검증: ConditionOntologyExampleTests. 별도 패키지 추가 없이 기존 dotNetRDF를 사용한다. 모델 호출/외부 URI 조회/사내 자료 입력은 없다. 실제 RDF 승인이나 규정의 의미 정확성 검증과 분리한다.
