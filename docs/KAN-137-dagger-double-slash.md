# KAN-137 단검 순간 연속 베기

일반 무기 카탈로그의 1등급 dagger에 DaggerDoubleSlash를 연결한다. 폐성 전투의 수동 스킬 실행기는 실제 장착 실물과 조준 방향을 확인하고 스킬을 발동한다. 각 타격은 발동 당시 고정 원점에서 현재 유효 표적과 실제 타일 벽의 가시선을 다시 검사한다. [KAN-137](https://gametithe.atlassian.net/browse/KAN-137) · [KAN-58](https://gametithe.atlassian.net/browse/KAN-58) · [KAN-60](https://gametithe.atlassian.net/browse/KAN-60)

- 두 타격은 발동 즉시와 110ms 뒤에 같은 방향의 부채꼴을 한 번씩 검사한다. 반경 1.2유닛과 각도 90°는 검증용 값이며 경계를 포함한다.
- 타격마다 피해 17과 별도 피해 적용 ID를 사용한다. 각 타격은 같은 표적을 한 번 처리한다. 두 번째 타격 전에 적이 범위에서 벗어나거나 사망하면 해당 타격이 빗나간다.
- 발동 시 실물별 4.8초와 기존 공용 0.8초의 재사용 대기 시간을 쓴다. 도중에 다른 무기로 전환해도 두 번째 타격은 최초 단검 실물과 발동 위치를 유지한다.
- 폐성 전투는 런 종료 판정을 먼저 처리한다. 후속 타격에는 원래 예정 시각과 실제 관측 시각을 함께 기록한다. 지연된 프레임의 유효한 타격은 현재 관측 시각으로 적 피해 처리기에 전달한다. 마감 정각이나 그 이후, 이미 종료됐거나 교체된 런에서는 남은 타격이 취소된다.

## 실제 씬 재현

폐성 로비에서 단검을 장착하고 출격한다. 실제 전투 HUD의 스킬 버튼을 적 쪽으로 끌어 놓고 즉시와 후속 피해를 확인한다. 기존 단검의 기본 연속 타격과는 별개의 동작이다. [KAN-138](https://gametithe.atlassian.net/browse/KAN-138) · [KAN-176](https://gametithe.atlassian.net/browse/KAN-176) · [KAN-193](https://gametithe.atlassian.net/browse/KAN-193)

~~~powershell
unity test . --mode EditMode --filter ProjectWeapon.DaggerSkill.Tests.DaggerDoubleSlashTests --output "$env:TEMP/KAN-137-dagger-skill.xml" --timeout 300
unity test . --mode PlayMode --filter ProjectWeapon.DaggerSkill.Tests.DaggerDoubleSlashHudTests --output "$env:TEMP/KAN-137-dagger-hud.xml" --timeout 300
~~~

EditMode는 실제 카탈로그·스킬 실행기·피해 수신기에서 반경과 각도, 피해 적용 횟수와 시각, 표적 진입·이탈, 장비 전환, 쿨다운과 마감 경계를 검증한다. PlayMode는 실제 로비에서 두 무기를 장착하고 폐성 보스에게 터치 드래그를 사용한다. 기본 공격 사거리 밖에서 두 타격을 구분하고, 장비 전환·이동 뒤 늦은 후속 피해와 마감 정각 취소를 확인한다.
