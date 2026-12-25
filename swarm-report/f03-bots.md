# F-03.4. Создание и привязка тестовых ботов

Работа 21.12.2026 · Ветка `feature/f03-bots` · База `c1fccb3` · [Запросы](../docs/ai/PROMPTS.md#f03-bots)

[PR #15](https://github.com/orlovf/space-fleets-team/pull/15) · Коммит `f1a704d` от 21.12.2026 · Слияние `9c2bb67` от 21.12.2026

[Файлов в PR](https://github.com/orlovf/space-fleets-team/pull/15/files) — 9 (добавлено 5, изменено 4, удалено 0).

**Ship — готово к человеческому ревью.** Выполнена четвёртая подзадача [плана](f03-battle-init-plan.md). Использованы [правила переходов](../docs/ai/EVENTS.md) и [владение ресурсами F-03.3](f03-scope.md). Общие контракты, зависимости проектов и логика F-02 сохранены. Обновлены [прогресс](../docs/ai/PROGRESS.md) и [описание контрактов](../docs/ai/CONTRACTS.md).

## Подключение через IoC

[BotCatalog](../src/SpaceFleets.BattleInit/BotCatalog.cs) копирует каталог конструкторов. Ключ BotRef сравнивается по BotId и Version с учётом регистра. Неизвестная пара вызывает NotSupportedException. Значения каталога задаёт локальный хост. Пример для одной разрешённой версии и уже настроенных обработчиков правил

```csharp
var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
{
    [new BotRef("bot", "v1")] = () => new LocalTestBot()
});
var factory = new BattleScopeFactory(catalog.Register, rules);

// После ConnectionResult.Started
using var scope = initializer.CreateScope(battleId, factory);
var bindings = scope.Resolve(BotCatalog.Bindings);
```

Фабрику Scope используют повторно для разных боёв. При наличии других общих регистраций хост вызывает catalog.Register внутри общего делегата настройки. [BattleInitializer.Validate](../src/SpaceFleets.BattleInit/BattleInitializer.cs) получил видимость internal, чтобы прямой вызов каталога также проверял исходный снимок. Состав проверок не изменён.

Ключ Factory возвращает существующий делегат BotFactory<IBattleBot>. Его аргумента BotRef достаточно для выбора реализации. Ключ Bindings создаёт при инициализации Scope неизменяемый массив привязок в порядке участников снимка. Повтор Resolve возвращает тот же результат. Порядок подключений значения не имеет.

1. Для каждого участника вызывается фабрика с закреплённой ссылкой. Сразу после возврата Scope принимает экземпляр через Own. Совпадение экземпляров внутри пары отвергается до Bind. Между областями одной фабрики действует проверка владения F-03.3.
2. После получения обоих экземпляров наблюдатель при наличии получает Created («Боты созданы»). Каждому [IBattleBot](../src/SpaceFleets.BattleInit/BattleBots.cs) передаётся собственный BotContext с BattleId, PlayerId, FleetId и BotRef. После двух успешных Bind сообщается Bound («Боты привязаны»).
3. LocalTestBot хранит контекст в экземпляре, отклоняет повторную привязку и очищает ссылку при Dispose. ProbeOrder возвращает ForeignFleet для чужой флотилии и Closed для собственной. Приказы не накапливаются.

## Ошибки и границы

При сбое второго конструктора освобождается первый бот. При сбое второй привязки освобождаются оба в обратном порядке. Ресурсы, ещё не возвращённые из конструктора, очищает сам конструктор. При вызове через CreateScope сохраняется PreparationFailed без сообщения об отмене подключения. До согласования технического исхода игроки остаются заняты в F-02.

В дальнейшем конструктор каталога или локальная подмена Factory сможет возвращать адаптер сетевого бота с тем же Bind и Dispose. Транспорт, асинхронное подключение и тайм-ауты такого адаптера требуют отдельного решения. Пока используются доверенные локальные реализации. Мир, открытие входа, передача сессии и обработка приказов отложены. В примере Scope завершается в блоке владельца подготовки. На F-03.6 потребуется передать его вместе с готовой сессией.

## Самопроверка

[Основные тесты](../tests/SpaceFleets.BattleInit.Tests/BattleBotTests.cs) охватывают обратный порядок подключений, две версии, изменение исходного словаря, точное сравнение ссылок, локальную подмену, закрытый вход, чужую флотилию, два параллельных боя и попытку повторного использования занятого бота. [Тесты сбоев](../tests/SpaceFleets.BattleInit.Tests/BattleBotFailureTests.cs) проверяют журнал вызовов, отсутствие второй версии, исключение и null при создании, общий экземпляр, отказ второй привязки и отсутствие ложной отмены.

PowerShell, .NET SDK 10.0.300. Команды из корня проекта

```powershell
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
dotnet build SpaceFleets.slnx --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { exit $LASTEXITCODE }
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f03-$([guid]::NewGuid())"
$env:Configuration='Release'; $env:ContinuousIntegrationBuild='true'; dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleBot"
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

Результаты Release и покрытия по OpenCover из `$env:TEMP/space-fleets-f03-cea62f57-202b-47ac-81b2-3173c2892b90`

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 80 | 287/287 | 130/130 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

Сборка без предупреждений и ошибок, форматирование прошло. Все 141 тест прошли. Дополнительно выполнены пять успешных прогонов по 14 тестов ботов. git diff --check прошёл с предупреждением о преобразовании LF в CRLF в PROGRESS.md и PROMPTS.md. Указанные в AGENTS.md workflow.md и definition-of-done.md отсутствуют в этой ревизии.

Итоговая проверка `python3 .codex/hooks/harness_gate.py verify` завершилась с кодом 0. В Debug прошли сборка и 141 тест. Проверка зарегистрирована для текущего рабочего дерева.

Статическое ревью F-03.4 проводилось отдельно в ChatGPT по предоставленному исходному коду. Текст запроса не сохранился в доступных материалах.
