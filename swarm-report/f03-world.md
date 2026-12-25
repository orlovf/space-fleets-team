# F-03.5. Создание игрового мира

Работа 21.12.2026 · Ветка `feature/f03-world` · База `9c2bb67` · [Запросы](../docs/ai/PROMPTS.md#f03-world)

[PR #16](https://github.com/orlovf/space-fleets-team/pull/16) · Коммит `d267546` от 21.12.2026 · Слияние `8d59c16` от 22.12.2026

[Файлов в PR](https://github.com/orlovf/space-fleets-team/pull/16/files) — 12 (добавлено 6, изменено 6, удалено 0).

**Ship — готово к человеческому ревью.** Реализован пятый этап [плана F-03](f03-battle-init-plan.md). Обновлены [прогресс](../docs/ai/PROGRESS.md) и [описание контрактов](../docs/ai/CONTRACTS.md). Общие типы Contracts, зависимости проектов и F-02 сохранены.

## Настройки и создание через Scope

Хост передаёт неизменяемые [BattleSetupOptions](../src/SpaceFleets.BattleInit/BattleSetupOptions.cs) в конструктор [BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs). При первом Accept реестр сохраняет ссылку на текущие настройки вместе с BattleCreated. Замена SetupOptions применяется к следующим регистрациям. Равный повтор, в том числе до начала подготовки, возвращает прежний BattleId. [BattleScopeFactory](../src/SpaceFleets.BattleInit/BattleScopeFactory.cs) регистрирует сохранённые настройки в отдельной области боя.

Пример сборки с уже настроенными каталогом ботов и обработчиками правил

```csharp
var setup = new WorldSetup();
var factory = new BattleScopeFactory((scope, battle) =>
{
    bots.Register(scope, battle);
    setup.Register(scope, battle);
}, rules);

// После ConnectionResult.Started
using var scope = initializer.CreateScope(battleId, factory);
var world = scope.Resolve(WorldSetup.World);
```

[WorldSetup](../src/SpaceFleets.BattleInit/WorldSetup.cs) явно разрешает BotCatalog.Bindings до создания мира. Даже при обратном порядке регистраций сначала завершаются обе привязки. Сигнатура WorldFactory<BattleWorld>(BattleCreated) сохранена. Фабрика получает настройки из своей области. Результат сверяется со снимком и настройками боя до сообщения «Объекты инициализированы» через необязательный обработчик. Повтор Resolve возвращает тот же мир.

При ошибке конфигурации, ресурсов или фабрики сборка прерывается. Механизм [F-03.3](f03-scope.md) освобождает ранее созданные ресурсы, включая [ботов](f03-bots.md). Реестр фиксирует PreparationFailed. Отмена подключения не отправляется. Пока команда не согласовала технический исход, участники остаются занятыми в F-02.

## Геометрия и состояние

[BattleWorld](../src/SpaceFleets.BattleInit/BattleWorld.cs) хранит исходный BattleCreated, настройки и ImmutableArray<ShipSnapshot>. Тип снимка обозначает корабль. Внутри боя ShipId состоит из FleetId и номера от 1, PlayerId берётся из той же записи участника. Уникальность следует из проверки различных FleetId при приёме и последовательной нумерации. Порядок участников в снимке определяет стороны независимо от порядка их подключений.

| Сторона | X | Y при трёх кораблях | Курс | Скорость |
| --- | ---: | --- | ---: | ---: |
| Первая | 150 | 150, 300, 450 | 0° | 0 |
| Вторая | 850 | 150, 300, 450 | 180° | 0 |

По умолчанию поле 1000 × 600, радиус 20. На позиции i из N высота центра равна (Height / (N + 1)) × i. Координаты X равны SideInset и Width − SideInset. Все корабли активны. Проверяются конечность чисел, положительные размеры, количество и радиус, неотрицательная скорость, возможность разместить оба строя и размер массива. Достаточно проверить края поля, расстояние между колоннами и соседние строки по фактически вычисленным координатам. Расстояние по диагонали всегда не меньше горизонтального. Стоимость проверки и создания линейна по числу кораблей.

## Локальные решения и граница F-04

- Реализован единственный согласованный вариант Formation.Mirror. Настройки позволяют менять геометрию, количество и скорость. Неизвестный вариант построения отклоняется. Координаты и скорость имеют тип double. Касание границы и соседнего диска допускается.
- Источник seed в BattleCreated отсутствует. До согласования контракта хост задаёт целочисленный Seed в настройках, по умолчанию 0. Расстановка не использует генератор. Смена seed сохраняет геометрию, сам seed доступен вместе с миром.
- Тестовое правило fuel версии 1 задаёт целую неотрицательную capacity в units. Ноль означает пустой запас. При отсутствии правила Fuel равен null, то есть ограничение выключено. Баланс и единицы требуют согласования в F-05. Снаряды и дополнительные механики отсутствуют.
- Снимки содержат только данные. На F-03.6 предстоит согласовать их передачу вместе с профилем, настройками и начальным тиком 0. В F-04 владелец цикла сможет создать рабочее состояние из снимков и предоставить командам узкие адаптеры положения, курса и других возможностей. Сессию и Scope предстоит передавать только при успешном старте. В примере выше локальный владелец освобождает их сам. Приём приказов закрыт.

## Самопроверка до исправления округления

[Тесты геометрии](../tests/SpaceFleets.BattleInit.Tests/BattleWorldGeometryTests.cs) проверяют обе расстановки, ID, принадлежность, касание, пересечения, границы, округление и некорректные значения. [Тесты подготовки](../tests/SpaceFleets.BattleInit.Tests/BattleWorldSetupTests.cs) проверяют повтор Accept после смены настроек на 600 × 400 и один корабль на сторону, порядок этапов, воспроизведение, параллельные бои, топливо, подмену фабрики и очистку ботов при ошибках.

PowerShell, .NET SDK 10.0.300. Команды из корня проекта

```powershell
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet build SpaceFleets.slnx --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f03-$([guid]::NewGuid())"
$env:Configuration='Release'; $env:ContinuousIntegrationBuild='true'; dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleWorld"
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Release-сборка без ошибок и предупреждений. Форматирование прошло. Штатный скрипт подтвердил 100% измеряемых строк и ветвлений. Отчёты OpenCover и TRX находятся в `$env:TEMP/space-fleets-f03-6c2132f7-8467-4cb8-ba54-61eebc0b66d9`.

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 102 | 381/381 | 178/178 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

Три дополнительных прогона по 22 теста мира прошли. git diff --check прошёл с предупреждением о преобразовании LF в CRLF для PROGRESS.md и PROMPTS.md. Указанные в AGENTS.md файлы workflow.md и definition-of-done.md отсутствуют в этой ревизии.

Итоговая проверка `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0. Сборка Debug и все 163 теста прошли. Проверка зарегистрирована для рабочего дерева.

## Повторная проверка геометрии и профилей топлива 21.12.2026

В PowerShell на .NET SDK 10.0.300 до правок по отдельности запущены два новых теста. Оба воспроизвели ошибки.

```powershell
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-restore --filter "FullyQualifiedName~TenTangentRows"
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-restore --filter "FullyQualifiedName~WorldAndDemoMove"
```

[Тест касания](../tests/SpaceFleets.BattleInit.Tests/BattleWorldGeometryTests.cs) ожидал 20 кораблей. Проверка выдала `System.ArgumentException: Insufficient space between rows. (Parameter 'Height')`. При умножении высоты на округлённую долю 3/11 третий центр получался 119.99999999999999. Теперь RowStep сначала делит 440 на 11, затем Row умножает шаг 40 на номер. Проверены все центры от 40 до 400 в обоих строях. Границы и расстояния между фактическими координатами проверяются без допуска. Math.BitDecrement для высоты 440 и Math.BitIncrement для радиуса 20 по отдельности приводят к отказу.

[Совместный тест](../tests/SpaceFleets.BattleInit.Tests/BattleScopeProfileTests.cs) выявил отсутствие capacity в демонстрации F-03.3. Раньше она передавала только cost и требовала ровно один параметр. Теперь обработчик демонстрационной команды находит cost по имени, а мир получает начальный запас из capacity. При capacity=5 и cost=1 после тестового действия у копии остаётся 4, начальный снимок сохраняет 5. Игровая реализация расхода отложена до F-05.

[Примеры F-01](../tests/SpaceFleets.Contracts.Tests/RuleProfileTests.cs) и [профили F-02](../tests/SpaceFleets.Matchmaking.Tests/MatchSelectionTests.cs) используют capacity в units. [Создание боя](../src/SpaceFleets.Matchmaking/MatchmakingService.Battles.cs) передаёт выбранный профиль группы. Каталог проверяет структуру и сортирует параметры. Семантика fuel остаётся в BattleInit. Профиль без fuel означает отсутствие лимита. Для включённого fuel v1 по-прежнему требуется capacity. Одного cost недостаточно. Общие контракты и код чтения стартового запаса не менялись.

Временный проект вне репозитория использовал Release-сборки трёх модулей. Для каждого варианта он подал две заявки, подтвердил группу, доставил BattleCreated через DeliverBattle, подключил обоих игроков и разрешил WorldSetup.World после привязки ботов. Во всех трёх мирах созданы шесть кораблей. Без правил запас не ограничен. При capacity=5 и при паре cost=1, capacity=5 запас каждого корабля равен 5. Дополнительные команды проверки

```powershell
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-restore --filter "FullyQualifiedName~TenTangentRows|FullyQualifiedName~WorldAndDemoMove"
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleWorld|FullyQualifiedName~BattleScopeProfile"
dotnet run --project "$env:TEMP/f03-fuel-19069d32-52a6-4cae-bf55-2b76fa08c3d3/Probe.csproj" -c Release
```

Повторены штатные команды из раздела самопроверки. Обе регрессии и 30 тестов мира и профилей прошли. Release-сборка, форматирование и git diff --check прошли. Свежие отчёты находятся в `$env:TEMP/space-fleets-f03-a27a5eee-5f80-4363-ada5-2ed23f2be483`.

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 104 | 382/382 | 178/178 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

Итоговый запуск `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Сборка Debug и все 165 тестов прошли.

Статическое ревью F-03.5 проводилось отдельно в ChatGPT по предоставленному исходному коду. По его итогам в Codex поступил [запрос на исправление геометрии и совместимости профилей топлива](../docs/ai/PROMPTS.md#f03-world-fix).
