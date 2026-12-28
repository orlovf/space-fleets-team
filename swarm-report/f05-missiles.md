# F-05.4 · Ограниченный боезапас

28.12.2026 · Ветка `feature/f05-missiles`, база `develop` на `09bae04`. С отчётом добавлено 6 файлов, изменено 12, удалено 0. [План](f05-additional-rules-plan.md) · [Решения 5–8 и 26–27](../docs/ai/DECISIONS.md#f05-working) · [Контракт](../docs/ai/CONTRACTS.md#f05-missiles).

## Реализация

- [MissileSettings](../src/SpaceFleets.Contracts/MissileSettings.cs) читает единственный параметр `capacity` в `rockets` для `missiles v1`. [BattleWorld](../src/SpaceFleets.BattleInit/BattleWorld.cs) инициализирует `ShipSnapshot.Missiles` у каждого корабля. Профили `extended-missiles v1` и `extended-fuel-missiles v1` дают по 10 ракет без пополнения. В `basic v2` и `extended-fuel v1` значение `null` обозначает отсутствие ограничения.
- [LocalBattleSetup](../src/SpaceFleets.LocalHost/LocalBattleSetup.cs) регистрирует отдельные настройки в Scope. [BattleRules](../src/SpaceFleets.BattleEngine/BattleRules.cs) сверяет профиль и начальные ресурсы при запуске и повторе. Нельзя подменить лимит параметрами фабрики или запустить расширенный бой с несвязанными базовыми командами.
- [FireContext](../src/SpaceFleets.BattleEngine/MissileCommands.cs) хранит пробный запас и адаптер с ожидающей ракетой. Проверка и списание работают через `IMagazine`. [ActionPipeline](../src/SpaceFleets.BattleEngine/ActionPipeline.cs) при наличии проверок откладывает вызов фабрики до их успеха. Для пустого запаса команда выстрела даже не создаётся. Пустая цепочка возвращает исходную команду.
- В [MotionStep](../src/SpaceFleets.BattleEngine/MotionStep.cs) ракета с верным ID, остаток и «Корабль выстрелил ракетой» фиксируются в черновике тика только при успехе `CheckMissilesCommand → FireCommand → DebitMissileCommand`. Отказ даёт «Приказ отклонен». `NoMissiles` относится к результату исполнения, квитанция приёма остаётся `Accepted`. Базовые реализации `FireCommand` и `MoveCommand` сохранены.

## Приёмка

| Проверка | Результат |
|---|---|
| Контракты и мир | Проверены структура правила, единицы, переполнение, начальные остатки и независимость баков и боезапаса. |
| [Повторы и лимит](../tests/SpaceFleets.BattleEngine.Tests/MissileCommandTests.cs) | За 12 тиков создано 10 команд выстрела и 10 ракет. Повтор в пакете, доставка старого приказа, конфликт содержимого и повтор тика не дают лишних эффектов. Отказы на шагах 11 и 12 сохраняют 0 ракет и не блокируют движение. |
| Отказ и сбой | Отказ фабрики и отказ после пробного списания до 9 оставляют 10 ракет и движение. Исключение на следующей фазе движения сохраняет исходный снимок без запуска, событий и расхода, вход закрывается. |
| [Четыре сочетания](../tests/SpaceFleets.Integration.Tests/MissileTests.cs) | Для каждого профиля проверены подбор, хост и повтор всех 39 снимков от 0 до победы на 38. При пустом запасе первого корабля второй стреляет из собственного запаса. На 11-м тике с включённым топливом движение уменьшает его запас до 99 даже при отказе выстрела. |
| Пустой бак и успешный выстрел | После остановки у стены на шаге 100 корабль на 101-м поворачивает и стреляет. Отказ запуска с `InsufficientFuel` сохраняет курс 180°, скорость 0, одну выпущенную ракету и остаток 9. |

## Проверки

Из корня в PowerShell с SDK .NET 10. Для Windows применён установленный SDK из `Program Files (x86)`.

```powershell
$env:Path="C:\Program Files (x86)\dotnet;$env:Path"
$env:DOTNET_PROCESSOR_COUNT='2'
$env:Configuration='Release'
$env:ContinuousIntegrationBuild='true'
dotnet build SpaceFleets.slnx -c Release --no-restore -m:1
$results=Join-Path $env:TEMP ("f05-missiles-"+[guid]::NewGuid())
python3 .github/scripts/check_coverage_modules.py --results $results
python3 -m unittest discover -s .github/scripts
dotnet format SpaceFleets.slnx --verify-no-changes --no-restore
git diff --exit-code develop -- src/SpaceFleets.BattleEngine/MoveCommand.cs src/SpaceFleets.BattleEngine/FireCommand.cs
git diff --check develop
python3 .codex/hooks/harness_gate.py verify
```

В первом OpenCover после успешных тестов ядра сводка указывала 570 ветвлений при 568 детализированных точках. После переноса сравнения двух начальных остатков из лямбды в `MatchesInitialResources` выполнены новая сборка и замер. Настройки покрытия и пороги сохранены. По шести TRX из `%TEMP%\f05-missiles-4aafa1cc-688a-423b-a33b-584b214ab38f` прошли 496/496 тестов, включая 21 новый случай. Все шесть отчётов повторно проверены функциями `read_coverage`, `merge_coverage` и `require_full_coverage` штатного скрипта.

| Модуль | Строки | Ветвления |
|---|---:|---:|
| BattleEngine | 687/687 | 418/418 |
| BattleInit | 403/403 | 174/174 |
| Contracts | 184/184 | 152/152 |
| LocalHost | 247/247 | 90/90 |
| Matchmaking | 392/392 | 160/160 |

Release-сборка прошла без ошибок и предупреждений, форматирование и проверки diff успешны. Тесты Python прошли 15/15. Штатный `python3 .codex/hooks/harness_gate.py verify` завершился с кодом 0. Пройдены Contracts 21, BattleInit 127, BattleEngine 171, Integration 112, LocalHost 8 и Matchmaking 57.

**Ship** — готово к человеческому ревью. Независимое статическое ревью не выявило блокирующих замечаний. В этом этапе пополнения нет. Совместное поведение при реальной заправке предстоит проверить после подключения заправщика в F-05.6.
