# F-04.8 · Передача сессии, сценарные боты и фабрики команд

26.12.2026 · `feature/f04-session` · [План](f04-battle-engine-plan.md) · [Решения 2–12 и 27–29](../docs/ai/DECISIONS.md) · [Контракт](../docs/ai/CONTRACTS.md#f04-session)

База сравнения — `origin/develop` и исходный HEAD `0c20bb0` (PR №30). С учётом отчёта добавлено 6 файлов, изменено 6, удалено 0.

## Как запустить бой

В подборе используется `LocalBattleSetup.Profiles`. Хост создаёт BotCatalog с конструкторами для закреплённых BotRef и одну фабрику для обслуживаемых боёв. Когда второе подключение вернуло Started, для этого BattleId вызывается PrepareAndStart.

```csharp
var factory = LocalBattleSetup.CreateFactory(bots);
using var game = LocalBattle.PrepareAndStart(initializer, battleId, factory, clock);
if (game is null)
    return;

var initial = game.CurrentSnapshot;
var first = game.Advance(1);
var receipts = game.LastReceipts;
```

Пример ограничен первым тиком. Владелец сохраняет LocalBattle на всё время игры и последовательно вызывает Advance. Для двух боёв можно чередовать вызовы. Хост отвечает за Dispose принятой сессии.

## Передача и владение

[LocalBattle](../src/SpaceFleets.LocalHost/LocalBattle.cs) использует единственную попытку [BattleInitializer.PrepareAndStart](../src/SpaceFleets.BattleInit/BattleInitializer.cs) из F-03. Вложенный адаптер IBattleStarter доступен только на время передачи. Инициализатор проверяет соответствие мира, порядок обеих привязок, участников и общий допуск. Адаптер проверяет профиль и типы ботов, получает фабрику команд из Scope и создаёт BattleState через BattleReadyMapper. Расстановка и привязка ботов повторно не выполняются.

Во время Start боты не опрашиваются. До возврата true приём закрыт. После возврата BattleInit открывает вход и фиксирует HandedOff. LocalBattle выдаётся вызывающему коду после проверки OrdersOpen. Если Start отказал, возвращается null. При исключении подготовки ошибка передаётся наружу. При обоих отказах BattleInit освобождает Scope и фиксирует PreparationFailed. Незавершённая передача не оставляет записи в хосте.

## Выполнение шага

1. Проверяются повторный вход, доступность сессии и номер тика. Для повтора последнего завершённого шага возвращается тот же снимок, предыдущие квитанции сохраняются. OpenTick отсеивает пропуски, старые номера и продолжение завершённого боя до опроса.
2. Обе стороны в порядке BattleCreated получают одну ссылку на неизменяемый снимок предыдущего тика, начиная с тика 0. [IScenarioBot.GetOrders](../src/SpaceFleets.LocalHost/IScenarioBot.cs) возвращает массив ShipOrder. Для LocalTestBot используется пустой пакет. Неизвестный тип бота отклоняется при передаче. Поддерживаются только доверенные локальные сценарии.
3. Хост берёт PlayerId из BotBinding.Context и направляет пакет через привязанный IOrderSink. Бот не получает ссылок на OrderInbox, Scope или изменяемый мир. Действуют проверки F-04.3, включая предел 3 × ShipsPerFleet и журнал повторов. LastReceipts группирует квитанции по фактическим отправителям, в том числе при подмене PlayerId в приказе.
4. После обоих пакетов один Advance движка выполняет игровые фазы и фиксирует снимок. При исключении до завершения шага вход закрывается. Приказы первой стороны не исполняются отдельно. Сохраняются предыдущие снимок и квитанции. Повторный вход в Advance и Dispose во время шага отклоняется с Busy.

## Профили и настройки

[LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs) публикует только basic v2 с пустыми правилами, как BattleFlow.Free. При сборке Scope полное несовпадение профиля с базовым вызывает NotSupportedException. Адаптер дополнительно проверяет профиль при передаче через стороннюю фабрику. Подготовительная конфигурация F-03 с пустой регистрацией fuel v1 остаётся доступна для старых тестов, запуск такого боя исключён.

В каждом Scope регистрируются отдельные фабрики Turn, StartMove, Fire и Move. После локальных подмен Initialize собирает MotionCommands из окончательных фабрик. При выполнении команды получают узкие адаптеры. BattleEngine по-прежнему зависит только от Contracts. Новая ссылка на BattleEngine добавлена в LocalHost.

## Проверка сценариев

| Сценарий | Наблюдаемый результат |
|---|---|
| Передача и общий снимок | Во время Bind вход закрыт. После HandedOff до первого шага число опросов равно нулю. На шагах 1 и 2 у обоих ботов совпадают ссылки на снимки 0 и 1. При исходном X = 120 корабль проходит позиции 125 и 130. |
| Подмена отправителя | Получены WrongPlayer, ForeignFleet и WrongBattle. Приказ второго бота с тем же Guid принят. Чужой выстрел не создан, допустимые приказы обеих сторон исполнены. |
| Отказ и исключение подготовки | Проверены профиль fuel, неподдерживаемый тип бота и отсутствие фабрики Commands. Получена фаза PreparationFailed, созданные боты освобождены. |
| Сбой второго пакета | Проверены исключение сценария и четыре приказа при одном корабле. Мир и квитанции остаются прежними. Повторная попытка не опрашивает ботов. |
| Повтор и терминал | Одиночный выстрел даёт победу на тике 28. Повтор возвращает тот же снимок, тик 29 отклоняется. Число вызовов сценария остаётся 28. |
| Два боя | Локальная подмена StartMove оставляет X = 150 в одном бою. Во втором корабль достигает 155 и после освобождения первого боя продолжает движение до 160. |

[Тесты передачи и опроса](../tests/SpaceFleets.Integration.Tests/LocalBattleTests.cs) · [Тесты каталога и фабрик](../tests/SpaceFleets.Integration.Tests/LocalBattleSetupTests.cs)

## Воспроизведение

PowerShell из корня проекта, SDK .NET 10.0.402 (x86).

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT="2"
$env:Configuration="Release"
$env:ContinuousIntegrationBuild="true"
dotnet --version
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore --filter FullyQualifiedName~LocalBattle
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results="$env:TEMP/space-fleets-f04-session-$([guid]::NewGuid())"
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check origin/develop
git status --short --untracked-files=all
$env:DOTNET_PROCESSOR_COUNT="1"
$env:MSBUILDDISABLENODEREUSE="1"
python3 .codex/hooks/harness_gate.py verify
```

## Итоговые проверки

Пройдены 11/11 новых интеграционных сценариев и 375/375 тестов .NET во всём решении. Сборка Release без ошибок и предупреждений, проверка форматирования и 15 тестов скрипта покрытия прошли. Итоговый каталог — `space-fleets-f04-session-581bfd5e-a111-42ae-85e4-f7edd2f2d1be`. Покрыто 100% измеряемых строк и ветвлений каждого производственного модуля.

| Проект | Тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 122 | 500/500 | 324/324 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 123/123 | 98/98 |
| Integration.Tests | 56 | — | — |
| LocalHost | 8 | 145/145 | 44/44 |
| Matchmaking | 57 | 399/399 | 160/160 |

Независимое статическое ревью кода и тестов — Ship без замечаний. В этом этапе Dispose вызывается владельцем явно. После финала или технического сбоя новые приказы не исполняются, а общий допуск F-03 закрывается при освобождении сессии. Автоматическая очистка, фиксация технических причин и передача результата в Matchmaking через механизм F-04.1 относятся к F-04.9.

`git diff --check origin/develop` и `python3 .codex/hooks/harness_gate.py verify` прошли. Харнесс повторно выполнил 375 тестов Release и записал результат для рабочего дерева с кодом выхода 0.

**Ship — готово к человеческому ревью в границах F-04.8.**
