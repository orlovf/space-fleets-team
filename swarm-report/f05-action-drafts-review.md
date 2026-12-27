# F-05.2 · Независимое ревью

27.12.2026 · **Ship** для человеческого ревью. Замечаний P0–P2 нет. Проверено рабочее дерево `feature/f05-action-drafts` относительно `develop` (`2677d99`), включая 7 изменённых и 5 новых файлов до записи ревью. Учтена независимая статическая проверка. [План](f05-additional-rules-plan.md) · [Решения 24–27](../docs/ai/DECISIONS.md#f05-working) · [Реализация](f05-action-drafts.md).

## P3 · Замена Fire теряет контекст приказа

[BattleRules.cs, 31–32](../src/SpaceFleets.BattleEngine/BattleRules.cs#L31), [ActionPipeline.cs, 39](../src/SpaceFleets.BattleEngine/ActionPipeline.cs#L39). При внутренней регистрации ActionPart&lt;IWeapon&gt; с ReplacesBase = true выполнить два выстрела одного корабля с разными OrderId. Фабрика замены получает только IWeapon. RocketId передан в пропущенную базовую фабрику. Из ShooterId, координат и курса восстановить ID приказа нельзя. MotionStep проверяет наличие Pending, но не соответствие ID.

До подключения первой такой замены передать ей RocketId через типизированный контекст или запретить замену Fire, оставив проверки и списания. Проверить два разных ID и отклонение неверного ID без публикации ракеты. Вывод получен чтением кода. Публичный basic v2 замен не регистрирует, штатный Fire получает правильный ID. Для текущего этапа исправление не блокирует приёмку.

## Сверка поведения

| Критерий | Что подтверждено |
|---|---|
| 24. Команды и порядок | В diff отсутствуют изменения MotionCommands.cs, MoveCommand.cs и FireCommand.cs. В ActionPipeline сначала исполняются проверки, затем единственная основная команда, затем списания. Сортировка внутри стадий по приоритету и RuleId через Ordinal. CompositeCommand останавливается на false. Фабрики создают команды до исполнения проверок, поэтому изменять состояние следует только в Execute. |
| 25. Владение и сборка | BattleRules создаёт цепочки один раз для набора фабрик. Повтор Writes в одном действии и две замены дают исключение до тика. Пустая цепочка возвращает исходную команду. Scope и ключи F-05.1 сохранены. Движок не получил зависимости от контейнера, хоста или ботов. |
| 26. Изоляция данных | TickDraft копирует массивы кораблей и Run, отдельно хранит события и запуски. ShipMotionAdapter и ShipWeaponAdapter служат черновиками одной попытки. В боевое состояние попадают только результаты успешного шага. Реальные ресурсы и их списания ещё не подключены. |
| 27. Отказ и исключение | При отказе первого Move восстанавливается скорость и заменяется событие запуска. Поворот на 90° и одна ракета сохраняются. При позднем отказе Fire ракета и путь отсутствуют, корабль достигает Y = 245. При исключении обеих цепочек вход закрывается, сохраняется прежний снимок. |
| Путь и диспетчеризация | Move получает сам адаптер с IPathRecorder. После отказа у стены остаются X = 624, скорость 20 и один шаг Run. Повторная попытка доходит до X = 625 с EndFraction = 0,5 и сбрасывает Run. В MotionStep есть отдельный case StartMove. Повреждённый внутренний пакет не включает двигатель. |

## Достаточность проверок

[ActionPipelineTests](../tests/SpaceFleets.BattleEngine.Tests/ActionPipelineTests.cs) проверяют ровно одно создание и исполнение базы по счётчику и следу команд. [ActionDraftTests](../tests/SpaceFleets.BattleEngine.Tests/ActionDraftTests.cs) проверяют реальные действия, точечный откат, исключения и путь. В совокупности 13 новых сценариев достаточны для текущего профиля. Однократность исполнения подтверждена непосредственно на общей цепочке и чтением вызовов Move и Fire. Само количество ракет не доказывает однократность, поскольку повторный Launch перезаписал бы Pending. Проверки будущих ресурсных портов и замен с реальными правилами остаются за пределами F-05.2.

Повторно выполнены Release-сборка SDK 10.0.107 без предупреждений и ошибок, форматирование, 15 тестов Python и полный прогон CI. Успешны 452/452 теста без пропусков, включая 151 BattleEngine и 104 интеграционных. Существующие тесты F-04 и F-05.1 сохранены. По свежему OpenCover все измеряемые точки покрыты.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 622/622 | 388/388 |
| BattleInit | 403/403 | 180/180 |
| Contracts | 158/158 | 120/120 |
| LocalHost | 235/235 | 86/86 |
| Matchmaking | 392/392 | 160/160 |

```sh
DOTNET_PROCESSOR_COUNT=2 MSBUILDDISABLENODEREUSE=1 Configuration=Release ContinuousIntegrationBuild=true EnableProjectDataOnBuild=false UseSharedCompilation=false dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
Configuration=Release ContinuousIntegrationBuild=true dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 .github/scripts/check_coverage_modules.py --results /tmp/space-fleets-ci.T4KZXk3g-results
python3 -m unittest discover -s .github/scripts
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

## 27.12.2026 · Контрольное ревью P3

**Ship. P3 закрыто.** [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs#L33) передаёт ID каждой попытки в FireContext, включая замену. [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs#L138) сравнивает ID до записи запуска и события. [FireTests](../tests/SpaceFleets.BattleEngine.Tests/FireTests.cs#L23) проверяют два приказа одного корабля и возврат старого ID. При ошибке второй тик не опубликован и вход закрыт. Публичный контракт и порядок композиции сохранены. Независимая статическая проверка замечаний не выявила. Повторный Release-прогон прошёл, 454/454 теста, 100% измеряемых строк и ветвлений каждого модуля.
