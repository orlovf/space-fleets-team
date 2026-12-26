# F-04.10 · Сквозные проверки боевого цикла

26.12.2026 · Ветка `feature/f04-integration`, база `develop` на `9ae0f92`. По [пункту 10 согласованного плана](f04-battle-engine-plan.md) добавлены два файла тестов и этот отчёт. Обновлены PROGRESS.md и PROMPTS.md. Всего 3 добавленных, 2 изменённых, 0 удалённых файлов.

## Сценарии и критерии

[BattleJourneyTests](../tests/SpaceFleets.Integration.Tests/BattleJourneyTests.cs) использует [BattleFlow](../tests/SpaceFleets.Integration.Tests/BattleFlow.cs) для двух заявок, подбора пары, подтверждений и доставки созданного боя. После двух подключений BattleHost принимает сессию с профилем basic v2. На первом тике стороны стреляют и поворачивают, на втором стрелок начинает движение. Недопустимый поворот на третьем тике даёт отказ, бой продолжается. На тике 28 попадание уничтожает последнего противника. Проверены победитель, причина, участники, время, однократная доставка завершения, повтор последнего шага и отказ на 29-м. Оба игрока могут снова подать заявки.

Журнал в памяти содержит 56 пакетов с отправителями и границами тиков, включая пустые пакеты. Для повтора мир заново строится из того же BattleCreated и настроек с seed 42. Новый BattleState получает пакеты через OrderInbox без вызовов ботов. Часы фиксированы для сравнения CompletedAt. Сопоставлены все 29 снимков от 0 до 28 по содержимому, включая события, корабли, ракеты, траектории и результат. Отдельно проверена единственная публикация результата. Сериализация на диск и совместимость между версиями движка не проверялись.

Контрольная отмена проходит через Expire при вызове DeliverPending. За одну единицу времени DateTimeOffset до дедлайна заняты оба места. На границе 30 секунд при одном подключении BattleInit отправляет единственную ConnectionCancelled. Проверены отсутствие ботов, снимка и игрового результата, запрет старта и освобождение обоих мест.

[InterleavedBattleTests](../tests/SpaceFleets.Integration.Tests/InterleavedBattleTests.cs) чередует шаги двух боёв в одном BattleHost с общими ссылками на ботов и совпадающими идентификаторами приказов. До 27-го тика проверяются ракеты и неизменность снимка соседнего боя. Победа в первом на тике 28 освобождает только его игроков и ботов. Второй доходит до взаимного уничтожения на тике 31. Оба финальных снимка доступны после очистки.

## Производственные дефекты

В проверенных сценариях дефектов не обнаружено. Код src не менялся.

## Проверки

PowerShell, SDK 10.0.402. Первый запуск теста без восстановления завершился с кодом 1 без диагностики. После restore и перехода на один узел MSBuild целевой запуск прошёл. Из-за ограничений песочницы на python3.exe и канал MSBuild проверки Python и формата выполнены вне неё.

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true -m:1
dotnet test tests/SpaceFleets.Integration.Tests -c Release --no-restore -m:1 --filter "FullyQualifiedName~BattleJourney|FullyQualifiedName~InterleavedBattle"
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1 -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results = Join-Path $env:TEMP ("space-fleets-f04-integration-" + [guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Сборка прошла без ошибок и предупреждений, формат без замечаний. Целевой фильтр прошёл 4/4, включая существующий тест LocalBattleTests. Python прошёл 15/15. Каталог TRX и OpenCover — `%TEMP%\space-fleets-f04-integration-f6a06826-96cc-4883-89e0-1997ac1a2e20`.

Полный прогон .NET прошёл 393/393, включая 74/74 интеграционных теста. Пропусков нет. Покрытие измеренных строк и ветвей составляет 100% в каждом модуле.

| Модуль | Строки | Ветви |
| --- | --- | --- |
| BattleEngine | 500/500 | 324/324 |
| BattleInit | 428/428 | 202/202 |
| Contracts | 123/123 | 98/98 |
| LocalHost | 230/230 | 78/78 |
| Matchmaking | 399/399 | 160/160 |

Git diff --check и harness_gate.py verify завершились с кодом 0. Итоговое сообщение — `Verification recorded for this Git worktree.`

**Ship** — независимое ревью обоих тестовых файлов прошло без замечаний. Подзадача готова к человеческому ревью.
