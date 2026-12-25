# F-04.4. Управляемый шаг и движение кораблей

25.12.2026 · ветка `feature/f04-motion` · база `aa57dde` (PR №25). [Запрос](../docs/ai/PROMPTS.md) · [План, PR 4](f04-battle-engine-plan.md#последовательность-pr) · [Решения 5–7, 13–16, 27–29](../docs/ai/DECISIONS.md#f04-working).

## Изменения

Добавлено 8 файлов, изменено 9, удалено 0. В BattleEngine появились команды, адаптер и обработчик шага. Изменены BattleState, OrderInbox и два файла Contracts. Добавлены три файла тестов, обновлены проверки перехода между пакетами F-04.3. Документация включает этот отчёт, [контракт шага](../docs/ai/CONTRACTS.md#f04-motion), индекс Memory Bank, прогресс и журнал промптов.

### Граница шага

[BattleState.Advance(expectedTick)](../src/SpaceFleets.BattleEngine/BattleState.cs) исполняет один шаг за 0,1 с модельного времени. Тик 0 доступен через InitialSnapshot. Вызов принимает следующий номер от 1 до 1200. Повтор последнего исполненного номера возвращает тот же CurrentSnapshot до обращения к пакету и командам. Остальные номера отклоняются. Вложенный вызов получает InvalidOperationException с сообщением Busy.

[OrderInbox](../src/SpaceFleets.BattleEngine/OrderInbox.cs) поддерживает открытый, заранее закрытый и пустой пакет. Нельзя открыть N+1, пока шаг N не зафиксирован. Это защищает закрытый пакет от перезаписи. Тесты приёма F-04.3 теперь явно выполняют шаг между открытием соседних пакетов.

### Команды и геометрия

[MotionCommands](../src/SpaceFleets.BattleEngine/MotionCommands.cs) создаёт команды боя. TurnCommand работает с IRotatable, StartMoveCommand с IDrive, MoveCommand с IMovable. [ShipMotionAdapter](../src/SpaceFleets.BattleEngine/ShipMotionAdapter.cs) хранит изменения одного действия отдельно от массива кораблей. Фабрика может обернуть базовую команду в CompositeCommand. Отказ останавливает цепочку. Атомарность обеспечивается фиксацией черновика в [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs).

Сначала поворачиваются корабли обеих сторон. Новый курс нормализуется в диапазон [0°, 360°). Запуск задаёт скорость 50 единиц/с. При ненулевой скорости новый запуск отклоняется, корабль продолжает ход с прежней скоростью. Активные корабли на ходу перемещаются и без нового приказа. [MoveCommand](../src/SpaceFleets.BattleEngine/MoveCommand.cs) вычисляет направление через double.SinCosPi. При достижении границы центра с отступом радиуса обе координаты вычисляются для одного момента первого контакта. Корабль останавливается без скольжения и сохраняет курс. У стены разрешено движение вдоль неё или внутрь поля.

### Отказы и повтор

Снимок и упорядоченные [события](../src/SpaceFleets.Contracts/BattleSnapshot.cs) публикуются после успешного расчёта шага. Содержательные отказы приёма отражаются один раз. Отказ запуска не оставляет изменения скорости. Отказ первого перемещения откатывает запуск и заменяет предварительное событие MovementStarted на OrderRejected. Ранее выполненный поворот сохраняется. При отказе очередного перемещения сохраняются координаты и скорость на начало фазы движения. Исключение отменяет весь тик, закрывает приём и передаётся владельцу. Повтор не запускает частично исполненные команды заново.

## Сценарии приёмки

| Проверка | Результат |
|---|---|
| [Порядок фаз](../tests/SpaceFleets.BattleEngine.Tests/MotionStepTests.cs) | StartMove подан раньше Turn(−90°). На первом шаге курс 270°, Y меняется с 240 на 235, на следующем без приказа — до 230. Поворот второй стороны с 180° на 180° даёт 0°, скорость 7,5 сохраняется. |
| [Границы поля](../tests/SpaceFleets.BattleEngine.Tests/MoveCommandTests.cs) | Проверены четыре оси, диагонали, угол, касание в конце шага, движение от стены, вдоль неё и наружу, дробные значения, нечисловые параметры и переполнение. При диагональном ходе из (89, 67) до правой рамки центр останавливается в (90, 68). |
| [Пакет](../tests/SpaceFleets.BattleEngine.Tests/OrderInboxTests.cs) и номер шага | Повтор не потребляет уже открытый пакет следующего тика. Проверены пропуск, старый номер, вложенный вызов, 1200 последовательных шагов, повтор 1200 и запрет 1201. |
| Отказ и исключение | Проверены отказ после изменения курса, скорости и координат, остановка последовательности команд, отсутствие ложных событий успеха, сохранение исходных снимков и откат всего шага при исключении на втором корабле. |
| [Два Scope](../tests/SpaceFleets.Integration.Tests/MotionTests.cs) | В двух реальных сессиях F-03 зарегистрированы разные фабрики. Первая отклоняет первый ход после расчёта координат, сохраняя поворот. Вторая проходит Y = 150 → 155 → 160 и продолжает движение после освобождения первой сессии. |

## Команды проверок

PowerShell, .NET SDK 10.0.402 (x86), переменные среды заданы только для процесса проверок.

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet test SpaceFleets.slnx -c Debug --no-restore --filter "FullyQualifiedName~Motion|FullyQualifiedName~MoveCommand|FullyQualifiedName~OrderInbox"
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Release --no-build --filter FullyQualifiedName~RejectedStartDiscardsTheSpeedChangeBeforeMovement
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
python3 .github/scripts/check_coverage_modules.py --results "$env:TEMP/space-fleets-f04-motion-$([guid]::NewGuid())"
git diff --check
python3 .codex/hooks/harness_gate.py verify
```

## Итоговая проверка

Release-сборка прошла без ошибок и предупреждений, форматирование успешно. Все 15 тестов скрипта покрытия прошли. Итоговый прогон в каталоге `space-fleets-f04-motion-72829b17-2557-41cf-ae2c-231720a71bd7` подтвердил 284 из 284 тестов .NET, на 34 больше исходных 250. Во всех пяти модулях покрыто 100% измеряемых строк и ветвлений.

| Проект | Тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 56 | 267/267 | 214/214 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 93/93 | 74/74 |
| Integration.Tests | 31 | — | — |
| LocalHost | 8 | 49/49 | 18/18 |
| Matchmaking | 57 | 399/399 | 160/160 |

`git diff --check develop` и `python3 .codex/hooks/harness_gate.py verify` прошли. Харнесс вернул код 0 и повторно выполнил 284 теста Release. Git предупредил о нормализации LF в CRLF для CONTRACTS.md, PROGRESS.md и PROMPTS.md.

## Ревью и границы

**Ship — готово к человеческому ревью в границах F-04.4.**

Первый полный прогон дал 283 успешных теста. По замечанию P3 независимого ревью добавлен RejectedStartDiscardsTheSpeedChangeBeforeMovement. Проверка фиксирует промежуточную скорость 50 перед отказом стратегии, сохранение исходного состояния на двух тиках и один отказ без события успешного запуска. Тест прошёл отдельно и в полном прогоне. Повторное ревью закрыло P3.

Хост управляет вызовами последовательно. Регистрации в Scope показаны в интеграционном тесте. Постоянная сборка хоста и обработка технического исхода остаются в F-04.8–9. До F-04.5 принятый Fire получает явный отказ исполнения UnsupportedAction. Стрельба, столкновения, расход топлива и определение исхода боя не реализованы.
