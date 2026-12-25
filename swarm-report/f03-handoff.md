# F-03.6. Передача сессии и открытие приёма приказов

Работа 22.12.2026 · Ветка `feature/f03-handoff` · База `8d59c16` · [Запросы](../docs/ai/PROMPTS.md#f03-handoff)

[PR #17](https://github.com/orlovf/space-fleets-team/pull/17) · Коммит `bdd3b17` от 22.12.2026 · Слияние `465a12b` от 22.12.2026

[Файлов в PR](https://github.com/orlovf/space-fleets-team/pull/17/files) — 13 (добавлено 4, изменено 9, удалено 0).

**Ship — готово к человеческому ревью.** Реализован шестой этап [плана](f03-battle-init-plan.md). Существующая ветка отставала от develop на два коммита без собственных изменений. Перед реализацией выполнены `git switch feature/f03-handoff` и `git merge --ff-only develop`. Ветка перемещена с 9c2bb67 на 8d59c16. Новых коммитов нет.

## Точка входа

Хост настраивает [BotCatalog](../src/SpaceFleets.BattleInit/BotCatalog.cs), [WorldSetup](../src/SpaceFleets.BattleInit/WorldSetup.cs) и каталог обработчиков правил. Общую фабрику он использует для всех боёв. Пример для локального получателя starter

```csharp
var factory = new BattleScopeFactory((scope, battle) =>
{
    bots.Register(scope, battle);
    world.Register(scope, battle);
}, rules);

if (initializer.Connect(battleId, playerId) == ConnectionResult.Started)
{
    bool accepted = initializer.PrepareAndStart(battleId, factory, starter);
    // false означает отказ получателя. Повторный запуск исключён.
}
```

[BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs) использует единственную попытку создания Scope из [F-03.3](f03-scope.md). Прямой вызов CreateScope оставлен для изолированных задач, где вызывающий сам освобождает область. В полном сценарии его отдельно не вызывают. До Started и после отмены передача запрещена. Повтор, конкурентный вызов и повторный вход из Start получают InvalidOperationException. Повторная доставка BattleCreated не сбрасывает попытку.

## Граница с F-04

[IBattleStarter.Start(BattleSession)](../src/SpaceFleets.BattleInit/BattleSession.cs) возвращает bool. Локальный порт находится в BattleInit. Выбор сохраняет зависимость BattleInit только от Contracts и позволяет проверить передачу с живыми ресурсами до согласования общего снимка BattleReady. Отдельная копия данных мира не создаётся.

| Часть сессии | Использование получателем |
| --- | --- |
| InitialTick | Начальный тик 0 |
| World.Battle | Исходный BattleCreated с участниками, флотилиями и SelectedProfile |
| World.Options, World.Ships | Настройки, seed и неизменяемые снимки для создания рабочего состояния F-04 |
| Bindings | Две привязки в исходном порядке участников |
| Scope | Доступ владельца сессии к локальным зависимостям и фабрикам |
| OrdersOpen | Состояние общего входа для обеих сторон |

Фабрики, привязка, подготовка мира, Start и Dispose выполняются вне блокировки реестра. До Start сверяются исходные данные мира, сохранённые настройки, число привязок, идентичность области, боя и участников. Реестр не хранит живую сессию.

### Порядок переходов

1. Второе своевременное подключение даёт Started. Для ожидающих боёв по-прежнему требуется внешний Expire по [правилам F-03.2](f03-connections.md).
2. После успешных «Боты созданы» и «Боты привязаны» создаётся мир. Вход закрыт в процессе привязки, при сообщении «Объекты инициализированы» и во время Start.
3. Получатель проверяет сессию синхронно. При true он обязуется принять её. После возврата из Start и до возврата из PrepareAndStart BattleInit атомарно открывает общий вход обеих сторон и фиксирует [HandedOff](../src/SpaceFleets.BattleInit/BattlePhase.cs) без повторного ожидания блокировки реестра. Этот переход соответствует «Прием приказов открыт» в [EVENTS](../docs/ai/EVENTS.md). Внешний обработчик после принятия не вызывается.
4. Получатель начинает работу после открытия и отвечает за Dispose сессии. [BattleScope](../src/SpaceFleets.BattleInit/BattleScope.cs) первым действием закрывает вход, затем освобождает ресурсы в обратном порядке. Повторная очистка безопасна. Фаза HandedOff остаётся признаком состоявшейся передачи.

[BotContext.ProbeOrder](../src/SpaceFleets.BattleInit/BattleBots.cs) привязан к бою и участнику. Для чужой флотилии всегда возвращается ForeignFleet, для своей до открытия и после Dispose возвращается Closed. Значение null разрешает доступ своей стороне. Пробная проверка не создаёт очередь, не исполняет команду и не выдаёт квитанцию о доставке.

### Сбои

При false получатель ничего не сохраняет. Подготовка возвращает false после очистки. При исключении до принятия ошибка передаётся вызывающему. [Фабрика](../src/SpaceFleets.BattleInit/BattleScopeFactory.cs) и шаг передачи используют общий Rollback для сохранения исходной причины при ошибке очистки. Повторное открытие досрочно освобождённой сессии запрещено. Во всех этих случаях сохраняется PreparationFailed. Отмена подключения, победа и ничья не публикуются. До согласования восстановления игроки остаются заняты в F-02.

## Что согласовать перед F-04

- Утвердить границу модулей. Для отдельной сборки F-04 хост может реализовать IBattleStarter как адаптер. Состав переносимого BattleReady и место общего порта требуют решения команды. Живой Scope и ботов не следует сериализовать.
- Подтвердить тик 0, правила передачи владения, синхронное подтверждение и запрет сохранять сессию при отказе. Пока предполагается доверенный локальный получатель. При потере ответа в ненадёжном канале потребуется другой протокол.
- Определить формат приказов, квитанций и повторов, проверку принадлежности конкретного корабля и целевого тика, закрытие при завершении боя. Тики, движение, поворот, столкновения и исходы относятся к F-04.
- Согласовать InitializationFailed или восстановление участия после технической ошибки. Contracts и поведение F-02 в этой ветке сохранены. Сквозная интеграция с MatchmakingService предусмотрена в F-03.7.

## Самопроверка до ревью

[Тестовый получатель и сценарии передачи](../tests/SpaceFleets.BattleInit.Tests/BattleHandoffTests.cs) проверяют состав сессии, порядок, допуск флотилий, отказы, исключения, несогласованные снимки, однократное освобождение и сбои на каждой стадии. [Конкурентные тесты](../tests/SpaceFleets.BattleInit.Tests/BattleHandoffConcurrencyTests.cs) синхронизируют восемь вызовов. Отдельный сценарий останавливает первый Start и проверяет повторную доставку, Expire и успешную передачу другого боя до продолжения первого. Ожидания ограничены, искусственных задержек нет.

PowerShell, .NET SDK 10.0.300. Команды из корня проекта

```powershell
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet build SpaceFleets.slnx --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f03-$([guid]::NewGuid())"
$env:Configuration='Release'; $env:ContinuousIntegrationBuild='true'; dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleHandoff"
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Release-сборка прошла без ошибок и предупреждений. Все 184 теста успешны. Скрипт подтвердил 100% измеряемых строк и ветвлений каждого модуля. TRX и OpenCover сохранены в `$env:TEMP/space-fleets-f03-d082e2f0-ac50-4295-890b-2ddb8d0cbf75`.

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 123 | 434/434 | 198/198 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

Форматирование и пять дополнительных прогонов по 19 тестов передачи прошли. git diff --check прошёл с предупреждением о преобразовании LF в CRLF для PROGRESS.md и PROMPTS.md. Указанные в AGENTS.md workflow.md и definition-of-done.md отсутствуют в этой ревизии. Обновлены [прогресс](../docs/ai/PROGRESS.md) и [описание контрактов](../docs/ai/CONTRACTS.md).

Итоговая проверка `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0. Сборка Debug и все 184 теста прошли. Проверка зарегистрирована для рабочего дерева.

## Исправление двух P2 после ревью 22.12.2026

### Воспроизведение

PowerShell, .NET SDK 10.0.300, Microsoft.NETCore.App 10.0.8. До исправления [регрессионный тест](../tests/SpaceFleets.BattleInit.Tests/BattleHandoffConcurrencyTests.cs) запускался командой

```powershell
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release -f net10.0 --no-restore --filter "FullyQualifiedName~BattleHandoffConcurrencyTests.InterruptedCompletion"
```

Второй Accept удерживает монитор реестра в управляемом вызове TimeProvider. Получатель на выделенном потоке запрашивает Thread.CurrentThread.Interrupt() непосредственно перед ответом или исключением. Так следующее блокирующее ожидание прерывается. Тайм-ауты ограничивают ожидание теста. Проверка требует завершить передачу ещё до выхода из другого Accept.

| Ответ получателя | Фаза до исправления | Проверенное поведение после исправления |
| --- | --- | --- |
| true | PreparationFailed | HandedOff, оба бота остаются привязаны, вход открыт. После Dispose получателем фаза остаётся HandedOff. |
| false | Preparing | Возвращается false, фиксируется PreparationFailed, вход закрыт и боты освобождены. |
| FormatException | Preparing | Фиксируется PreparationFailed, боты освобождены, вызывающему передан исходный экземпляр исключения. |

До изменения кода упали все три случая. После исправления та же команда прошла для всех трёх. Проверены запрет повтора и состояние обоих контекстов до очистки тестом.

### Завершение без ожидания реестра

[BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs) по-прежнему резервирует ScopeClaimed под монитором. Из Preparing тайм-аут уже невозможен, а повторная попытка отклоняется. Только владелец попытки публикует результат. При отказе или исключении он записывает PreparationFailed через volatile и освобождает ресурсы. При исключении Rollback сохраняет исходную ошибку, включая случай дополнительной ошибки очистки.

Успешная ветвь вынесена за пределы обработчика отката. BattleEntry публикует volatile-ссылку на [OrderGate](../src/SpaceFleets.BattleInit/BattleSession.cs). В нём хранится только целое число без ссылок на ресурсы. Один CompareExchange открывает общий вход и делает видимой фазу HandedOff. Dispose добавляет признак закрытия через Interlocked.Or и сохраняет факт открытия. Досрочно освобождённая получателем сессия не открывается. Общие контракты не менялись.

Гарантия касается завершения передачи, которое больше не ждёт общий монитор. Прерывания произвольного блокирующего кода внутри пользовательского Dispose остаются ответственностью реализации ресурса.

### Итоговые проверки

Повторены восстановление пакетов, Release-сборка и штатный скрипт покрытия из раздела самопроверки. Свежие отчёты TRX и OpenCover сохранены в `$env:TEMP/space-fleets-f03-3a54810c-3649-4d78-b31e-a38363689e71`.

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 126 | 433/433 | 202/202 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

После исправления переноса строки в тесте повторная проверка форматирования и Release-сборка прошли без ошибок. git diff --check прошёл с прежними предупреждениями об окончаниях строк. Десять последовательных запусков следующей команды дали по 34 успешных теста.

```powershell
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleHandoff|FullyQualifiedName~BattleIngressTests"
```

Итоговый запуск `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Сборка Debug и все 187 тестов прошли.
