# F-06.1 · История завершённых боёв в памяти

29.12.2026 · ветка `feature/f06-history` · база `develop` на `c02039482082dc18a8a4a635be7fbea4da5ca803` после [PR #50](https://github.com/orlovf/space-fleets-team/pull/50).

[Запрос](../docs/ai/PROMPTS.md#f06-history) · [План](f06-end-to-end-plan.md#f06-history) · [Правила подбора](../docs/ai/DECISIONS.md#L38) · [Технические причины и исходы](../docs/ai/DECISIONS.md#f04-working) · [Контракт](../docs/ai/CONTRACTS.md#f06-history).

## Реализация

В [InMemoryMatchHistory](../src/SpaceFleets.LocalHost/InMemoryMatchHistory.cs) одному BattleId соответствует один неизменяемый BattleResult и признак Recorded. Чтение через [IMatchHistory](../src/SpaceFleets.Matchmaking/IMatchHistory.cs) симметрично по PlayerId. В истории учитываются победы и обе причины ничьей независимо от профиля, версии бота и порядка сторон. Другой экземпляр истории имеет собственный словарь.

| Операция с одним результатом | Ответ | Встреч AB | Состояние получателя |
|---|---|---:|---|
| Первый внутренний Stage | Applied | 1 | Ожидает записи |
| Равная копия через Stage | Duplicate | 1 | Ожидает записи |
| Первый Record через [IBattleResultSink](../src/SpaceFleets.LocalHost/IBattleResultSink.cs) | Applied | 1 | Записан, даже если ответ потерялся |
| Повтор Record или Stage | Duplicate | 1 | Записан |
| Корректная альтернатива с тем же ID | Conflict | 1 | Оригинал сохранён |
| Невалидный вход для того же ID | Invalid | 1 | Оригинал сохранён |

Прямой первый Record также допустим. Перед сравнением проверяются идентификаторы, состав, привязки ботов, форма ключа профиля, диапазон тика, причина и победитель. Участники проверяются по тем же условиям, что при [регистрации боя](../src/SpaceFleets.BattleInit/BattleInitializer.cs). История не зависит от актуального каталога исполняемых профилей. Для уже сыгранного боя важны сохранённые ключ и версия.

Для повторов используется [BattleResult.Equals](../src/SpaceFleets.Contracts/BattleResult.cs#L14). Сравнение включает порядок участников, вложенные значения, причину, финальный тик, победителя и исходное время. Регистрация не сбрасывает выполненную запись, при первом Record после Stage сохраняется ссылка на исходный результат. Признак Recorded проверяется по наблюдаемому переходу Applied → Duplicate. Отдельный метод чтения внутреннего флага не понадобился.

## Свидетельства приёмки

В [InMemoryMatchHistoryTests](../tests/SpaceFleets.LocalHost.Tests/InMemoryMatchHistoryTests.cs) восемь случаев, в [MatchHistoryValidationTests](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs) пять. Для внутреннего Stage тестовой сборке открыт [InternalsVisibleTo](../src/SpaceFleets.LocalHost/SpaceFleets.LocalHost.csproj) по образцу BattleEngine.

- Проверены пустая история, изоляция экземпляров, AB = BA = 2, AC = CA = 1 и BC = AA = 0. Повтор с другим массивом участников и новыми объектами BotRef возвращает Duplicate. Изменения каждого поля проверяются отдельно, в том числе две разные причины ничьей на тике 1200.
- [Проверка выбора](../tests/SpaceFleets.LocalHost.Tests/InMemoryMatchHistoryTests.cs#L72) вызывает существующий [MatchSelector](../src/SpaceFleets.Matchmaking/MatchSelector.cs#L38) для трёх неизменных заявок. С пустой историей выбирается B. После регистрации AB, записи и её повтора выбирается C. При добавлении AC обе встречи учтены по одному разу, поэтому снова выигрывает более ранняя заявка B. Отдельно проверены численные значения счётчиков.
- Потеря ответа моделируется игнорированием результата первого Record. [Повтор](../tests/SpaceFleets.LocalHost.Tests/InMemoryMatchHistoryTests.cs#L105) сохраняет единицу. Конфликт до и после записи не заменяет оригинал и не подтверждает ещё не выполненную запись.
- Отклонены пустые и повторяющиеся ID, неполные привязки, неинициализированный массив, неизвестная причина, чужой победитель и несогласованный тик. Вход проверяется и для уже принятого ID. [Техническое завершение](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs#L84) не даёт BattleResult. Отмена подключения идёт через отдельный BattleTermination. В прежних [тестах отмены](../tests/SpaceFleets.Integration.Tests/CancellationTests.cs) и [сценарии хоста](../tests/SpaceFleets.Integration.Tests/BattleJourneyTests.cs) этот путь сохраняется без игрового результата.

## Проверка чувствительности

В отдельный каталог `%TEMP%/f06-history-check-eccde55d-e385-47fe-b06a-be6b81581ddf` распакованы src, tests, Directory.Build.props и global.json из git archive HEAD. Поверх добавлены текущие два исходника, два файла тестов и изменённый проект LocalHost. Для каждого режима заново взят исходный текст InMemoryMatchHistory и внесена только указанная подмена. Постоянные тесты и рабочий исходник при этом не менялись.

| Режим | Подмена | Упало из 13 | Что выявило ошибку |
|---|---|---:|---|
| control | Без изменений | 0 | Прошли все случаи |
| duplicate | Вместо Duplicate вернуть Applied | 11 | Повтор записи, включая потерю ответа |
| pending | Пропускать записи без Recorded | 3 | Счёт до Record и выбор соперника |
| double | Считать записанную встречу дважды | 7 | Точные счётчики и выбор при равной истории |
| ordered | Учитывать только прямой порядок пары | 2 | Запросы AB и BA |
| conflict | Принять конфликт за Duplicate | 3 | Изменение полей и причины ничьей |
| disabled | Всегда возвращать ноль встреч | 8 | Выбор на одинаковых заявках и прямой подсчёт |

В каждой временной сборке запускалась команда `dotnet test tests/SpaceFleets.LocalHost.Tests --no-restore -c Release -m:1 --filter "FullyQualifiedName~MatchHistory" --logger "trx;LogFileName=$mode.trx" --results-directory $dir` после восстановления зависимостей. По TRX все шесть искажений обнаружены тестами. Ошибок компиляции и пустых выборок нет.

## Самопроверка и границы

Противоречий с согласованным планом и текущими контрактами не обнаружено. Зависимости производственных проектов, Matchmaking, BattleInit, BattleEngine, Contracts и BattleHost не изменены. По сравнению с develop добавлено пять файлов и изменено пять, удалений нет. В подсчёт включены этот отчёт, индекс Memory Bank и три документа docs/ai.

История рассчитана на одного последовательного владельца. Средняя стоимость обращения по ID — O(1), подсчёта для пары — O(H), памяти — O(H) для H сыгранных боёв. Нет отдельного индекса пар, блокировок и восстановления после перезапуска. В F-06.4 отправителю предстоит хранить состояние попыток независимо от Recorded. В F-06.5 хост будет вызывать Stage до очистки сессии. В этой ветке проверена граница получателя, включая прямой вызов селектора. Результаты реальных боёв автоматически в историю пока не направляются.

## Команды и результаты

Windows, PowerShell, SDK 10.0.300 и Microsoft.NETCore.App 10.0.8. Команды из корня. Для actionlint использован готовый бинарник 1.7.11 из временного каталога.

```powershell
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true -t:Rebuild -m:1
$results=Join-Path $env:TEMP ("f06-history-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts -v
actionlint .github/workflows/ci.yml
```

Restore и форматирование прошли. Release без ошибок и предупреждений. [Проверка покрытия](../.github/scripts/check_coverage_modules.py) запустила все шесть проектов. По TRX пройдены **601/601** тестов, в том числе 144 интеграционных и 21 в LocalHost.Tests. Исходный срез содержал 588 тестов. Тесты скрипта прошли 15/15, actionlint вернул 0. Отчёты TRX и OpenCover получены в `%TEMP%/f06-history-c14bd5bf-5b1f-4df0-a686-1fd70e698a79`.

| Модуль | Тестов одноимённого проекта | Измеряемые строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 216 | 853/853 | 500/500 |
| BattleInit | 129 | 414/414 | 178/178 |
| Contracts | 34 | 213/213 | 178/178 |
| LocalHost | 21 | 307/307 | 164/164 |
| Matchmaking | 57 | 392/392 | 160/160 |

Все пять модулей покрыты на 100% по строкам и ветвлениям. Настройки покрытия и исключения не менялись.

После опытов `dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --no-build --filter "FullyQualifiedName~MatchHistory"` на основной сборке прошёл 13/13. `python3 .codex/hooks/harness_gate.py verify` вернул 0, пройден 601 из 601 тестов Debug. `git diff --check develop` успешен. Предупреждения Git относятся к нормализации LF в CRLF в трёх документах docs/ai. Проверены UTF-8, таблицы, блоки кода и 31 локальная ссылка добавленных материалов, включая 8 именованных якорей и 6 указателей строк. Полный текст запроса сверен с журналом.

## 02.01.2027 · Дополнение после ревью

[Положительный тест первого тика](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs#L25) увеличил число проверок истории с 13 до 14. При взаимном уничтожении на первом шаге запись принимается, повтор оставляет одну встречу. [Результаты повторной проверки P3](f06-history-review.md#f06-history-p3).
