# F-05.9 · Столкновения с метеоритами

28.12.2026 · Ветка `feature/f05-meteor-contacts`, база `develop` на `fc39c70`. Вместе с отчётом добавлено 4 файла, изменено 13, удалено 0.

[Запрос](../docs/ai/PROMPTS.md#f05-meteor-contacts) · [План](f05-additional-rules-plan.md) · [Решения 9–15, 23–29](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-meteor-contacts)

## Хронология и потери

[FlightPath.FromMeteor](../src/SpaceFleets.BattleEngine/FlightPath.cs) передаёт в ContactTime путь до границы и долю тика выхода. [CollisionResolver](../src/SpaceFleets.BattleEngine/CollisionResolver.cs) объединяет допустимые пары перед сортировкой. Ракета поражает активный вражеский корабль, метеорит поражает активный корабль любой стороны. Пересечение ракеты и метеорита не расходует ни один из этих объектов. Заправщик и прочие пары в расчёт не входят.

При равном времени порядок задают тип источника (сначала ракета), его идентификатор и ShipId. Для метеорита сравниваются волна и индекс. Сохранено окно F-04 в 10⁻⁹ доли шага с округлением верхней границы на одно представимое значение наружу. Отсчёт начинается с первой живой пары. Группа собирается до применения потерь. Если цель выбыла раньше, второй источник может достичь следующей цели.

[События тика](../docs/ai/EVENTS.md) идут в порядке `MeteorCreated → ObjectsMoved → ObjectsDestroyed → итог`. При совместном ударе по одной цели возникают три события уничтожения. У ракеты и метеорита свои причины `RocketImpact` и `MeteorImpact`, у корабля причина первой пары. У каждого события один идентификатор погибшего объекта и общее время группы. Численное значение `RocketImpact` сохранено.

[MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) и [TickDraft](../src/SpaceFleets.BattleEngine/TickDraft.cs) сохраняют обрезанный путь удара с `Exited = false`. При совпадении удара с выходом побеждает удар. Обычный выход сохраняет путь без события потери. В следующий тик переходят только уцелевшие объекты. Базовые команды, геометрия ContactTime, расписание и расчёт исхода не менялись.

## Профили

[BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs) и [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs) открывают шесть профилей с метеоритами. Это `Meteors`, `FuelMeteors`, `MeteorsMissiles`, `FuelMeteorsMissiles`, `FuelMeteorsRefuel` и `FuelMeteorsMissilesRefuel`. Вместе с прежними доступны 12 сочетаний. Параметры сверяются с каталогом при сборке Scope и повторе. Правило заправки требует топлива.

## Сценарии приёмки

- [MeteorCollisionTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorCollisionTests.cs) проверяют обе очередности ударов, пролёт через цель, точное и близкое совпадение, отсутствие цепного расширения группы, перестановку обхода, одновременное поражение двух сторон одним метеоритом, игнорирование неактивных целей и касание в момент выхода на доле 0,5.
- [MeteorOutcomeTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorOutcomeTests.cs) проверяют обрезку обоих путей и продолжение полёта второго метеорита. На тике 1200 проверены три исхода с нулём, одной и двумя потерями кораблей. Удары на долях 0 и 1 дают взаимное уничтожение. Повтор шага сохраняет единственную публикацию.
- [MeteorProfileTests](../tests/SpaceFleets.Integration.Tests/MeteorProfileTests.cs) сравнивают Scope и повтор всех шести профилей до первой волны. В полном профиле при seed 2 после подбора и запуска на тике 126 два метеорита уничтожают оба последних корабля. Хост и повтор дают одинаковые снимки. Четыре события потери, неизменный запас заправщика и одна доставка результата подтверждены.
- [MeteorFlightTests](../tests/SpaceFleets.BattleEngine.Tests/MeteorFlightTests.cs) сохраняют регрессии F-05.8 и проверку отключённого правила. Первый целевой прогон выявил ошибку тестовой расстановки. При X = 480 и 520 ракета поражала второй корабль в тесте порядка фаз. При X = 477 и 523 корабли вне полос метеоритов и вне досягаемости первого шага ракеты.

Независимое статическое ревью выявило P3 при явной передаче тех же параметров в ином порядке. После проверки полноты и канонизации параметров рецензент подтвердил исправление. Добавлена [регрессия прямого вызова](../docs/ai/GOTCHAS.md).

## Команды проверки

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-restore --filter FullyQualifiedName~Meteor
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
$results=Join-Path $env:TEMP ("f05-meteor-contacts-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Первая целевая проверка дала 26/27 до исправления расстановки. Полный прогон после него дал 567/567. После изменения по P3 Release-сборка прошла без ошибок и предупреждений, форматирование и проверка diff успешны. Прошли 15/15 тестов скриптов CI и 568/568 тестов .NET без пропусков. Добавлено 19 случаев относительно develop. По проектам прошли BattleEngine 216, BattleInit 129, Contracts 34, Integration 124, LocalHost 8 и Matchmaking 57. Финальные TRX и OpenCover сохранены в `%TEMP%\f05-meteor-contacts-a37a4840-fa68-40a8-95b1-dff7181461e0`.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 853/853 | 500/500 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 213/213 | 178/178 |
| LocalHost | 261/261 | 94/94 |
| Matchmaking | 392/392 | 160/160 |

`python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. **Ship** — готово к человеческому ревью.
