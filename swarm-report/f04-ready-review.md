# F-04.2 · Независимое ревью · Ship

25.12.2026. HEAD ветки feature/f04-ready и develop указывают на 77c64fe. Проверено рабочее дерево по `git diff develop` и `git ls-files --others --exclude-standard`. До ревью добавлено 11 файлов, изменено 12, удалено 0. С этим отчётом добавлено 12. Сопоставлены [план, PR 2](f04-battle-engine-plan.md#L127), [решения 2–4](../docs/ai/DECISIONS.md#L68) и [контракт](../docs/ai/CONTRACTS.md#f04-ready). Оба независимых прохода ревью не выявили дефектов в границах F-04.2.

## Результаты

| Проверка | Свидетельство |
|---|---|
| Миграция | [ShipId](../src/SpaceFleets.Contracts/ShipId.cs#L3) определён один раз. Состав FleetId и Number, равенство по значению и нумерация с 1 сохранены. ShipSnapshot и Formation также перенесены в Contracts. В существующих тестах F-03 изменён только импорт в BattleWorldGeometryTests. |
| Зависимости | Проверены SpaceFleets.slnx, проектные ссылки и состав Release *.deps.json. BattleEngine, BattleInit и Matchmaking зависят только от Contracts. LocalHost использует BattleInit, Contracts и Matchmaking. Интеграционный тест соединяет адаптер с движком. Обратных ссылок нет. |
| Передача мира | [FromWorld](../src/SpaceFleets.LocalHost/BattleReadyMapper.cs#L9) передаёт BattleCreated с участниками и профилем, ширину, высоту, размер флота, построение, отступ, скорость, радиус и seed. Передача исходных записей сохраняет ID, владельца, обе координаты, курс, скорость, радиус, активность и топливо в порядке F-03. |
| Одна расстановка | Единственный производственный вызов BattleWorld.Create остался в [WorldSetup](../src/SpaceFleets.BattleInit/WorldSetup.cs#L16). [Интеграционный тест](../tests/SpaceFleets.Integration.Tests/BattleReadyTests.cs#L17) проверяет идентичность записей через Assert.Same, один этап World и сохранение исходных настроек после смены значений по умолчанию. |
| Изоляция | [BattleState](../src/SpaceFleets.BattleEngine/BattleState.cs#L15) разделяет неизменяемые записи между снимками, выделяя новый рабочий массив на экземпляр. [Замена корабля](../tests/SpaceFleets.BattleEngine.Tests/BattleStateTests.cs#L12) меняет только одну рабочую копию. Другая копия, Ready и тик 0 сохраняют исходные значения. |
| Переходы F-03 | Во время Start приём приказов закрыт, после успешной передачи открыт, после Dispose снова закрыт. Привязки очищены, исходный снимок доступен, участие остаётся занятым. Это соответствует [порядку инициализации](../docs/ai/EVENTS.md). |

## Проверки и ограничения

Итоговая команда `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0. Release-сборка без ошибок и предупреждений, повторно прошли все 230 тестов.

Windows, SDK 10.0.402 x86, DOTNET_PROCESSOR_COUNT=2. `dotnet test SpaceFleets.slnx -c Release --no-restore -m:1` прошёл 230/230. BattleEngine 4, BattleInit 126, Contracts 6, Integration 29, LocalHost 8, Matchmaking 57. Проверка `git diff --check develop` прошла с предупреждениями о нормализации LF в CRLF.

Поведение F-03 проверено в репозитории после пересборки. Внешним клиентам перенесённых типов потребуется обновить импорт и пересобрать зависимости. Геометрия и профиль проверяются локальным F-03. Внешний импорт вручную собранного BattleReady, исполнение тиков и автоматический запуск движка не входят в PR 2. Покрытие повторно не измерялось.
