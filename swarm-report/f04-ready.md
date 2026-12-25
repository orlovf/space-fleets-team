# F-04.2. Передача мира и начальное состояние боя

25.12.2026 · ветка `feature/f04-ready` · база `77c64fe` (PR №23). [Запрос](../docs/ai/PROMPTS.md) · [План, PR 2](f04-battle-engine-plan.md#последовательность-pr) · [Решения 2–7](../docs/ai/DECISIONS.md#f04-working).

## Изменения

Добавлено 11 файлов, изменено 12, удалено 0. В solution включены BattleEngine и BattleEngine.Tests. Обновлены ссылки LocalHost и Integration.Tests, импорт типов в проверке геометрии F-03, [контракт](../docs/ai/CONTRACTS.md#f04-ready), описание стека, индекс Memory Bank, прогресс и журнал промптов.

1. Общие [ShipId](../src/SpaceFleets.Contracts/ShipId.cs), [ShipSnapshot](../src/SpaceFleets.Contracts/ShipSnapshot.cs) и Formation перенесены из BattleInit в Contracts. Состав полей и нумерация с 1 сохранены. Внешним потребителям прежнего пространства имён потребуется обновить импорт и пересобрать проект.
2. [BattleReadyMapper.FromWorld](../src/SpaceFleets.LocalHost/BattleReadyMapper.cs) переносит из готового BattleWorld исходный BattleCreated и снимок настроек. Сохраняются размеры, число кораблей, построение, отступ, стартовая скорость, радиус и seed. Массив неизменяемых снимков передаётся в порядке F-03. Повторного создания мира, расхода ресурсов и обращения к генератору нет.
3. [BattleReady](../src/SpaceFleets.Contracts/BattleReady.cs) и BattleSession используют общий начальный тик 0. [BattleSnapshot](../src/SpaceFleets.Contracts/BattleSnapshot.cs) фиксирует BattleId, Tick и Ships. Равенство и хеширование используют содержимое упорядоченных коллекций.
4. [BattleState](../src/SpaceFleets.BattleEngine/BattleState.cs) сохраняет Ready и InitialSnapshot. Каждый экземпляр получает отдельный внутренний массив. Неизменяемые записи кораблей можно разделять, замена записи меняет только рабочую копию. Доступ к внутреннему массиву для проверки изоляции предоставлен тестовой сборке.

## Приёмка

| Сценарий | Свидетельство |
|---|---|
| Мир F-03 → LocalHost → BattleEngine | [Интеграционные тесты](../tests/SpaceFleets.Integration.Tests/BattleReadyTests.cs) провели реальные заявки через Matchmaking и BattleInit. Проверены оба профиля, две стороны по два корабля, скорость 12,5, радиус 16,75, seed −71. Изменение настроек после регистрации сохранило закреплённый мир. |
| Жизненный цикл F-03 | Внутри Start преобразование мира и построение состояния оставляют вход закрытым. После передачи вход открыт, Dispose закрывает его и освобождает ботов. Снимок остаётся доступен, участие сохраняется. Стадия World выполнена один раз. |
| Параметры кораблей | Проверены принадлежность, порядок и сохранение каждого исходного ShipSnapshot по ссылке. Топливо без ограничения остаётся null, в профиле fuel остаётся 5. Механика расхода не запускалась. |
| Независимость и равенство | [Тесты движка](../tests/SpaceFleets.BattleEngine.Tests/BattleStateTests.cs) заменяют корабль в одной копии, меняя координаты, курс, скорость, активность и топливо. Исходные данные, оба начальных снимка и второй рабочий мир сохраняются. Равные копии имеют равные хеши, перестановка кораблей меняет снимок. |
| Отказы | Проверены отсутствие мира, обязательных данных и участников, ошибочный размер флота, повтор владельца, чужой FleetId, неверный номер и порядок кораблей. |
| Зависимости | У BattleEngine единственная ссылка на Contracts. LocalHost использует BattleInit, Contracts и Matchmaking. Интеграционный тест соединяет адаптер с движком напрямую. |

## Проверки

PowerShell, SDK 10.0.402 (x86). PATH изменён только для процесса проверок.

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet list src/SpaceFleets.BattleEngine/SpaceFleets.BattleEngine.csproj reference
dotnet list src/SpaceFleets.LocalHost/SpaceFleets.LocalHost.csproj reference
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f04-ready-$([guid]::NewGuid())"
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Release-сборка прошла без ошибок и предупреждений, форматирование успешно. Все 15 тестов скрипта покрытия прошли. Свежие отчёты OpenCover в `space-fleets-f04-ready-a1425c49-ca0b-4517-9d2a-b361d628a1ca` подтвердили 100% измеряемых строк и ветвлений каждого модуля.

| Проект | Тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 4 | 28/28 | 28/28 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 81/81 | 72/72 |
| Integration.Tests | 29 | — | — |
| LocalHost | 8 | 49/49 | 18/18 |
| Matchmaking | 57 | 399/399 | 160/160 |

В Release прошли 230 из 230 тестов .NET, включая 7 новых. В Debug команда `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0, повторно прошли все 230 тестов. `git diff --check` прошёл, Git предупредил о нормализации LF в CRLF для CONTRACTS.md, PROGRESS.md и PROMPTS.md.

## Границы и ревью

**Ship — готово к человеческому ревью в границах F-04.2.**

Независимое статическое ревью не выявило блокеров. Замечание P3 к [ValidateRoster](../src/SpaceFleets.BattleEngine/BattleState.cs#L25) касается ручной сборки BattleReady с недопустимой геометрией или профилем. Доверенная граница закреплена в CONTRACTS. В текущей цепочке F-03 уже проверяет эти данные. Перед внешним импортом потребуется их проверка на входе.

В F-04.2 подготовлено состояние до первого шага. Приём приказов, исполнение тиков, добавление статуса и событий в снимок и подключение хоста к жизненному циклу остаются в следующих PR.
