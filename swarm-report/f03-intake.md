# F-03.1. Регистрация боя и повторная доставка

Работа 21.12.2026 · Ветка `feature/f03-intake` · База `5be02fd` · [Запросы](../docs/ai/PROMPTS.md#f03-intake)

[PR #12](https://github.com/orlovf/space-fleets-team/pull/12) · Коммит `c1515ce` от 21.12.2026 · Слияние `95653d6` от 21.12.2026

[Файлов в PR](https://github.com/orlovf/space-fleets-team/pull/12/files) — 13 (добавлено 6, изменено 7, удалено 0).

**Ship — готово к человеческому ревью.** Выполнена первая подзадача [согласованного плана](f03-battle-init-plan.md). В solution включены [BattleInit](../src/SpaceFleets.BattleInit/SpaceFleets.BattleInit.csproj) с единственной ссылкой на Contracts и [проект xUnit](../tests/SpaceFleets.BattleInit.Tests/SpaceFleets.BattleInit.Tests.csproj). Обновлены прогресс, журнал, описание контрактов и состав решения.

[BattleInitializer](../src/SpaceFleets.BattleInit/BattleInitializer.cs) реализует IBattleInitializer. Хост должен передавать один экземпляр на все повторы. Проверка ключа, сравнение и запись выполняются под одной блокировкой словаря. GetBattle возвращает сохранённый неизменяемый снимок или null. Равный по BattleCreated.Equals повтор получает исходный BattleId. Любое изменение при занятом ключе вызывает [BattleConflictException](../src/SpaceFleets.BattleInit/BattleConflictException.cs) до проверки нового содержимого. По существующей логике DeliverBattle исключение даёт Failed. Статус Conflict у отправителя зарезервирован для ответа с чужим ID.

При первой доставке проверяются ID боя и группы, ровно два участника, разные непустые ID игроков, заявок и флотилий, заполненные BotId и Version, срок ровно 30 секунд от CreatedAt. Одинаковые ссылки на ботов допустимы. Проверка полноты профиля перенесена из RuleProfileCatalog в [RuleProfile.IsCompleteForV1](../src/SpaceFleets.Contracts/RuleProfile.cs) и используется обоими модулями. Правила проверки и структура снимка сохранены. Реестр не меняет порядок коллекций и не пересчитывает срок по текущим часам.

[Восемь тестов](../tests/SpaceFleets.BattleInit.Tests/BattleRegistrationTests.cs) охватывают некорректные данные вплоть до вложенных параметров, повторную корректную подачу после отклонения, независимость боёв, структурную копию через публичный порт, конфликты группы, срока, порядка участников, версии бота, профиля и значения параметра. Для 16 параллельных копий проверяется общий ID и сохранение одного экземпляра. Для двух конкурирующих профилей проверяется один успешный вызов, один конфликт и сохранение именно победившего снимка.

## Проверки

.NET SDK 10.0.300, PowerShell. В песочнице первая команда восстановления вернула код 1 без диагностики. Вне песочницы следующие команды прошли.

```powershell
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet build SpaceFleets.slnx --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f03-$([guid]::NewGuid())"
$env:Configuration='Release'; $env:ContinuousIntegrationBuild='true'; dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
```

Release-сборка завершена без ошибок и предупреждений. Проверка форматирования вернула код 0. Свежие отчёты OpenCover находятся в `$env:TEMP/space-fleets-f03-9d1258b4-556c-4515-a4d5-2129daaf154e`.

| Модуль | Тесты | Строки | Ветвления |
| --- | ---: | ---: | ---: |
| BattleInit | 8 | 38/38 | 38/38 |
| Contracts | 6 | 63/63 | 60/60 |
| Matchmaking | 55 | 400/400 | 160/160 |

Отдельный запуск `python3 .codex/hooks/harness_gate.py verify` прошёл, Debug-сборка и 69 тестов успешны. `git diff --check` прошёл с уведомлениями Git о преобразовании LF в CRLF для PROGRESS.md и PROMPTS.md.

Данные живут в памяти экземпляра. Подключения, фактическое истечение срока, Scope, игровые объекты и открытие приказов остаются следующими подзадачами. Сквозная доставка через реальный MatchmakingService предусмотрена в подзадаче 7. Файлы workflow.md и definition-of-done.md отсутствуют в docs/ai/rules этой ревизии.

## Повторная проверка после ревью · 21.12.2026

В этой итерации изменены четыре файла — тесты регистрации, журнал промптов, прогресс и отчёт. Производственный код сохранён. В обоих тестах StartTogether запускает выделенных исполнителей через TaskCreationOptions.LongRunning и TaskScheduler.Default. Barrier выпускает их только после прибытия всей группы. Лимит ожидания барьера составляет 10 секунд, ожидания Task.WhenAll через WaitAsync — 20 секунд. Искусственных задержек нет. Порядок исполнения после барьера зависит от планировщика, поэтому проверки допускают любого победителя.

Для 16 равных снимков все вызовы возвращают один BattleId, реестр хранит один из исходных экземпляров. Для двух разных профилей с общим BattleId проверяются один успех и один BattleConflictException. Повтор победителя подтверждается, повтор проигравшего снова отклоняется, ссылка на принятый снимок сохраняется.

Повторены приведённые выше команды восстановления, Release-сборки, форматирования и проверки покрытия. Сборка без ошибок и предупреждений, форматирование прошло. Все 69 тестов успешны, показатели таблицы подтверждены для каждого модуля. Новый каталог OpenCover — `$env:TEMP/space-fleets-f03-87d55f84-201d-43b0-9abd-e3c8ec2f04a5`. Команда `python3 .codex/hooks/harness_gate.py verify` прошла с 69 успешными тестами. Дополнительно пять раз выполнена команда

```powershell
dotnet test tests/SpaceFleets.BattleInit.Tests -c Release --no-build --no-restore --filter "FullyQualifiedName~BattleRegistrationTests.Concurrent"
```

Во всех пяти запусках прошли оба сценария, всего 10 из 10.

### Отложенные замечания ревью

- **P3 · F-03.7, интеграция.** [Matchmaking](../src/SpaceFleets.Matchmaking/MatchmakingService.Battles.cs#L12) и [BattleInit](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L11) независимо задают 30 секунд. Проверить доставку реального снимка через DeliverBattle, исходный ConnectDeadline и его сохранение при повторе. Если срок станет настраиваемым, согласовать единый источник значения.
- **P3 · F-03.2–6, границы блокировки.** [Accept](../src/SpaceFleets.BattleInit/BattleInitializer.cs#L49) держит общую блокировку при проверке снимка. При расширении сохранить атомарность переходов и выполнять внешние вызовы, создание Scope, ботов и запуск F-04 за пределами общей блокировки. Проверить доступность второго боя во время подготовки первого.
