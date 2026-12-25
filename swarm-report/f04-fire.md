# F-04.5 · Выстрел и полёт ракеты

26.12.2026 · `feature/f04-fire` · [План](f04-battle-engine-plan.md) · [Решения 14–19 и 27–29](../docs/ai/DECISIONS.md) · [Контракт](../docs/ai/CONTRACTS.md#f04-fire)

База сравнения — `origin/develop` и исходный HEAD `8ba8a9d` с PR №27. Локальная ветка `develop` на `9a5f3bb` отстаёт. С учётом новых файлов и этого отчёта добавлено 7 файлов, изменено 12, удалено 0.

## Реализация

1. OrderInbox по-прежнему проверяет принадлежность, слот действия и повтор. [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) исполняет все Turn, затем StartMove, затем Fire. Для выстрела используются координаты до перемещения и уже изменённый курс.
2. [FireCommand](../src/SpaceFleets.BattleEngine/FireCommand.cs) работает через IWeapon. RocketFactory создаёт неизменяемую ракету с ключом из BattleId, PlayerId и OrderId. В ShipWeaponAdapter она остаётся до успеха всей команды. Затем в черновик тика попадают ракета и ShipFired. Отказ даёт OrderRejected. Исключение отменяет публикацию всего шага.
3. Корабли и ракеты используют [LinearPath](../src/SpaceFleets.BattleEngine/LinearPath.cs) и шаг 100 мс. У корабля есть отступ от стены на радиус. Для ракеты проверяется центр. Ракета радиусом 2 проходит 25 единиц за полный тик со скоростью 250 единиц/с независимо от движения стрелка. После перемещения всех объектов публикуется ObjectsMoved.
4. [BattleSnapshot](../src/SpaceFleets.Contracts/BattleSnapshot.cs) сохраняет активные ракеты и пути текущего тика. В том числе сохраняется отрезок до выхода с долей времени EndFraction. В следующем тике продолжают движение только активные ракеты. Принято включать границу в поле. Точное касание в конце шага сохраняет ракету, продолжение наружу даёт выход в момент 0 следующего шага.

## Проверка сценариев

| Сценарий | Наблюдаемый результат |
|---|---|
| [Интеграция двух боёв](../tests/SpaceFleets.Integration.Tests/MotionTests.cs) с реальным миром F-03 | При подаче Fire, StartMove, Turn(90) ракета летит от Y = 150 до 175 и затем до 200. В одном бою корабль переместился до 155, в другом откатил запуск. Оба выстрела состоялись. |
| [Повторы и ключи](../tests/SpaceFleets.BattleEngine.Tests/FireTests.cs) | Повтор приказа в том же и следующем пакете и повтор Advance не дублируют выстрел. Одинаковый Guid двух участников даёт две разные ракеты. |
| Независимость | После поворота стрелка первая ракета продолжает прежний курс, новая летит по изменённому. Деактивация стрелка не прерывает полёт. |
| Отказы | Отказ фабрики останавливает композицию. Поздний отказ отбрасывает уже подготовленную ракету, поворот сохраняется. Ложный успех второй команды без ракеты оставляет предыдущий снимок и закрывает приём. |
| [Границы](../tests/SpaceFleets.BattleEngine.Tests/RocketFlightTests.cs) | Проверены четыре стороны, наклонный выход, угол, движение вдоль края и точное касание. При выходе с X = 5 влево сохраняется путь до X = 0 с EndFraction = 0.2. Следующий снимок очищает путь. |

## Ревью

Первый вердикт независимого ревью — Rework, P2 в RocketFlight.cs, строка 14 первоначального варианта. При ширине 1000, X = 981.7161574595208 и курсе 43° центр достигал правой границы ровно в конце шага. Обратный расчёт времени давал около 0.9999999999999972. Тест RoundedEndpointAtTheRightWallRemainsInPlay до исправления упал с `Assert.False() Failure`, фактическое значение Exited было true. Теперь LinearPath проверяет конечную проекцию до деления. Повторный запуск теста прошёл 1/1. Повторное независимое ревью кода закрыло P2 с вердиктом Ship.

## Воспроизведение

PowerShell из корня проекта, SDK .NET 10.0.402 (x86). Для каждого прогона покрытия создавался новый каталог.

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT="2"
$env:Configuration="Release"
$env:ContinuousIntegrationBuild="true"
dotnet --version
dotnet restore SpaceFleets.slnx -p:Configuration=Release -p:ContinuousIntegrationBuild=true
dotnet test tests/SpaceFleets.BattleEngine.Tests -c Debug --no-restore --filter FullyQualifiedName~RoundedEndpointAtTheRightWallRemainsInPlay
dotnet build SpaceFleets.slnx -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
python3 -m unittest discover -s .github/scripts
$results="$env:TEMP/space-fleets-f04-fire-$([guid]::NewGuid())"
python3 .github/scripts/check_coverage_modules.py --results $results
git diff --check origin/develop
git status --short --untracked-files=all
$env:DOTNET_PROCESSOR_COUNT="1"
$env:MSBUILDDISABLENODEREUSE="1"
python3 .codex/hooks/harness_gate.py verify
```

## Итоговые проверки

Release-сборка завершилась без ошибок и предупреждений, проверка формата прошла. Пройдены 15 тестов скрипта покрытия и 310 из 310 тестов .NET, включая 18 новых. Каталог итогового прогона — `space-fleets-f04-fire-1a7f43d5-bf1d-4c9d-ade0-885c52e41bdf`. Покрыто 100% измеряемых строк и ветвлений каждого производственного модуля.

| Проект | Тесты | Строки | Ветвления |
|---|---:|---:|---:|
| BattleEngine | 82 | 314/314 | 230/230 |
| BattleInit | 126 | 428/428 | 202/202 |
| Contracts | 6 | 102/102 | 78/78 |
| Integration.Tests | 31 | — | — |
| LocalHost | 8 | 49/49 | 18/18 |
| Matchmaking | 57 | 399/399 | 160/160 |

`git diff --check origin/develop` прошёл. При первом запуске харнесса с DOTNET_PROCESSOR_COUNT=2 процесс testhost для LocalHost.Tests завершился с `Stack overflow.` в PlatformEqtTrace. Причина сбоя среды не установлена. При повторном запуске с параметрами выше без изменения кода `python3 .codex/hooks/harness_gate.py verify` вернул 0, все 310 тестов прошли, проверка записана для рабочего дерева.

**Ship — готово к человеческому ревью в границах F-04.5.**

## Границы этапа

Боезапас в базовом профиле не ограничен. В F-05 переопределение MotionCommands.Fire позволит обернуть FireCommand проверкой и списанием. Фиксацию расхода вместе с выстрелом предстоит реализовать при добавлении ресурса. Столкновения, уничтожение объектов и исход боя не рассчитываются. В F-04.6 пути до границы доступны перед отбором оставшихся ракет, включая возможный контакт в момент выхода.
