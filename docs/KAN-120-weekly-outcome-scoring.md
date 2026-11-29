# KAN-120 주간 도전 결과와 개인 최고점

서버가 확인한 결과만 `WeeklyOutcomeRecorder.RecordAsync`에 전달한다. 호출자는 [KAN-116](https://gametithe.atlassian.net/browse/KAN-116)에서 발급한 기록을 사용하고, 제출 진위와 접수 기한은 [KAN-126](https://gametithe.atlassian.net/browse/KAN-126)에서 확인한다.

- [KAN-61](https://gametithe.atlassian.net/browse/KAN-61) 검증판의 점수는 성공 기본 1000, 보스 500, 남은 정수초당 2와 등급별 반출 가치 10·25·60·140·300의 합이다. 회수 목록에는 이번 런에서 새로 획득해 귀환 때 실제 반출한 개인 무기만 전달한다. 발급 후보의 `RulesVersion`에는 해당 `WeeklyScoringRules.Version`을 사용한다. 점수 항목이 달라지면 버전도 달라지므로 새 회차 후보에서 반영한다. 이미 고정된 조건과 설정 버전이 맞지 않을 때는 신규 기록을 보류하며, 기존 영수증은 그대로 조회할 수 있다.
- 성공 귀환이 시도의 만료와 같거나 늦으면 유효하지 않다. 실패는 0점으로 별도 영수증을 저장하고 주간 최고점은 유지한다. 동점은 기록 달성 시각, 검증된 제출 UUID 순으로 선택한다. 다음 UTC 월요일의 시도는 새 회차에 속한다.
- 결과는 계정과 발급 시도별로 한 번 확정한다. 응답을 받지 못하면 동일 시도 ID를 재조회한다. 이미 저장한 결과는 원래 점수를 반환한다. 다른 시도에 사용한 제출 UUID는 재사용할 수 없다.
- 결과와 최고점은 동일한 Cloud Save Protected 문서 `weekly_outcomes_v1_<환경 UUID N 형식>`에서 함께 갱신한다. 기존 쓰기 잠금으로 갱신하고 경합하면 다시 읽는다. 환경의 계정 준비 단계가 `{"AccountId":"<PlayerID>","Outcomes":[],"PersonalBests":[]}`와 유효한 잠금을 발급 전 준비해야 한다. [Cloud Save 쓰기 잠금](https://docs.unity.com/en-us/cloud-save/concepts/write-locks)

로컬 재현은 `dotnet test Server/WeeklyChallenge.Tests/WeeklyChallenge.Tests.csproj -c Release`로 한다. 실패 0점, 최고점 보존, 응답 유실과 재조회, 월요일 경계, 동점 및 쓰기 경합을 검증한다. 현재 클라이언트용 제출 엔드포인트는 KAN-126에 남아 있다. [KAN-120](https://gametithe.atlassian.net/browse/KAN-120)
