# F-05.6 · Передача топлива

28.12.2026 · Ветка `feature/f05-refuel`, база `develop` на `2f12ee4`. С отчётом добавлено 5 файлов, изменено 13, удалено 0. [План](f05-additional-rules-plan.md) · [Решения 16–23, 26–27](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-refuel) · [Запрос](../docs/ai/PROMPTS.md#f05-refuel).

## Исполнение заявки

[LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs) подключает через Scope два профиля версии 1. В `extended-fuel-refuel` действует ограничение топлива, в `extended-fuel-missiles-refuel` дополнительно ограничен боезапас. [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs) сверяет настройки и начальное состояние источника при запуске и повторе. Нужен один заправщик с запасом 300 в центре поля. В остальных публичных профилях сохраняется `UnsupportedAction`.

[MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) исполняет Refuel после Turn, перед StartMove и Fire. Применяется порядок F-05.5 по номеру корабля. При равенстве на нечётном тике первым обслуживается первый участник, на чётном — второй. Порядок прихода пакетов на результат не влияет.

[RefuelCommand](../src/SpaceFleets.BattleEngine/RefuelCommand.cs) работает через IFuelTank и IFuelSource. Проверяет расстояние между центрами до перемещения, свободное место и текущий запас. При отказе возникает `OrderRejected` с причиной `OutOfRange`, `TankFull` или `TankerEmpty` соответственно. Квитанция приёма остаётся `Accepted`. При расстоянии до 100 включительно объём равен минимуму из 30, свободного места и остатка заправщика. [Событию «Корабль заправлен»](../docs/ai/EVENTS.md) соответствует `ShipRefueled` с фактическим объёмом `FuelTransferred`.

Команда изменяет локальные адаптеры. Только при успехе оба остатка и событие попадают в TickDraft. Следующая заявка видит уменьшившийся запас, а движение может сразу использовать полученное топливо. Отказ движения сохраняет передачу. При исключении BattleState не публикует весь черновик. Базовые команды движения и стрельбы, квоты и правила повторных приказов сохранены.

## Свидетельства

- [Команда и тик](../tests/SpaceFleets.BattleEngine.Tests/RefuelCommandTests.cs) проверяют точную границу и следующее представимое расстояние, приоритет отказов, пустой бак с непрерывным движением и с StartMove, повторы, отказ движения и откат при исключении.
- [Конкуренция](../tests/SpaceFleets.BattleEngine.Tests/RefuelContentionTests.cs) проверяет обе последовательности подачи. За последнюю единицу на тиках 153 и 154 соревнуются два корабля. Получатель меняется по чётности, второй получает TankerEmpty. Проверены баланс топлива и неизменность прошлых снимков.
- [Интеграция](../tests/SpaceFleets.Integration.Tests/RefuelTests.cs) сравнивает все 69 снимков исходного боя и повтора в каждом профиле. На тике 50 корабль входит в радиус только после отказа. На тиках 51 и 52 он получает 30 и 21, после движения остаётся 79 и 99 соответственно. У источника остаётся 249. Отдельно проверены все четыре приказа в одном тике.
- [Проверки запуска](../tests/SpaceFleets.Integration.Tests/RefuelReadyTests.cs) охватывают подмену параметров и начального заправщика.

## Проверки

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
$results=Join-Path $env:TEMP ("f05-refuel-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

Release-сборка прошла без предупреждений и ошибок. Форматирование и проверка diff прошли. Пройдены 15/15 тестов скриптов CI и 529/529 тестов .NET без пропусков, включая 12 новых случаев. По проектам прошли BattleEngine 185, BattleInit 129, Contracts 32, Integration 118, LocalHost 8 и Matchmaking 57. TRX и OpenCover сохранены в `%TEMP%\f05-refuel-95aa3287-8b03-4dab-a4f8-21fed2944cf8`.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 749/749 | 446/446 |
| BattleInit | 414/414 | 178/178 |
| Contracts | 203/203 | 174/174 |
| LocalHost | 252/252 | 92/92 |
| Matchmaking | 392/392 | 160/160 |

Независимое статическое ревью завершилось без замечаний. Профили с метеоритами остаются за рамками F-05.6.

`python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. **Ship** — готово к человеческому ревью.
