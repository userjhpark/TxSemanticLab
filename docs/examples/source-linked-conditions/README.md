# 원문 연결 조건·효과 RDFS 검토 스키마

이 폴더의 schema.ttl은 비공개 사실을 포함하지 않는 공통 검토 어휘다. 실제 후보·조건·효과·인용문은 로컬 Data/reviews 아래에 둔다. 기존 condition-links의 하위 클래스/속성 예제를 확장했다.

CandidateRule의 하위 타입은 일수/신청/원칙/개시 선택/개시 예외를 구분한다. RequiredCondition과 AlternativeCondition을 별도로 표현하고 relatedCondition으로 함께 탐색한다. SourceSpan은 조건과 효과를 원문 인용에 연결한다. 효과의 숫자는 정수, 유급 여부는 boolean으로 저장한다.

requiredSemantics=AllOf, alternativeSemantics=OneOf, modality 및 overridesRule는 사람이 검토할 의미를 보존하는 주석이다. RDFS 관계 전파만으로 논리 조건 평가·예외 우선순위·산술·달력 계산·승인 처리를 수행할 수 없다. 데이터 부재로 권리 부재를 추론하지 않는다.

후보 TTL은 승인 전용 운영 네임스페이스와 분리되며 자동 로드하지 않는다. 현 승인 계약의 요약/출처와 상세 조건·효과 구조의 승인·실행은 별도 과제다. 실제 로컬 검증 결과와 경계는 docs/Article50-condition-review-20261113.md를 참조한다.


EffectQualification은 특정 효과의 적용 범위를 표현한다. DefeasiblePrinciple의 IncludeEventDay를 특수 개시 Rule과 연결해 조건이 맞을 때만 강제하지 않도록 명시하고 Continuous는 유지한다. 원칙 전체를 overridesRule로 제거하지 않는다. 적용 범위/트리거/효과/원문 연결은 JSON과 TTL에 함께 기록하며 상세 검증은 docs/Article50-agreed-candidates-v2-20261113.md를 참조한다. 이는 후보 그래프의 검토 의미이고 운영 예외 판단 엔진이나 승인 상태를 만들지 않는다.
