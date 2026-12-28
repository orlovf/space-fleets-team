# F-05.5 · Приказ заправки и подготовка мира

28.12.2026 · Ветка `feature/f05-refuel-orders`, база `develop` на `116465e`. С отчётом добавлено 8 файлов, изменено 13, удалено 0. [План](f05-additional-rules-plan.md) · [Решения 16–23, 26–27](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-refuel-orders).

## Границы этапа

[Refuel](../src/SpaceFleets.Contracts/ShipOrder.cs) — приказ без параметров. Владелец и корабль определяются прежним ShipOrder. Значения Turn, StartMove и Fire остались 0, 1 и 2. Refuel получил 3. Остальные перечисления не менялись.

[BattleWorld](../src/SpaceFleets.BattleInit/BattleWorld.cs) создаёт один нейтральный заправщик по центру поля при наличии refuel v1 и fuel. [RefuelSettings](../src/SpaceFleets.Contracts/RefuelSettings.cs) проверяет stock, range и transfer, включая имена, единицы измерения и границы целых значений. [BattleReadyMapper](../src/SpaceFleets.LocalHost/BattleReadyMapper.cs) передаёт неизменяемый TankerSnapshot без изменения состава флотилий. Положение и остаток участвуют в сравнении и хешировании BattleReady и BattleSnapshot.

Подготовленный мир с заправщиком доступен для осмотра на тике 0. Публичный каталог сохранил четыре прежних профиля. [BattleRules.Matches](../src/SpaceFleets.BattleEngine/BattleRules.cs) не позволяет запустить мир с подставленным заправщиком. Фабрики передачи топлива, изменение остатков и событие «Корабль заправлен» отложены до F-05.6.

## Приём и повтор

[OrderInbox](../src/SpaceFleets.BattleEngine/OrderInbox.cs) использует список фаз для проверки доступности действия, порядка исполнения и квоты. С заправкой список имеет вид `Turn → Refuel → StartMove → Fire`. В фазе Refuel заявки сортируются по номеру корабля, при равном номере первой идёт сторона 0 на нечётных тиках и сторона 1 на чётных. Порядок других действий и порядок выдачи квитанций сохранены.

В штатных профилях корректно адресованный Refuel получает `UnsupportedAction` и переход «Приказ отклонен». Проверка стоит после проверки адресата, тика, принадлежности и активности, до резервирования слота. Новая квитанция отказа учитывается в квоте. Поиск прежней квитанции по ID предшествует проверке квоты. Равный повтор возвращает её без нового события, другое содержимое даёт Conflict.

## Контрольные сценарии

| Сценарий | Проверяемый результат |
|---|---|
| [Настройки](../tests/SpaceFleets.Contracts.Tests/RefuelSettingsTests.cs) и [расстановка](../tests/SpaceFleets.BattleInit.Tests/TankerWorldTests.cs) | Нулевой запас допустим. Отсутствие fuel, неверные единицы, пропуски, дубли, переполнение и неположительные дальность или лимит отклоняются. |
| [Снимки и допуск](../tests/SpaceFleets.Integration.Tests/RefuelReadyTests.cs) | Для поля 843,5 × 499 центр (421,75, 249,5), запас 300. Замена одного остатка на 299 нарушает равенство. Проверены запреты подбора, создания Scope, открытия тика, прямого шага и повтора. |
| [Идентификаторы](../tests/SpaceFleets.Contracts.Tests/ShipActionKindTests.cs) и [приём](../tests/SpaceFleets.BattleEngine.Tests/RefuelOrderTests.cs) | Отключённый приказ не запускает двигатель. Покрыты чужая сторона, неизвестный и неактивный корабль, старый и будущий тик, второй слот, повтор в следующем тике и конфликт. |
| Два корабля на сторону | Квоты 6 и 8. Проверены целый и дробный пакет, отказ до частичной регистрации, подача до предела, одиночное превышение, повтор и конфликт при полной квоте. |
| Порядок | При прямой и обратной подаче пакета из 16 действий порядок Refuel на первом тике A1, B1, A2, B2, на втором B1, A1, B2, A2. Список квитанций сохраняет исходную последовательность каждой стороны. |

Для режима 4N модульные тесты создают отдельный внутренний OrderInbox и закрывают пакет без его исполнения. Действующий BattleState открывает тики только для разрешённых профилей. Проверка 4N через реальный хост с выдачей топлива остаётся F-05.6.

## Команды проверок

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
$results=Join-Path $env:TEMP ("f05-refuel-orders-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release-сборка прошла без ошибок и предупреждений, форматирование и git diff прошли. Пройдены 15/15 тестов скриптов CI и 517/517 тестов .NET без пропусков, включая 21 новый случай. По проектам прошли BattleEngine 177, BattleInit 129, Contracts 32, Integration 114, LocalHost 8 и Matchmaking 57. Штатный `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. TRX и OpenCover сохранены в `%TEMP%\f05-refuel-orders-f5bc6001-29aa-457c-8261-e43b32c648d9`.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 700/700 | 428/428 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 202/202 | 174/174 |
| LocalHost | 247/247 | 90/90 |
| Matchmaking | 392/392 | 160/160 |

**Ship** — готово к человеческому ревью. Независимое статическое ревью не выявило замечаний по F-05.5.
