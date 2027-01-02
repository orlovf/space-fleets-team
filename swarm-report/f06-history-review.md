# F-06.1 · Независимое ревью истории завершённых боёв

02.01.2027 · **Ship** · готово к человеческому ревью и слиянию в develop. Обязательных исправлений нет. Выявлен один пробел P3 в тестах.

[Запрос](../docs/ai/PROMPTS.md#f06-history-review) · [План](f06-end-to-end-plan.md#f06-history) · [Отчёт реализации](f06-history.md) · [Контракт](../docs/ai/CONTRACTS.md#f06-history) · [Решения подбора](../docs/ai/DECISIONS.md#L38).

Проверено рабочее дерево `feature/f06-history` относительно develop на `c020394`, включая все пять новых файлов вне индекса и пять изменённых. В ревью добавлен этот отчёт и дополнены два журнала. Теперь относительно базы шесть новых файлов, пять изменённых, удалённых нет. Код и тесты в исходном дереве не менялись.

## P3 · Тесты пропускают отказ в записи боя на первом тике

**Участок.** [Проверка диапазона](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs#L11), строки 11–21. Есть отказы для 0 и 1201, но нет положительного результата с FinalTick = 1. В [OutcomeTests](../tests/SpaceFleets.BattleEngine.Tests/OutcomeTests.cs#L31) движок допускает взаимное уничтожение на первом шаге.

**Воспроизведение.** Во временной копии заменить `FinalTick is < 1` на `FinalTick is <= 1` в [InMemoryMatchHistory.cs, строка 52](../src/SpaceFleets.LocalHost/InMemoryMatchHistory.cs#L52). Все 13 штатных случаев истории прошли. Дополнительная проверка с двумя валидными участниками, FinalTick = 1, MutualDestruction и пустым WinnerFleetId на подмене вернула Invalid вместо Applied при Stage. На штатном коде получены Applied для Stage, Applied для Record, Duplicate для повторного Record и одна встреча при обратном порядке игроков.

**Последствие и рекомендация.** Ошибочное ужесточение нижней границы могло бы исключить сыгранный бой из следующего подбора. Штатный код границу соблюдает. Достаточно перенести положительный пример в тесты истории и убедиться, что он отклоняет эту подмену. Исправления при ревью не вносились.

## Сверка поведения

| Случай | Вывод |
|---|---|
| Новый ID | [Store](../src/SpaceFleets.LocalHost/InMemoryMatchHistory.cs#L17) валидирует вход до поиска. Прямой Record сразу записывает результат. Stage делает его видимым без отметки записи. Оба возвращают Applied. |
| Повтор и потеря ответа | Повтор Stage даёт Duplicate до и после записи. Первый Record после Stage меняет только Recorded. Последующие равные Record возвращают Duplicate. Повторный Stage не снимает отметку. |
| Конфликт или некорректный вход | Различные допустимые данные дают Conflict, невалидные — Invalid даже для занятого ID. Оба пути выходят до присваивания. [Тесты конфликта](../tests/SpaceFleets.LocalHost.Tests/InMemoryMatchHistoryTests.cs#L141) перепроверяют оригинал и последующий ответ до и после записи. |
| Равенство и владение | [BattleResult.Equals](../src/SpaceFleets.Contracts/BattleResult.cs#L14) сравнивает ID, упорядоченных участников, профиль, тик, причину, победителя и момент завершения. [ContentEquals](../src/SpaceFleets.Contracts/ImmutableArrayEquality.cs) сравнивает элементы. BattleParticipant и BotRef — закрытые записи с неизменяемыми значениями, ID и ключ профиля — readonly record struct. Новые экземпляры с тем же содержимым равны. Изменение порядка участников конфликтует. |
| Подсчёт | [CountCompletedBattles](../src/SpaceFleets.LocalHost/InMemoryMatchHistory.cs#L36) просматривает каждую запись один раз независимо от Recorded. Проверены оба направления пары, несколько боёв, разные профили, отдельные пары, экземпляры и обе ничьи. |
| Допустимость результата | Состав и BotRef соответствуют входу BattleInitializer. Ключ проверяется по форме без зависимости от текущего каталога. [TickOutcome](../src/SpaceFleets.BattleEngine/TickOutcome.cs) формирует победу одной из сторон или ничью без победителя. Ограничение TickLimit на 1200 корректно. |
| Технические причины | Отмена подключения передаётся через BattleTermination. InitializationFailed и SimulationFailed не дают BattleResult. [Тест](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs#L84) подтверждает отказ для отсутствующего результата. Полная связка хоста с историей относится к F-06.5. |

Хранение ссылки на неизменяемую запись допустимо для штатного API. Временный тест создал ImmutableArray копированием обычного массива, после Record заменил элемент исходного массива. Повтор по оригиналу дал Duplicate, AB остался равен 1. Намеренный обход гарантий ImmutableArray через низкоуровневый доступ к его внутренней памяти вне принятого контракта.

## Архитектура и последующие этапы

[IBattleResultSink](../src/SpaceFleets.LocalHost/IBattleResultSink.cs) ограничен записью. [IMatchHistory](../src/SpaceFleets.Matchmaking/IMatchHistory.cs) и [MatchSelector](../src/SpaceFleets.Matchmaking/MatchSelector.cs#L38) не изменены. В проект LocalHost добавлен только доступ тестовой сборки к внутренним членам. Повторяется небольшая проверка полноты участника из BattleInit, где она закрыта и относится к другому входу. Расширять границы модулей ради неё сейчас не требуется.

[Проверка выбора](../tests/SpaceFleets.LocalHost.Tests/InMemoryMatchHistoryTests.cs#L72) использует одни и те же три заявки, времена, ID, каталог и исключения. Ожидания заданы явно. Для A выбирается B, после Stage и записи AB выбирается C, после AC снова B по времени подачи. Последний шаг различает правильный счёт 1:1 и ошибочный 2:1. Отдельно в общем наборе [повтор последнего подтверждения](../tests/SpaceFleets.Matchmaking.Tests/BattleCreationTests.cs#L15) сохраняет один бой.

В F-06.4 следует передавать на запись тот же экземпляр истории, который читает подбор, и хранить подтверждение отправителя отдельно от Recorded. В F-06.5 нужно зарегистрировать результат до освобождения сессии и независимо продвигать Terminate. История не выполняет доставку или очистку. Проверенный сценарий потери ответа ограничен повторным вызовом получателя. Обходы, отказы двух получателей и фактический порядок Finish пока не реализованы и не проверялись. Последовательное владение и хранение в памяти соответствуют плану.

## Независимая диагностика

Отдельная копия получена через `git archive HEAD` для src, tests, Directory.Build.props и global.json с наложением текущего проекта LocalHost, двух исходников и двух тестовых файлов F-06.1. Каждый режим применялся к исходному тексту отдельно. В таблице приведено количество упавших тестов из 13 по TRX.

| Режим | Подмена | Упало |
|---|---|---:|
| control | Исходный код | 0 |
| first | Отклонить первый тик | 0 |
| reset | При Duplicate присвоить Recorded по текущей операции, сбрасывая его при Stage | 3 |
| overwrite | При Conflict сохранить подменённый результат, сохранив ответ Conflict | 3 |
| zero | Всегда возвращать ноль | 8 |
| pending | Пропускать ожидающие записи | 3 |
| double | Считать записанный бой дважды | 7 |

Из шести новых экспериментов пять обнаружены. Режимы zero, pending и double вызвали падение проверки с настоящим селектором. Режимы reset и overwrite проверяют сохранность состояния даже при внешне правильном статусе. Дополнительные два временных примера ReviewProbe прошли на контроле. На first упал только пример первого тика. Набор подмен отличается от [самопроверки](f06-history.md). Расхождений с описанными там результатами общих режимов нет.

```powershell
dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~MatchHistory" --logger "trx;LogFileName=$mode.trx" --results-directory $d
dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~ReviewProbe" --logger "trx;LogFileName=probe-$m.trx" --results-directory $d
```

Каталог диагностики — `%TEMP%/f061-mut-929c74ed-c6a5-4237-9211-e35b66c03572`. Штатные TRX и OpenCover собраны отдельно в `%TEMP%/f061-review-a5cc173d-464f-4eda-9baf-7c4978158f3c`.

## Штатные проверки

```powershell
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true -t:Rebuild -m:1
python3 .github/scripts/check_coverage_modules.py --results $d
python3 -m unittest discover -s .github/scripts
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

SDK 10.0.300. Restore и форматирование успешны, Release без предупреждений и ошибок. Прошли 601/601 тестов, включая 21 LocalHost и 144 интеграционных, и 15/15 тестов скрипта. В каждом модуле покрыто 100% измеряемых строк и ветвлений.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 853/853 | 500/500 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 213/213 | 178/178 |
| LocalHost | 307/307 | 164/164 |
| Matchmaking | 392/392 | 160/160 |

В отдельном процессе `python3 .codex/hooks/harness_gate.py verify` вернул 0, пройдены все 601 тест Debug. `git diff --check develop` успешен. Git предупредил о нормализации LF в CRLF в трёх документах docs/ai.

<a id="f06-history-p3"></a>
## 02.01.2027 · P3 закрыто

По [запросу](../docs/ai/PROMPTS.md#f06-history-p3) добавлен [тест ничьей на первом тике](../tests/SpaceFleets.LocalHost.Tests/MatchHistoryValidationTests.cs#L25). Он проверяет Applied при регистрации и первой записи, Duplicate при повторе и одну встречу при обратном порядке игроков. Относительно рабочего дерева после ревью на feature/f06-history (`c020394`) изменены пять файлов, добавлено и удалено по нулю. Производственный код не менялся.

В отдельной копии на SDK 10.0.300 заменили `FinalTick is < 1` на `FinalTick is <= 1` в InMemoryMatchHistory.IsValid. Команду `dotnet test tests/SpaceFleets.LocalHost.Tests -c Release --filter "FullyQualifiedName~MatchHistory"` запустили дважды. До добавления теста прошли 13/13. После обновления только тестового файла прошли 13/14. Единственное падение на Stage в строке 35 дало ожидаемое расхождение `Expected: Applied`, `Actual: Invalid`.

На штатной реализации повторены команды из раздела проверок выше. Форматирование успешно, Release без предупреждений и ошибок. Прошли 602/602 тестов, включая 22 LocalHost, и 15/15 тестов скрипта. Все числители и знаменатели покрытия из таблицы сохранились.

На штатной Release-сборке отдельно прошли 14/14 тестов истории с `--no-build`. `python3 .codex/hooks/harness_gate.py verify` вернул 0, пройдены 602/602 тестов Debug. `git diff --check develop` успешен с прежними предупреждениями о нормализации LF в CRLF.
